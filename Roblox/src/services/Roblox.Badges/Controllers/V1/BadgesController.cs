using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Badges.Database;
using Roblox.Users.Client;

namespace Roblox.Badges.Controllers;

[ApiController]
public class BadgesController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly UsersClient _users;

	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public BadgesController(AppDbContext db, AuthClient auth, UsersClient users, Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_filter = filter;
		_db = db;
		_auth = auth;
		_users = users;
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	private static IActionResult Missing() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "The badge is invalid." } } }) { StatusCode = 404 };

	private static string Stamp(DateTime d) => d.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

	private async Task<long?> MeAsync()
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]); // check session
		return check?.UserId;
	}

	private async Task<string> NameAsync(long userId)
	{
		try
		{
			var u = await _users.GetByIdAsync(userId);
			if (u != null) return u.Name;
		}
		catch { }
		return "Unknown"; // users unreachable
	}

	private static int Take(int? limit) => limit switch { 10 or 25 or 50 or 100 => limit.Value, _ => 10 };

	private record UniverseInfo(string Name, long RootPlaceId, long Visits, DateTime At);
	private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, UniverseInfo> Universes = new();

	// awarding game name/root place + visits for the win rate, cached a minute
	private async Task<UniverseInfo> UniverseAsync(long universeId)
	{
		if (Universes.TryGetValue(universeId, out var c) && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(1)) return c;
		var info = c ?? new UniverseInfo("", 0, 0, DateTime.MinValue);
		try
		{
			var resolver = HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.IServiceResolver>();
			var http = HttpContext.RequestServices.GetRequiredService<IHttpClientFactory>();
			var key = HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Internal:AccessKey"] ?? "";
			var svc = await resolver.GetServiceAsync("games");
			var ep = svc.PickEndpoint();
			using var client = http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(5);
			using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + "/i1/universes/" + universeId);
			req.Headers.Add("X-Internal-Key", key);
			using var res = await client.SendAsync(req);
			if (res.IsSuccessStatusCode)
			{
				using var doc = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync());
				var r = doc.RootElement;
				info = new UniverseInfo(r.GetProperty("name").GetString() ?? "", r.GetProperty("rootPlaceId").GetInt64(),
					r.TryGetProperty("visits", out var v) ? v.GetInt64() : 0, DateTime.UtcNow);
				Universes[universeId] = info;
			}
		}
		catch { } // games down, keep what we had
		return info;
	}

	// game managers (group roles with ManageGroupGames) can edit its badges too
	private async Task<bool> CanManageGameAsync(long universeId, long userId)
	{
		var u = await UniverseAsync(universeId);
		if (u.RootPlaceId <= 0) return false;
		try
		{
			var resolver = HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.IServiceResolver>();
			var http = HttpContext.RequestServices.GetRequiredService<IHttpClientFactory>();
			var key = HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Internal:AccessKey"] ?? "";
			var ep = (await resolver.GetServiceAsync("games")).PickEndpoint();
			using var client = http.CreateClient();
			using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + "/i1/places/" + u.RootPlaceId + "/canmanage/" + userId);
			req.Headers.Add("X-Internal-Key", key);
			using var res = await client.SendAsync(req);
			if (!res.IsSuccessStatusCode) return false;
			using var doc = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			return doc.RootElement.GetProperty("canManage").GetBoolean();
		}
		catch { return false; }
	}

	// win rate = awards per visit (0..1), what the game page turns into the rarity label
	private static object StatsRow(Database.Models.Badge b, long pastDay, long visits) => new
	{
		pastDayAwardedCount = pastDay,
		awardedCount = b.AwardCount,
		winRatePercentage = visits <= 0 ? (b.AwardCount > 0 ? 1.0 : 0.0) : Math.Min(1.0, (double)b.AwardCount / visits)
	};

	private async Task<object> BadgeRowAsync(Database.Models.Badge b)
	{
		var day = DateTime.UtcNow.AddDays(-1);
		var pastDay = await _db.BadgeAwards.CountAsync(x => x.BadgeId == b.Id && x.Awarded >= day);
		var u = await UniverseAsync(b.UniverseId);
		return new
		{
			id = b.Id,
			name = b.Name,
			description = b.Description,
			displayName = b.Name,
			displayDescription = b.Description,
			enabled = b.Enabled,
			iconImageId = b.IconImageId,
			displayIconImageId = b.IconImageId,
			created = Stamp(b.Created),
			updated = Stamp(b.Updated),
			statistics = StatsRow(b, pastDay, u.Visits),
			awardingUniverse = new { id = b.UniverseId, name = u.Name, rootPlaceId = u.RootPlaceId }
		};
	}

	private async Task<object> BadgeRowV2Async(Database.Models.Badge b)
	{
		var row = await BadgeRowAsync(b);
		var dict = new Dictionary<string, object?>();
		foreach (var p in row.GetType().GetProperties()) dict[p.Name] = p.GetValue(row);
		dict["awarder"] = new
		{
			id = b.CreatorId,
			type = b.CreatorType == 1 ? "Group" : "User",
			name = b.CreatorType == 1 ? "" : await NameAsync(b.CreatorId)
		};
		return dict;
	}

	/// <summary>
	/// Gets a badge.
	/// </summary>
	[HttpGet("/v1/badges/{badgeId}")]
	public async Task<IActionResult> Badge(long badgeId)
	{
		var b = await _db.Badges.FindAsync(badgeId);
		if (b == null) return Missing();
		return Ok(await BadgeRowAsync(b));
	}

	public class UpdateBadgeRequest
	{
		public string? name { get; set; }
		public string? description { get; set; }
		public bool? enabled { get; set; }
	}

	/// <summary>
	/// Updates a badge. Owner only.
	/// </summary>
	[HttpPatch("/v1/badges/{badgeId}")]
	public async Task<IActionResult> UpdateBadge(long badgeId, [FromBody] UpdateBadgeRequest request)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var b = await _db.Badges.FindAsync(badgeId);
		if (b == null || (b.CreatorId != me.Value && !await CanManageGameAsync(b.UniverseId, me.Value))) return Missing();
		if (request.name != null && request.name != b.Name)
		{
			if (await _filter.CheckNameAsync(request.name, me.Value, 1) is { } badName) return badName;
			b.Name = request.name;
		}
		if (request.description != null)
		{
			var desc = await _filter.PublicAsync(request.description, me.Value);
			if (desc == null) return Roblox.TextFilter.Client.TextFilterClient.Down();
			b.Description = desc;
		}
		if (request.enabled != null) b.Enabled = request.enabled.Value;
		b.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(await BadgeRowAsync(b));
	}

	/// <summary>
	/// Gets universe badges.
	/// </summary>
	[HttpGet("/v1/universes/{universeId}/badges")]
	public async Task<IActionResult> UniverseBadges(long universeId,
		[FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
	{
		var take = Take(limit);
		var desc = !string.Equals(sortOrder, "Asc", StringComparison.OrdinalIgnoreCase);
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var q = _db.Badges.Where(x => x.UniverseId == universeId);
		q = desc ? q.Where(x => after == 0 || x.Id < after).OrderByDescending(x => x.Id)
			: q.Where(x => x.Id > after).OrderBy(x => x.Id);
		var rows = await q.Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var data = new List<object>();
		foreach (var b in page) data.Add(await BadgeRowAsync(b));
		return Ok(new
		{
			previousPageCursor = (string?)null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data
		});
	}

	/// <summary>
	/// Gets user badges.
	/// </summary>
	[HttpGet("/v1/users/{userId}/badges")]
	public async Task<IActionResult> UserBadges(long userId,
		[FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
	{
		var take = Take(limit);
		var desc = !string.Equals(sortOrder, "Asc", StringComparison.OrdinalIgnoreCase);
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var q = _db.BadgeAwards.Where(x => x.UserId == userId);
		q = desc ? q.Where(x => after == 0 || x.Id < after).OrderByDescending(x => x.Id)
			: q.Where(x => x.Id > after).OrderBy(x => x.Id);
		var rows = await q.Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var data = new List<object>();
		foreach (var a in page)
		{
			var b = await _db.Badges.FindAsync(a.BadgeId);
			if (b != null) data.Add(await BadgeRowV2Async(b));
		}
		return Ok(new
		{
			previousPageCursor = (string?)null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data
		});
	}

	/// <summary>
	/// Gets award dates for badges.
	/// </summary>
	[HttpGet("/v1/users/{userId}/badges/awarded-dates")]
	public async Task<IActionResult> AwardedDates(long userId, [FromQuery] string? badgeIds)
	{
		var ids = (badgeIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
			.Select(s => long.TryParse(s.Trim(), out var t) ? t : -1).Where(t => t > 0).ToList();
		var data = new List<object>();
		if (ids.Count > 0)
		{
			var rows = await _db.BadgeAwards.Where(x => x.UserId == userId && ids.Contains(x.BadgeId)).ToListAsync();
			foreach (var r in rows) data.Add(new { badgeId = r.BadgeId, awardedDate = Stamp(r.Awarded) });
		}
		return Ok(new { data });
	}

	/// <summary>
	/// Removes a user's award. Self or badge owner.
	/// </summary>
	[HttpDelete("/v1/user/{userId}/badges/{badgeId}")]
	public async Task<IActionResult> RemoveAward(long userId, long badgeId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var b = await _db.Badges.FindAsync(badgeId);
		if (b == null) return Missing();
		if (me.Value != userId && b.CreatorId != me.Value) return Denied();
		var row = await _db.BadgeAwards.FirstOrDefaultAsync(x => x.UserId == userId && x.BadgeId == badgeId);
		if (row != null)
		{
			_db.BadgeAwards.Remove(row);
			b.AwardCount = Math.Max(0, b.AwardCount - 1);
			await _db.SaveChangesAsync();
		}
		return Ok(new { });
	}

	/// <summary>
	/// Removes own award.
	/// </summary>
	[HttpDelete("/v1/user/badges/{badgeId}")]
	public async Task<IActionResult> RemoveOwnAward(long badgeId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var row = await _db.BadgeAwards.FirstOrDefaultAsync(x => x.UserId == me.Value && x.BadgeId == badgeId);
		if (row != null)
		{
			_db.BadgeAwards.Remove(row);
			var b = await _db.Badges.FindAsync(badgeId);
			if (b != null) b.AwardCount = Math.Max(0, b.AwardCount - 1);
			await _db.SaveChangesAsync();
		}
		return Ok(new { });
	}
}
