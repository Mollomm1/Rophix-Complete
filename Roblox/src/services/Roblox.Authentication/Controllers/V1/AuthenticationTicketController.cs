using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Roblox.Authentication.Api.Security;
using Roblox.Authentication.Services;
using Roblox.Users.Client;

namespace Roblox.Authentication.Controllers;

/// <summary>
/// 2021 game launch: the site gets a one use ticket (rbx-authentication-ticket header), hands it to the client
/// in the roblox-player: url, the client redeems it for its own session cookie.
/// </summary>
[ApiController]
[ApiExplorerSettings(GroupName = "v1")]
public class AuthenticationTicketController : ControllerBase
{
	private static readonly TimeSpan Life = TimeSpan.FromMinutes(2);
	private readonly IDistributedCache _cache;
	private readonly AuthTokenService _tokens;
	private readonly UsersClient _users;
	private readonly string? _cookieDomain;

	public AuthenticationTicketController(IDistributedCache cache, AuthTokenService tokens, UsersClient users, IConfiguration config)
	{
		_users = users;
		_cache = cache;
		_tokens = tokens;
		_cookieDomain = config["Auth:CookieDomain"];
	}

	private static IActionResult Fail(int code, string message, int status) => new ObjectResult(
		new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private static string Key(string t) => "authticket:" + t;

	// csrf-ish guard roblox used: browsers can't send this header cross site without a preflight
	private bool Negotiated() => !string.IsNullOrEmpty(Request.Headers["RBXAuthenticationNegotiation"]);

	/// <summary>
	/// Gets an authentication ticket for the logged in user (returned in the rbx-authentication-ticket header).
	/// </summary>
	/// <response code="400">2: The RBXAuthenticationNegotiation header is required.</response>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpPost("/v1/authentication-ticket")]
	public async Task<IActionResult> Create()
	{
		if (!Negotiated()) return Fail(2, "The RBXAuthenticationNegotiation header is required.", 400);
		var session = await _tokens.ValidateSessionAsync(Request.Cookies[RobloSecurity.CookieName]);
		if (session == null) return Fail(0, "Authorization has been denied for this request.", 401);
		var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(48)).ToLowerInvariant();
		await _cache.SetStringAsync(Key(ticket), session.UserId.ToString(), new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = Life });
		Response.Headers["rbx-authentication-ticket"] = ticket;
		return Ok(new { });
	}

	public class RedeemBody { public string? authenticationTicket { get; set; } }

	/// <summary>
	/// Redeems an authentication ticket: the client gets a session cookie for the ticket's user.
	/// </summary>
	/// <response code="400">1: The authentication ticket is invalid or has expired.</response>
	[HttpPost("/v1/authentication-ticket/redeem")]
	public async Task<IActionResult> Redeem([FromBody] RedeemBody b)
	{
		var t = (b.authenticationTicket ?? "").Trim();
		var uid = t.Length == 0 ? null : await _cache.GetStringAsync(Key(t));
		if (uid == null || !long.TryParse(uid, out var userId)) return Fail(1, "The authentication ticket is invalid or has expired.", 400);
		await _cache.RemoveAsync(Key(t)); // one use
		var tokens = await _tokens.CreateSessionAsync(userId);
		Response.Cookies.Append(RobloSecurity.CookieName, tokens.CookieValue, AuthTokenService.SessionCookie(_cookieDomain));
		Response.Headers["X-CSRF-TOKEN"] = tokens.CsrfToken;
		// same body as v2/login, the lua app's web login reads the user from it (UserId stayed -1 on {})
		Roblox.Users.Client.InternalUser? user = null;
		try { user = await _users.GetByIdAsync(userId); } catch { }
		return Ok(new { user = new { id = userId, name = user?.Name ?? "", displayName = user?.DisplayName ?? user?.Name ?? "" }, isBanned = false });
	}
}
