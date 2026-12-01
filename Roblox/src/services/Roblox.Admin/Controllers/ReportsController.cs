using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Abuse reports from the site's report pages and the in-game report menu (usermoderation AbuseReports).
/// A report is only a pointer; moderators punish from the user page.
/// </summary>
public class ReportsController : AdminBase
{
	private static readonly string[] Statuses = { "Open", "Resolved", "Dismissed" };

	private readonly Sql _sql;

	public ReportsController(Sql sql)
	{
		_sql = sql;
	}

	private static string J(IEnumerable<long> ids) => JsonSerializer.Serialize(ids.Distinct());

	private async Task<Dictionary<long, dynamic>> RowsAsync(string db, string sql, IEnumerable<long> ids)
	{
		var list = ids.Distinct().ToList();
		if (list.Count == 0) return new();
		return (await _sql.TryQueryAsync(db, sql, new { j = J(list) })).ToDictionary(x => (long)x.Id, x => x);
	}

	/// <summary>
	/// Reports, newest first. Each one says what it points at and who it's about, as far as the other services know.
	/// </summary>
	[HttpGet("reports")]
	[Perm("moderation.reports")]
	public async Task<IActionResult> List([FromQuery] string? status = "Open", [FromQuery] string? type = null, [FromQuery] long? userId = null, [FromQuery] int page = 1)
	{
		const int take = 50;
		var where = new List<string>();
		var st = Statuses.FirstOrDefault(s => string.Equals(s, status, StringComparison.OrdinalIgnoreCase));
		if (st != null) where.Add("Status = @st");
		if (!string.IsNullOrEmpty(type)) where.Add("TargetType = @type");
		if (userId > 0) where.Add("(AbuserId = @userId OR (TargetType = 'User' AND TargetId = @userId) OR ReporterId = @userId)");
		var w = where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where);
		var args = new { st, type, userId, skip = (Math.Max(1, page) - 1) * take, take };

		using var c = _sql.Open("usermoderation");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM AbuseReports" + w, args);
		var rows = (await c.QueryAsync("SELECT * FROM AbuseReports" + w + " ORDER BY Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", args)).ToList();
		var counts = (await c.QueryAsync<(string Status, int N)>("SELECT Status, COUNT(*) FROM AbuseReports GROUP BY Status"))
			.ToDictionary(x => x.Status, x => x.N);

		IEnumerable<long> Of(string t) => rows.Where(r => (string)r.TargetType == t).Select(r => (long)r.TargetId);

		// what each report points at; game pages report their place id as an "asset"
		var places = await RowsAsync("games", """
			SELECT p.Id, p.Name, u.Id AS UniverseId, u.CreatorType, u.CreatorId FROM Places p JOIN Universes u ON u.Id = p.UniverseId
			WHERE p.Id IN (SELECT value FROM OPENJSON(@j))
			""", Of("Asset").Concat(Of("Place")).Concat(rows.Where(r => r.PlaceId != null).Select(r => (long)r.PlaceId)));
		var assets = await RowsAsync("assetdelivery", "SELECT Id, Name, CreatorType, CreatorId FROM Assets WHERE Id IN (SELECT value FROM OPENJSON(@j))",
			Of("Asset").Where(id => !places.ContainsKey(id)));
		var universes = await RowsAsync("games", "SELECT Id, Name, RootPlaceId, CreatorType, CreatorId FROM Universes WHERE Id IN (SELECT value FROM OPENJSON(@j))", Of("GameUpdate"));
		var badges = await RowsAsync("badges", "SELECT Id, Name, UniverseId FROM Badges WHERE Id IN (SELECT value FROM OPENJSON(@j))", Of("Badge"));
		var badgeGames = await RowsAsync("games", "SELECT Id, CreatorType, CreatorId FROM Universes WHERE Id IN (SELECT value FROM OPENJSON(@j))",
			badges.Values.Select(b => (long)b.UniverseId));
		var messages = await RowsAsync("privatemessages", "SELECT Id, SenderId, RecipientId, Subject, Body FROM Messages WHERE Id IN (SELECT value FROM OPENJSON(@j))", Of("Message"));
		var groups = await RowsAsync("groups", "SELECT Id, Name, OwnerId FROM Groups WHERE Id IN (SELECT value FROM OPENJSON(@j))", Of("Group"));

		static long? UserCreator(dynamic? x) => x != null && (string)x.CreatorType == "User" ? (long)x.CreatorId : null;

