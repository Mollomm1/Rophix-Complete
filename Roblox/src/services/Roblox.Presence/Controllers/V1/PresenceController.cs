using Microsoft.AspNetCore.Mvc;
using Roblox.Authentication.Client;
using Roblox.Presence.Services;

namespace Roblox.Presence.Controllers;
[ApiController]
public class PresenceController : ControllerBase
{

	private readonly AuthClient _auth;
	private readonly PresenceStore _store;
	private readonly Roblox.AccountSettings.Client.PrivacyClient _privacy;
	private readonly string _key;

	public PresenceController(AuthClient auth, PresenceStore store, IConfiguration config, Roblox.AccountSettings.Client.PrivacyClient privacy)
	{
		_privacy = privacy;
		_auth = auth;
		_store = store;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	public class PresenceQuery { public long[]? userIds { get; set; } }

	public class RegisterPresenceRequest
	{
		public string? location { get; set; }
		public long? placeId { get; set; }
		public bool disconnect { get; set; }
	}

	/// <summary>
	/// Gets presences for users.
	/// </summary>
	[HttpPost("/v1/presence/users")]
	public async Task<IActionResult> GetPresences([FromBody] PresenceQuery request)
	{
		var ids = (request.userIds ?? Array.Empty<long>()).Where(id => id > 0).Distinct().Take(200).ToList();
		var viewer = (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId ?? 0;
		var marks = new List<PresenceMark?>();
		foreach (var id in ids) marks.Add(await _store.ReadAsync(id));
		// the place and server only show to viewers the user's "who can join me" lets in (what the join button and follow use)
		var open = await Task.WhenAll(ids.Select(async (id, i) =>
			PresenceStore.TypeOf(marks[i]) != 2 || id == viewer || (await _privacy.CheckAsync("followMe", viewer, id)).allowed));
		return Ok(new { userPresences = ids.Select((id, i) => PresenceStore.Shape(id, marks[i], open[i])).ToList() });
	}

	/// <summary>
	/// Registers app presence. The website calls this every 10 seconds while a page is open.
	/// </summary>
	[HttpPost("/v1/presence/register-app-presence")]
	public async Task<IActionResult> Register([FromBody] RegisterPresenceRequest request)
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		if (check == null) return Denied();
		if (request.disconnect) await _store.DisconnectAsync(check.UserId);
		else await _store.TouchAsync(check.UserId, false);
		return Ok(new { });
	}

	public class PingRequest { public string? cookie { get; set; } public bool studio { get; set; } }

	/// <summary>
	/// Gateway reports a Roblox Studio request (studio has no heartbeat).
	/// </summary>
	[HttpPost("/i1/presence/ping")]
	public async Task<IActionResult> Ping([FromBody] PingRequest r)
	{
		if (!KeyOk()) return StatusCode(403);
		var check = await _auth.ValidateSessionAsync(r.cookie);
		if (check != null) await _store.TouchAsync(check.UserId, r.studio);
		return Ok(new { });
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) && string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	public class GameRequest
	{
		public long[]? userIds { get; set; }
		public long placeId { get; set; }
		public long rootPlaceId { get; set; }
		public long universeId { get; set; }
		public string? gameId { get; set; }
		public string? location { get; set; }
	}

	/// <summary>
	/// Games reports players in a game server (rcc join or heartbeat).
	/// </summary>
	[HttpPost("/i1/presence/game")]
	public async Task<IActionResult> InGame([FromBody] GameRequest r)
	{
		if (!KeyOk()) return StatusCode(403);
		foreach (var id in (r.userIds ?? Array.Empty<long>()).Where(x => x > 0).Distinct().Take(200))
			await _store.InGameAsync(id, r.placeId, r.rootPlaceId, r.universeId, r.gameId ?? "", r.location ?? "");
		return Ok(new { });
	}

	public class LeaveRequest { public long userId { get; set; } }

	/// <summary>
	/// Games reports a player left their game server.
	/// </summary>
	[HttpPost("/i1/presence/game/leave")]
	public async Task<IActionResult> LeftGame([FromBody] LeaveRequest r)
	{
		if (!KeyOk()) return StatusCode(403);
		await _store.LeftGameAsync(r.userId);
		return Ok(new { });
	}

}
