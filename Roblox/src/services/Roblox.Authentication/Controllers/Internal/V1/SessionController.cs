using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Roblox.Authentication.Database;
using Roblox.Authentication.Api.Internal;
using Roblox.Authentication.Services;

namespace Roblox.Authentication.Controllers.Internal.V1;

[ApiController]
[Route("/i1")]
[ApiExplorerSettings(GroupName = "i1")]
public class SessionController : ControllerBase
{

	private readonly AuthTokenService _tokens;
	private readonly IDistributedCache _cache;
	private readonly string _key;

	public SessionController(AuthTokenService tokens, IDistributedCache cache, IConfiguration config)
	{
		_tokens = tokens;
		_cache = cache;
		_key = config["Internal:AccessKey"] ?? "";
	}

	public class ValidateRequest
	{
		public string? cookie { get; set; }
		public bool allowModerated { get; set; }
	}

	/// <summary>
	/// Validates a session cookie.
	/// </summary>
	/// <response code="200">
	/// OK
	/// </response>
	/// <response code="401">
	/// 0: Authorization has been denied for this request.
	/// </response>
	/// <response code="403">
	/// 0: Invalid access key
	/// </response>
	[HttpPost("sessions/validate")]
	public async Task<IActionResult> Validate([FromBody] ValidateRequest request)
	{
		if (!InternalAuth.KeyOk(Request, _key)) return InternalAuth.Denied();

		var session = await _tokens.ValidateSessionAsync(request.cookie); // check session
		if (session == null)
			return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

		// usermoderation sets this, a punished user is logged out everywhere but not-approved
		var moderated = await _cache.GetStringAsync("moderated:" + session.UserId) != null;
		if (moderated && !request.allowModerated)
			return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

		await _tokens.TouchAsync(request.cookie, null); // "last active" in the security tab; the caller is a service, not the visitor
		return Ok(new { userId = session.UserId, csrf = session.CsrfToken, moderated });
	}

	public class PeekTicketRequest { public string? ticket { get; set; } }

	/// <summary>
	/// Whose game launch ticket this is, without using it up (the client still redeems it). The player launcher's
	/// anticheat session (games) is tied to the user this way. Moderated users get 401 like validate.
	/// </summary>
	[HttpPost("authentication-tickets/peek")]
	public async Task<IActionResult> PeekTicket([FromBody] PeekTicketRequest request)
	{
		if (!InternalAuth.KeyOk(Request, _key)) return InternalAuth.Denied();
		var t = (request.ticket ?? "").Trim();
		var uid = t.Length is 0 or > 200 ? null : await _cache.GetStringAsync("authticket:" + t); // same key as AuthenticationTicketController
		if (uid == null || !long.TryParse(uid, out var userId))
			return Unauthorized(new { errors = new[] { new { code = 1, message = "The authentication ticket is invalid or has expired." } } });
		if (await _cache.GetStringAsync("moderated:" + userId) != null)
			return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
		return Ok(new { userId });
	}

}
