using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Games.Database;
using Roblox.Users.Client;

namespace Roblox.Games.Controllers;

/// <summary>
/// develop.roblox.com GameUpdateNotifications (2021): the Configure Game "Game Updates" tab. Updates are stored by the
/// notifications service, which puts a GameUpdate entry in every follower's notification stream.
/// One update per game per week, 60 characters (2019 configure page).
/// </summary>
[ApiController]
public class GameUpdateNotificationsController : ControllerBase
{
	public const int MaxLength = 60;
	public static readonly TimeSpan Cooldown = TimeSpan.FromDays(7);

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly UsersClient _users;
	private readonly GameAccess _access;

	public GameUpdateNotificationsController(AppDbContext db, AuthClient auth, UsersClient users, GameAccess access)
	{
		_db = db;
		_auth = auth;
		_users = users;
		_access = access;
	}

	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;
	private static IActionResult Err(int status, int code, string message) => new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };
	private static IActionResult Denied() => Err(401, 0, "Authorization has been denied for this request.");

	// the body is a bare json string ("Rthro avatars are now available!")
	private async Task<string?> ReadTextAsync()
	{
		using var r = new StreamReader(Request.Body);
		var raw = (await r.ReadToEndAsync()).Trim();
		if (raw.Length == 0) return null;
		try { return JsonSerializer.Deserialize<string>(raw); }
		catch (JsonException) { return raw.StartsWith("{") ? null : raw; } // form posts send it plain
	}

	private async Task<(Database.Models.Universe? u, IActionResult? err, long me)> ManagedAsync(long universeId)
	{
		var me = await MeAsync();
		if (me == null) return (null, Denied(), 0);
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null) return (null, Err(404, 0, "{universeId} is invalid."), me.Value);
		if (!await _access.CanManageAsync(me.Value, u)) return (null, Err(403, 0, "User is not authorized for this action on the universe."), me.Value);
		return (u, null, me.Value);
	}

	/// <summary>
	/// Filters game update text.
	/// </summary>
	/// <response code="400">Called with invalid arguments.</response>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	/// <response code="500">The text filter service is unavailable.</response>
	[HttpPost("/v1/gameUpdateNotifications/filter")]
	public async Task<IActionResult> Filter()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var text = (await ReadTextAsync())?.Trim();
		if (string.IsNullOrEmpty(text)) return Err(400, 0, "Called with invalid arguments.");
		var filtered = await _access.FilterAsync(text, me.Value);
		if (filtered == null) return Err(500, 0, "The text filter service is unavailable.");
		return Ok(new { filteredGameUpdateText = filtered, isFiltered = filtered != text, moderationLevel = filtered != text ? "Moderated" : "Approved" });
	}

	/// <summary>
	/// Retrieves historical records of game update messages.
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	/// <response code="403">User is not authorized for this action on the universe.</response>
	/// <response code="404">{universeId} is invalid.</response>
	/// <response code="500">The Game Updates Infrastructure Service is unavailable.</response>
	[HttpGet("/v1/gameUpdateNotifications/{universeId:long}")]
	public async Task<IActionResult> History(long universeId)
	{
		var (u, err, _) = await ManagedAsync(universeId);
		if (err != null) return err;
		var (st, doc) = await _access.CallAsync("notifications", HttpMethod.Get, "/i1/game-updates/" + u!.Id);
		using var _d = doc;
		if (st != 200 || doc == null) return Err(500, 0, "The Game Updates Infrastructure Service is unavailable.");
		return Content(doc.RootElement.GetRawText(), "application/json");
	}

	/// <summary>
	/// Publishes a new Game Update Notification for a Universe.
	/// </summary>
	/// <response code="400">Called with invalid arguments.</response>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	/// <response code="403">User is not authorized for this action on the universe.</response>
	/// <response code="404">{universeId} is invalid.</response>
	/// <response code="500">The game update text is blocked by the filter.</response>
	[HttpPost("/v1/gameUpdateNotifications/{universeId:long}")]
	public async Task<IActionResult> Publish(long universeId)
	{
		var (u, err, me) = await ManagedAsync(universeId);
		if (err != null) return err;
		var text = (await ReadTextAsync())?.Trim();
		if (string.IsNullOrEmpty(text) || text.Length > MaxLength) return Err(400, 0, "Called with invalid arguments.");

		// one a week per game
		var (hs, hist) = await _access.CallAsync("notifications", HttpMethod.Get, "/i1/game-updates/" + u!.Id);
		using (hist)
		{
			if (hs != 200 || hist == null) return Err(500, 0, "The Game Updates Infrastructure Service is unavailable.");
			var last = hist.RootElement.EnumerateArray().Select(x => DateTime.Parse(x.GetProperty("createdOn").GetString()!, null, System.Globalization.DateTimeStyles.AdjustToUniversal)).DefaultIfEmpty().Max();
			if (last != default && DateTime.UtcNow - last < Cooldown) return Err(400, 0, "You can only send one game update in a week.");
		}

		var filtered = await _access.FilterAsync(text, me);
		if (filtered == null) return Err(500, 0, "The text filter service is unavailable.");
		if (filtered != text) return Err(500, 0, "The game update text is blocked by the filter.");

		var (fs, f) = await _access.CallAsync("followings", HttpMethod.Get, "/i1/universes/" + u.Id + "/followers");
		var followers = new List<long>();
		using (f)
			if (fs == 200 && f != null) followers = f.RootElement.GetProperty("userIds").EnumerateArray().Select(x => x.GetInt64()).ToList();
		var sender = await _users.GetByIdAsync(me);
		var (ps, pub) = await _access.CallAsync("notifications", HttpMethod.Post, "/i1/game-updates", new
		{
			universeId = u.Id, rootPlaceId = u.RootPlaceId, universeName = u.Name, content = text,
			creatorType = "User", creatorId = me, creatorName = sender?.Name ?? "", followerIds = followers
		});
		using var _p = pub;
		if (ps != 200 || pub == null) return Err(500, 0, "The Game Updates Infrastructure Service is unavailable.");
		return Content(pub.RootElement.GetRawText(), "application/json");
	}
}
