using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Notifications.Database;
using Roblox.Notifications.Services;

namespace Roblox.Notifications.Controllers;

/// <summary>
/// notifications.roblox.com v2 stream notifications, the nav bell.
/// </summary>
[ApiController]
public class NotificationStreamController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly Realtime _rt;

	public NotificationStreamController(AppDbContext db, AuthClient auth, Realtime rt)
	{
		_db = db;
		_auth = auth;
		_rt = rt;
	}

	private static IActionResult Denied() => new ObjectResult(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } }) { StatusCode = 401 };
	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;
	private static string Stamp(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
	private static readonly object Success = new { statusMessage = "Success" };

	/// <summary>
	/// Gets the recent entries from the notification stream.
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpGet("/v2/stream-notifications/get-recent")]
	public async Task<IActionResult> Recent([FromQuery] int startIndex = 0, [FromQuery] int maxRows = 10)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		maxRows = Math.Clamp(maxRows, 1, 50);
		var rows = await _db.Notifications.AsNoTracking().Where(n => n.UserId == me)
			.OrderByDescending(n => n.EventDate).ThenByDescending(n => n.Id)
			.Skip(Math.Max(0, startIndex)).Take(maxRows).ToListAsync();
		return Ok(rows.Select(n => new
		{
			id = n.PublicId, notificationSourceType = n.SourceType, eventDate = Stamp(n.EventDate), isInteracted = n.IsInteracted,
			metadataCollection = JsonSerializer.Deserialize<JsonElement>(n.MetadataJson), eventCount = 1
		}));
	}

	/// <summary>
	/// Gets the count of unread notifications.
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpGet("/v2/stream-notifications/unread-count")]
	public async Task<IActionResult> Unread()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var since = (await _db.States.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == me))?.LastCleared ?? DateTime.MinValue;
		var n = await _db.Notifications.CountAsync(x => x.UserId == me && x.EventDate > since);
		return Ok(new { unreadNotifications = n, statusMessage = (string?)null });
	}

	/// <summary>
	/// Clears the unread count, the stream was opened.
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpPost("/v2/stream-notifications/clear-unread")]
	public async Task<IActionResult> ClearUnread()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var st = await _db.States.FirstOrDefaultAsync(s => s.UserId == me);
		if (st == null) _db.States.Add(new Database.Models.StreamState { UserId = me.Value, LastCleared = DateTime.UtcNow });
		else st.LastCleared = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		await _rt.StreamAsync(me.Value, "NotificationsRead"); // other tabs drop their badge
		return Ok(Success);
	}

	public class InteractedBody { public string? eventId { get; set; } }

	/// <summary>
	/// Marks a notification as interacted.
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpPost("/v2/stream-notifications/mark-interacted")]
	public async Task<IActionResult> MarkInteracted([FromBody] InteractedBody b)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var n = await _db.Notifications.FirstOrDefaultAsync(x => x.UserId == me && x.PublicId == b.eventId);
		if (n != null && !n.IsInteracted)
		{
			n.IsInteracted = true;
			await _db.SaveChangesAsync();
			await _rt.StreamAsync(me.Value, "NotificationMarkedInteracted", n.PublicId);
		}
		return Ok(Success);
	}

	/// <summary>
	/// Gets notification stream metadata.
	/// </summary>
	[HttpGet("/v2/stream-notifications/metadata")]
	public IActionResult Metadata() => Ok(new { bannerDismissTimeSpan = 5000, signalRDisconnectionResponseInMilliseconds = 5000, canLaunchGameFromGameUpdate = false });

	/// <summary>
	/// Gets the latest game update of each universe (GameUpdateNotificationModel), optionally only ones after sinceDateTime.
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpGet("/v2/stream-notifications/get-latest-game-updates")]
	public async Task<IActionResult> GameUpdates([FromQuery] long[] universeIds, [FromQuery] string? sinceDateTime)
	{
		if (await MeAsync() == null) return Denied();
		var ids = (universeIds ?? Array.Empty<long>()).Distinct().Take(100).ToList();
		var q = _db.GameUpdates.AsNoTracking().Where(u => ids.Contains(u.UniverseId));
		if (DateTime.TryParse(sinceDateTime, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var since))
			q = q.Where(u => u.CreatedOn > since);
		var rows = await q.ToListAsync();
		return Ok(rows.GroupBy(u => u.UniverseId).Select(g => g.OrderByDescending(u => u.CreatedOn).First()).Select(u => new
		{
			universeId = u.UniverseId, rootPlaceId = u.RootPlaceId, createdOn = Stamp(u.CreatedOn),
			createdOnKey = Internal.GameUpdatesController.Key(u.CreatedOn), content = u.Content, universeName = u.UniverseName
		}));
	}

	public class GameUpdateReadBody { public long universeId { get; set; } public string? createdOn { get; set; } public long currentUserId { get; set; } }
	public class GameUpdateInteractedBody { public long universeId { get; set; } public string? createdOnKey { get; set; } public string? interactionType { get; set; } public long currentUserId { get; set; } }

	/// <summary>
	/// A game update was read in the Game Updates section (counts as Seen).
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpPost("/v2/stream-notifications/game-update-notification-read")]
	public async Task<IActionResult> GameUpdateRead([FromBody] GameUpdateReadBody b)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var at = DateTime.TryParse(b.createdOn, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : (DateTime?)null;
		var u = await _db.GameUpdates.Where(x => x.UniverseId == b.universeId && (at == null || x.CreatedOn <= at.Value.AddSeconds(1)))
			.OrderByDescending(x => x.CreatedOn).FirstOrDefaultAsync();
		if (u != null) await CountAsync(u.Id, me.Value, "Seen");
		return Ok(Success);
	}

	/// <summary>
	/// Seen / Played / Unfollowed on a game update notification (feeds the developer's views, play rate and unfollow rate).
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpPost("/v2/stream-notifications/game-update-notification-interacted")]
	public async Task<IActionResult> GameUpdateInteracted([FromBody] GameUpdateInteractedBody b)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var type = b.interactionType switch { "Seen" => "Seen", "Played" => "Played", "Unfollowed" => "Unfollowed", _ => null };
		if (type == null || !long.TryParse(b.createdOnKey, out var ticks)) return Ok(Success);
		var created = new DateTime(ticks, DateTimeKind.Utc);
		var u = await _db.GameUpdates.FirstOrDefaultAsync(x => x.UniverseId == b.universeId && x.CreatedOn == created);
		if (u != null)
		{
			if (type != "Seen") await CountAsync(u.Id, me.Value, "Seen"); // played or unfollowed means it was seen
			await CountAsync(u.Id, me.Value, type);
		}
		return Ok(Success);
	}

	private async Task CountAsync(long updateId, long userId, string type)
	{
		if (await _db.GameUpdateInteractions.AnyAsync(i => i.GameUpdateId == updateId && i.UserId == userId && i.Type == type)) return;
		_db.GameUpdateInteractions.Add(new Database.Models.GameUpdateInteraction { GameUpdateId = updateId, UserId = userId, Type = type });
		try { await _db.SaveChangesAsync(); } catch (DbUpdateException) { } // a double click raced the unique index
	}

	/// <summary>
	/// Gets the notification stream prompt settings.
	/// </summary>
	[HttpGet("/v2/stream-notifications/get-prompt-settings")]
	public IActionResult PromptSettings() => Ok(new { showPrompt = false, delayInHours = 0, delayInMinutes = 0 });

	/// <summary>
	/// Suppresses the notification prompt.
	/// </summary>
	[HttpPost("/v2/stream-notifications/suppress-prompt")]
	public IActionResult SuppressPrompt() => Ok(Success);
}
