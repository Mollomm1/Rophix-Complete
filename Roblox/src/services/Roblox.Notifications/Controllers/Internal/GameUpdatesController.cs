using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Notifications.Database;
using Roblox.Notifications.Services;

namespace Roblox.Notifications.Controllers.Internal;

// game update notifications: games (develop /v1/gameUpdateNotifications) stores them here and hands over the followers
[ApiController]
public class GameUpdatesController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly Realtime _rt;
	private readonly string _key;

	public GameUpdatesController(AppDbContext db, Realtime rt, IConfiguration config)
	{
		_db = db;
		_rt = rt;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) &&
		string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	private IActionResult Key() => new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

	public static string Stamp(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
	public static string Key(DateTime d) => d.Ticks.ToString(); // createdOnKey, identifies an update together with the universe

	public class PublishBody
	{
		public long universeId { get; set; }
		public long rootPlaceId { get; set; }
		public string? universeName { get; set; }
		public string? content { get; set; }
		public string? creatorType { get; set; }
		public long creatorId { get; set; }
		public string? creatorName { get; set; }
		public long[]? followerIds { get; set; }
	}

	// GameUpdateMessageModel (develop history / publish response)
	private async Task<object> MessageAsync(Database.Models.GameUpdate u)
	{
		var counts = await _db.GameUpdateInteractions.AsNoTracking().Where(i => i.GameUpdateId == u.Id)
			.GroupBy(i => i.Type).Select(g => new { g.Key, n = g.LongCount() }).ToListAsync();
		long C(string t) => counts.FirstOrDefault(c => c.Key == t)?.n ?? 0;
		return new
		{
			universeId = u.UniverseId, createdOn = Stamp(u.CreatedOn), createdOnKey = Key(u.CreatedOn), creatorType = u.CreatorType,
			creatorId = u.CreatorId, creatorName = u.CreatorName, expiredOn = Stamp(u.CreatedOn.AddDays(7)), content = u.Content,
			impressions = C("Seen"), plays = C("Played"), unfollows = C("Unfollowed")
		};
	}

	/// <summary>
	/// Stores a game update and puts a GameUpdate entry in every follower's stream.
	/// </summary>
	[HttpPost("/i1/game-updates")]
	public async Task<IActionResult> Publish([FromBody] PublishBody b)
	{
		if (!KeyOk()) return Key();
		if (b.universeId <= 0 || string.IsNullOrWhiteSpace(b.content)) return BadRequest(new { errors = new[] { new { code = 0, message = "Called with invalid arguments." } } });
		var now = DateTime.UtcNow;
		var row = new Database.Models.GameUpdate
		{
			UniverseId = b.universeId, RootPlaceId = b.rootPlaceId, UniverseName = b.universeName ?? "", Content = b.content!,
			CreatedOn = now, CreatorType = b.creatorType ?? "User", CreatorId = b.creatorId, CreatorName = b.creatorName ?? ""
		};
		_db.GameUpdates.Add(row);
		// one GameUpdate entry per follower and game, a newer update moves it back to the top
		var followers = (b.followerIds ?? Array.Empty<long>()).Distinct().Where(x => x > 0).ToList();
		var old = await _db.Notifications.Where(n => n.SourceType == "GameUpdate" && n.RefId == b.universeId && followers.Contains(n.UserId)).ToListAsync();
		_db.Notifications.RemoveRange(old);
		var meta = JsonSerializer.Serialize(new[] { new Dictionary<string, object> { ["UniverseId"] = b.universeId, ["RootPlaceId"] = b.rootPlaceId, ["GameName"] = b.universeName ?? "" } });
		var entries = followers.Select(uid => new Database.Models.StreamNotification
		{
			PublicId = Guid.NewGuid().ToString(), UserId = uid, SourceType = "GameUpdate", RefId = b.universeId, MetadataJson = meta, EventDate = now
		}).ToList();
		_db.Notifications.AddRange(entries);
		await _db.SaveChangesAsync();
		foreach (var e in entries) await _rt.StreamAsync(e.UserId, "NewNotification", e.PublicId);
		return Ok(await MessageAsync(row));
	}

	/// <summary>
	/// A universe's updates, newest first (develop history).
	/// </summary>
	[HttpGet("/i1/game-updates/{universeId:long}")]
	public async Task<IActionResult> History(long universeId)
	{
		if (!KeyOk()) return Key();
		var rows = await _db.GameUpdates.AsNoTracking().Where(u => u.UniverseId == universeId).OrderByDescending(u => u.CreatedOn).ToListAsync();
		var list = new List<object>();
		foreach (var r in rows) list.Add(await MessageAsync(r));
		return Ok(list);
	}
}