		var items = rows.Select(r =>
		{
			long id = r.TargetId;
			string t = r.TargetType;
			long? abuser = r.AbuserId;
			string? name = null, link = null, text = null;
			var found = true;
			switch (t)
			{
				case "User":
					link = "users/" + id;
					break;
				case "Asset" or "Place" when places.TryGetValue(id, out var p):
					name = p.Name; link = "games/" + (long)p.UniverseId; abuser ??= UserCreator(p);
					break;
				case "Asset" when assets.TryGetValue(id, out var a):
					name = a.Name; link = "assets/" + id; abuser ??= (int)a.CreatorType == 1 ? (long)a.CreatorId : null;
					break;
				case "GameUpdate" when universes.TryGetValue(id, out var u):
					name = u.Name; link = "games/" + id; abuser ??= UserCreator(u);
					break;
				case "Badge" when badges.TryGetValue(id, out var b):
					name = b.Name; link = "games/" + (long)b.UniverseId;
					abuser ??= UserCreator(badgeGames.GetValueOrDefault((long)b.UniverseId));
					break;
				case "Message" when messages.TryGetValue(id, out var m):
					name = m.Subject; text = m.Body; abuser ??= (long)m.SenderId;
					break;
				case "Group" when groups.TryGetValue(id, out var g):
					name = g.Name; link = "groups/" + id; abuser ??= (long?)g.OwnerId;
					break;
				default:
					found = false;
					break;
			}
			if (abuser == (long)r.ReporterId && t != "User") abuser = null; // reporting your own stuff
			long? pid = r.PlaceId;
			string? placeName = pid != null && places.TryGetValue(pid.Value, out var gp) ? (string)gp.Name : null;
			return new
			{
				id = (long)r.Id, reporterId = (long)r.ReporterId, reporterVerified = (bool)r.ReporterVerified,
				targetType = t, targetId = id, targetName = name, targetText = text, targetLink = link, targetFound = found,
				abuserId = abuser, category = (string)r.Category, comment = (string?)r.Comment, source = (string)r.Source,
				placeId = (long?)r.PlaceId, placeName, jobId = (string?)r.JobId, chatLog = (string?)r.ChatLog,
				created = (DateTime)r.Created, status = (string)r.Status, handledBy = (long?)r.HandledBy,
				handledAt = (DateTime?)r.HandledAt, handledNote = (string?)r.HandledNote
			};
		}).ToList();

		var names = (await _sql.TryQueryAsync("users", "SELECT Id, Username FROM Users WHERE Id IN (SELECT value FROM OPENJSON(@j))", new
		{
			j = J(items.SelectMany(i => new[] { i.reporterId, i.abuserId ?? 0, i.handledBy ?? 0, i.targetType == "User" ? i.targetId : 0 }).Where(x => x > 0))
		})).ToDictionary(x => (long)x.Id, x => (string)x.Username);

		// how many reports each reported user has had in total, so repeat offenders stand out
		var against = items.Where(i => i.abuserId != null).Select(i => i.abuserId!.Value).Distinct().ToList();
		var tally = against.Count == 0 ? new Dictionary<long, int>() :
			(await c.QueryAsync<(long Id, int N)>("SELECT AbuserId, COUNT(*) FROM AbuseReports WHERE AbuserId IN (SELECT value FROM OPENJSON(@j)) GROUP BY AbuserId", new { j = J(against) }))
			.ToDictionary(x => x.Id, x => x.N);

		return Ok(new
		{
			total,
			counts = Statuses.ToDictionary(s => s, s => counts.GetValueOrDefault(s)),
			data = items.Select(i => new
			{
				i.id, i.reporterId, reporterName = names.GetValueOrDefault(i.reporterId), i.reporterVerified,
				i.targetType, i.targetId, targetName = i.targetType == "User" ? names.GetValueOrDefault(i.targetId) : i.targetName,
				i.targetText, i.targetLink, targetFound = i.targetType != "User" ? i.targetFound : names.ContainsKey(i.targetId),
				i.abuserId, abuserName = i.abuserId == null ? null : names.GetValueOrDefault(i.abuserId.Value),
				abuserReports = i.abuserId == null ? 0 : tally.GetValueOrDefault(i.abuserId.Value),
				i.category, i.comment, i.source, i.placeId, i.placeName, i.jobId, i.chatLog, i.created, i.status,
				i.handledBy, handledByName = i.handledBy == null ? null : names.GetValueOrDefault(i.handledBy.Value), i.handledAt, i.handledNote
			})
		});
	}

	public class HandleBody
	{
		public long[]? ids { get; set; }
		public string? status { get; set; } // Resolved | Dismissed | Open
		public string? note { get; set; }
	}

	/// <summary>
	/// Marks reports handled (or opens them again).
	/// </summary>
	[HttpPost("reports/handle")]
	[Perm("moderation.reports")]
	public async Task<IActionResult> Handle([FromBody] HandleBody b)
	{
		var ids = (b.ids ?? Array.Empty<long>()).Where(x => x > 0).Distinct().ToArray();
		if (ids.Length == 0 || ids.Length > 200) return Bad("Pick between 1 and 200 reports.");
		var st = Statuses.FirstOrDefault(s => string.Equals(s, b.status, StringComparison.OrdinalIgnoreCase));
		if (st == null) return Bad("Unknown status.");
		var note = string.IsNullOrWhiteSpace(b.note) ? null : b.note.Trim();
		if (note?.Length > 1000) note = note[..1000];
		var open = st == "Open";
		var n = await _sql.ExecAsync("usermoderation", """
			UPDATE AbuseReports SET Status = @st, HandledBy = @by, HandledAt = @at, HandledNote = @note
			WHERE Id IN (SELECT value FROM OPENJSON(@j))
			""", new { st, by = open ? (long?)null : AdminId, at = open ? (DateTime?)null : DateTime.UtcNow, note = open ? null : note, j = J(ids) });
		AuditTarget("reports", string.Join(",", ids.Take(20)));
		Audit(new { status = st, note, count = n });
		return Ok(new { updated = n });
	}
}
