using Dapper;
using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;
using System.Text.Json;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Games (universes), running game servers and sponsored/user ads.
/// </summary>
public class GamesController : AdminBase
{
	private readonly Internal _i;
	private readonly Sql _sql;
	private readonly IHttpClientFactory _http;
	private readonly IConfiguration _config;

	public GamesController(Internal i, Sql sql, IHttpClientFactory http, IConfiguration config)
	{
		_i = i;
		_sql = sql;
		_http = http;
		_config = config;
	}

	private async Task<Dictionary<long, string>> UserNamesAsync(IEnumerable<long> ids) =>
		(await _sql.TryQueryAsync("users", "SELECT Id, Username FROM Users WHERE Id IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(ids.Distinct()) }))
			.ToDictionary(x => (long)x.Id, x => (string)x.Username);

	private async Task<Dictionary<long, string>> GroupNamesAsync(IEnumerable<long> ids) =>
		(await _sql.TryQueryAsync("groups", "SELECT Id, Name FROM Groups WHERE Id IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(ids.Distinct()) }))
			.ToDictionary(x => (long)x.Id, x => (string)x.Name);

	[HttpGet("games")]
	[Perm("games.view")]
	public async Task<IActionResult> List([FromQuery] string? keyword, [FromQuery] string? filter, [FromQuery] string? sort, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
	{
		pageSize = Math.Clamp(pageSize, 10, 200);
		var kw = (keyword ?? "").Trim();
		var where = new List<string>();
		if (kw != "") where.Add(long.TryParse(kw, out _) ? "(u.Id = @id OR u.RootPlaceId = @id OR u.Name LIKE @kw)" : "u.Name LIKE @kw");
		where.Add(filter switch
		{
			"public" => "u.IsActive = 1",
			"private" => "u.IsActive = 0",
			"playing" => "EXISTS (SELECT 1 FROM Servers s WHERE s.UniverseId = u.Id AND s.Status = 'Running' AND s.Playing > 0)",
			"paid" => "u.IsForSale = 1",
			_ => "1 = 1"
		});
		var order = sort switch { "visits" => "u.Visits DESC", "playing" => "Playing DESC", "updated" => "u.Updated DESC", "name" => "u.Name ASC", _ => "u.Id DESC" };
		var p = new { id = long.TryParse(kw, out var n) ? n : 0, kw = "%" + kw + "%", skip = (Math.Max(1, page) - 1) * pageSize, take = pageSize };
		var w = " WHERE " + string.Join(" AND ", where);
		using var c = _sql.Open("games");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Universes u" + w, p);
		var rows = (await c.QueryAsync("""
			SELECT u.Id, u.Name, u.CreatorId, u.CreatorType, u.RootPlaceId, u.IsActive, u.IsFriendsOnly, u.IsForSale, u.Price, u.Visits, u.Created, u.Updated,
				ISNULL((SELECT SUM(s.Playing) FROM Servers s WHERE s.UniverseId = u.Id AND s.Status = 'Running'), 0) AS Playing,
				(SELECT COUNT(*) FROM Favorites f WHERE f.UniverseId = u.Id) AS Favorites,
				(SELECT COUNT(*) FROM Votes v WHERE v.UniverseId = u.Id AND v.Up = 1) AS UpVotes,
				(SELECT COUNT(*) FROM Votes v WHERE v.UniverseId = u.Id AND v.Up = 0) AS DownVotes
			FROM Universes u
			""" + w + " ORDER BY " + order + " OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", p)).ToList();
		var users = await UserNamesAsync(rows.Where(r => (string)r.CreatorType != "Group").Select(r => (long)r.CreatorId));
		var groups = await GroupNamesAsync(rows.Where(r => (string)r.CreatorType == "Group").Select(r => (long)r.CreatorId));
		return Ok(new
		{
			total,
			data = rows.Select(r => new
			{
				id = (long)r.Id, name = (string)r.Name, creatorId = (long)r.CreatorId, creatorType = (string)r.CreatorType,
				creatorName = (string)r.CreatorType == "Group" ? groups.GetValueOrDefault((long)r.CreatorId) : users.GetValueOrDefault((long)r.CreatorId),
				rootPlaceId = (long)r.RootPlaceId, isActive = (bool)r.IsActive, isFriendsOnly = (bool)r.IsFriendsOnly, isForSale = (bool)r.IsForSale, price = (long)r.Price,
				visits = (long)r.Visits, playing = (int)r.Playing, favorites = (int)r.Favorites, upVotes = (int)r.UpVotes, downVotes = (int)r.DownVotes,
				created = (DateTime)r.Created, updated = (DateTime)r.Updated
			})
		});
	}

	[HttpGet("games/{universeId:long}")]
	[Perm("games.view")]
	public async Task<IActionResult> Detail(long universeId)
	{
		var p = new { universeId };
		var u = (await _sql.QueryAsync("games", "SELECT * FROM Universes WHERE Id = @universeId", p)).FirstOrDefault();
		if (u == null) return Missing("The universe does not exist.");
		var places = await _sql.QueryAsync("games", "SELECT Id, Name, MaxPlayers, Created, Updated FROM Places WHERE UniverseId = @universeId ORDER BY Id", p);
		var passes = await _sql.QueryAsync("games", "SELECT Id, Name, Price, IsForSale, Sales, IconImageAssetId, Created FROM Passes WHERE UniverseId = @universeId ORDER BY Id", p);
		var products = await _sql.QueryAsync("games", "SELECT ProductId AS Id, Name, PriceInRobux, IconImageAssetId, Created FROM DeveloperProducts WHERE UniverseId = @universeId ORDER BY Id", p);
		var servers = await _sql.QueryAsync("games", "SELECT Id, PlaceId, PrivateServerId, Status, Playing, MaxPlayers, PlayerIds, Fps, Ping, Created, LastHeartbeat FROM Servers WHERE UniverseId = @universeId AND Status <> 'Closed' ORDER BY Created DESC", p);
		var privateServers = await _sql.QueryAsync("games", "SELECT Id, OwnerId, Name, IsActive, SubscriptionActive, Price, ExpiresAt, Created FROM PrivateServers WHERE UniverseId = @universeId ORDER BY Id DESC", p);
		var badges = await _sql.TryQueryAsync("badges", "SELECT Id, Name, Enabled, AwardCount, Created FROM Badges WHERE UniverseId = @universeId ORDER BY Id", p);
		var stats = new
		{
			plays = await _sql.TryScalarAsync<int>("games", "SELECT COUNT(*) FROM Plays WHERE UniverseId = @universeId", p),
			uniquePlayers = await _sql.TryScalarAsync<int>("games", "SELECT COUNT(DISTINCT UserId) FROM Plays WHERE UniverseId = @universeId", p),
			plays7d = await _sql.TryScalarAsync<int>("games", "SELECT COUNT(*) FROM Plays WHERE UniverseId = @universeId AND Created > DATEADD(day, -7, SYSUTCDATETIME())", p),
			favorites = await _sql.TryScalarAsync<int>("games", "SELECT COUNT(*) FROM Favorites WHERE UniverseId = @universeId", p),
			follows = await _sql.TryScalarAsync<int>("followings", "SELECT COUNT(*) FROM UniverseFollows WHERE UniverseId = @universeId", p),
			upVotes = await _sql.TryScalarAsync<int>("games", "SELECT COUNT(*) FROM Votes WHERE UniverseId = @universeId AND Up = 1", p),
			downVotes = await _sql.TryScalarAsync<int>("games", "SELECT COUNT(*) FROM Votes WHERE UniverseId = @universeId AND Up = 0", p),
			passSales = await _sql.TryScalarAsync<int>("games", "SELECT COUNT(*) FROM PassOwners o JOIN Passes x ON x.Id = o.GamePassId WHERE x.UniverseId = @universeId", p),
			receipts = await _sql.TryScalarAsync<int>("games", "SELECT COUNT(*) FROM Receipts WHERE UniverseId = @universeId", p),
			productRevenue = await _sql.TryScalarAsync<long>("games", "SELECT ISNULL(SUM(Price), 0) FROM Receipts WHERE UniverseId = @universeId", p),
			dataStoreEntries = await _sql.TryScalarAsync<int>("games", "SELECT COUNT(*) FROM DataStoreEntries WHERE UniverseId = @universeId", p),
			editors = await _sql.TryScalarAsync<int>("games", "SELECT COUNT(*) FROM Editors WHERE UniverseId = @universeId", p)
		};
		long creatorId = u.CreatorId;
		var creatorName = (string)u.CreatorType == "Group"
			? (await GroupNamesAsync(new[] { creatorId })).GetValueOrDefault(creatorId)
			: (await UserNamesAsync(new[] { creatorId })).GetValueOrDefault(creatorId);
		return Ok(new { universe = u, creatorName, places, passes, products, servers, privateServers, badges, stats });
	}

	public class PatchBody
	{
		public string? name { get; set; }
		public string? description { get; set; }
		public bool? isActive { get; set; }
		public bool? isFriendsOnly { get; set; }
		public bool? allowPrivateServers { get; set; }
		public bool? isForSale { get; set; }
	}

	[HttpPatch("games/{universeId:long}")]
	[Perm("games.edit")]
	public async Task<IActionResult> Patch(long universeId, [FromBody] PatchBody b)
	{
		var before = (await _sql.QueryAsync("games", "SELECT Name, IsActive, IsFriendsOnly, AllowPrivateServers, IsForSale FROM Universes WHERE Id = @universeId", new { universeId })).FirstOrDefault();
		if (before != null) Audit(new { before = new { name = (string)before.Name, isActive = (bool)before.IsActive, isFriendsOnly = (bool)before.IsFriendsOnly, allowPrivateServers = (bool)before.AllowPrivateServers, isForSale = (bool)before.IsForSale } });
		return Pass(await _i.CallAsync("games", "PATCH", "/i1/admin/universes/" + universeId, b));
	}

	[HttpPost("games/{universeId:long}/shutdown")]
	[Perm("servers.manage")]
	public async Task<IActionResult> ShutdownAll(long universeId) =>
		Pass(await _i.CallAsync("games", "POST", "/i1/admin/universes/" + universeId + "/shutdown", new { }, TimeSpan.FromMinutes(2)));

	// --- servers

	[HttpGet("servers")]
	[Perm("servers.view")]
	public async Task<IActionResult> Servers([FromQuery] bool includeClosed = false)
	{
		var rows = (await _sql.QueryAsync("games", "SELECT TOP 300 s.Id, s.PlaceId, s.UniverseId, u.Name AS GameName, s.PrivateServerId, s.Status, s.Address, s.Port, s.MaxPlayers, s.Playing, s.PlayerIds, s.Fps, s.Ping, s.Created, s.LastHeartbeat, s.EmptySince FROM Servers s LEFT JOIN Universes u ON u.Id = s.UniverseId"
			+ (includeClosed ? "" : " WHERE s.Status <> 'Closed'") + " ORDER BY s.Created DESC")).ToList();
		var ids = rows.SelectMany(r => ((string)(r.PlayerIds ?? "")).Split(',', StringSplitOptions.RemoveEmptyEntries)).Select(long.Parse).ToList();
		var names = await UserNamesAsync(ids);
		object? arbiter = null;
		try
		{
			using var c = _http.CreateClient();
			c.Timeout = TimeSpan.FromSeconds(5);
			arbiter = JsonDocument.Parse(await c.GetStringAsync((_config["Arbiter:BaseUrl"] ?? "http://127.0.0.1:64990").TrimEnd('/') + "/gameservers")).RootElement.Clone();
		}
		catch { }
		return Ok(new
		{
			data = rows.Select(r => new
			{
				jobId = (Guid)r.Id, placeId = (long)r.PlaceId, universeId = (long)r.UniverseId, gameName = (string?)r.GameName, privateServerId = (long)r.PrivateServerId,
				kind = (long)r.PrivateServerId == -1 ? "TeamCreate" : (long)r.PrivateServerId == -2 ? "TeamTest" : (long)r.PrivateServerId > 0 ? "Private" : "Public",
				status = (string)r.Status, address = (string?)r.Address, port = (int)r.Port, maxPlayers = (int)r.MaxPlayers, playing = (int)r.Playing,
				players = ((string)(r.PlayerIds ?? "")).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).Select(id => new { id, name = names.GetValueOrDefault(id) }),
				fps = (double?)Convert.ToDouble(r.Fps), ping = (int?)Convert.ToInt32(r.Ping), created = (DateTime)r.Created, lastHeartbeat = (DateTime?)r.LastHeartbeat
			}),
			arbiter
		});
	}

	[HttpPost("servers/{jobId:guid}/shutdown")]
	[Perm("servers.manage")]
	public async Task<IActionResult> Shutdown(Guid jobId) => Pass(await _i.PostAsync("games", "/i1/admin/servers/" + jobId + "/shutdown", new { }));

	public class KickBody { public long userId { get; set; } public string? message { get; set; } }

	[HttpPost("servers/{jobId:guid}/kick")]
	[Perm("servers.manage")]
	public async Task<IActionResult> Kick(Guid jobId, [FromBody] KickBody b) => Pass(await _i.PostAsync("games", "/i1/admin/servers/" + jobId + "/kick", b));

	public class ExecuteBody { public string? script { get; set; } }

	[HttpPost("servers/{jobId:guid}/execute")]
	[Perm("servers.execute")]
	public async Task<IActionResult> Execute(Guid jobId, [FromBody] ExecuteBody b) => Pass(await _i.PostAsync("games", "/i1/admin/servers/" + jobId + "/execute", b));

	// --- user ads

	[HttpGet("ads")]
	[Perm("ads.moderate")]
	public async Task<IActionResult> Ads([FromQuery] string? status)
	{
		var s = string.IsNullOrEmpty(status) ? "Pending" : status;
		var rows = (await _sql.QueryAsync("games", "SELECT TOP 200 Id, CreatorId, Name, Size, ImageAssetId, TargetUrl, TargetId, TargetName, TargetType, Bid, TotalBid, Impressions, Clicks, RunStart, RunEnd, ModerationStatus, Created FROM UserAds WHERE Deleted = 0 AND ModerationStatus = @s ORDER BY Id DESC", new { s })).ToList();
		var names = await UserNamesAsync(rows.Select(r => (long)r.CreatorId));
		var counts = await _sql.QueryAsync("games", "SELECT ModerationStatus AS Status, COUNT(*) AS N FROM UserAds WHERE Deleted = 0 GROUP BY ModerationStatus");
		return Ok(new { data = rows.Select(r => new { ad = r, creatorName = names.GetValueOrDefault((long)r.CreatorId) }), counts });
	}

	public class AdBody { public bool approve { get; set; } }

	[HttpPost("ads/{id:long}/moderate")]
	[Perm("ads.moderate")]
	public async Task<IActionResult> ModerateAd(long id, [FromBody] AdBody b) => Pass(await _i.PostAsync("games", "/i1/user-ads/" + id + "/moderate", b));
}
