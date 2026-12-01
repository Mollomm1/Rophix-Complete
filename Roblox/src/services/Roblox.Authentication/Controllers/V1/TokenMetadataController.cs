using Microsoft.AspNetCore.Mvc;
using Roblox.Authentication.Api.Security;
using Roblox.Authentication.Services;

namespace Roblox.Authentication.Controllers;

/// <summary>
/// Where you're logged in (settings > security), roblox's apis/token-metadata-service shape minus ip and location:
/// we never store either.
/// The gateway sends apis.rophix.lol/token-metadata-service/ here unchanged.
/// </summary>
[ApiController]
[Route("/token-metadata-service/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class TokenMetadataController : ControllerBase
{
	private readonly AuthTokenService _tokens;

	public TokenMetadataController(AuthTokenService tokens) => _tokens = tokens;

	private static IActionResult Fail(int status, int code, string message) =>
		new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };

	/// <summary>
	/// Lists the authenticated user's sessions, the current one first.
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpGet("sessions")]
	public async Task<IActionResult> Sessions([FromQuery] string? nextCursor, [FromQuery] int desiredLimit = 25)
	{
		var cookie = Request.Cookies[RobloSecurity.CookieName];
		var s = await _tokens.ValidateSessionAsync(cookie);
		if (s == null) return Fail(401, 0, "Authorization has been denied for this request.");
		await _tokens.TouchAsync(cookie, AuthTokenService.UserAgent(HttpContext));

		var all = await _tokens.ListSessionsAsync(s.UserId, cookie);
		var limit = Math.Clamp(desiredLimit, 1, 100);
		var start = int.TryParse(nextCursor, out var c) && c > 0 ? Math.Min(c, all.Count) : 0;
		var page = all.Skip(start).Take(limit).ToList();
		var end = start + page.Count;

		return Ok(new
		{
			sessions = page.Select(x =>
			{
				var a = SessionAgent.Parse(x.Meta.Agent);
				return new
				{
					token = x.Meta.Id,
					agent = new { type = a.Type, value = a.Value, os = a.Os },
					lastAccessedTimestampEpochMilliseconds = x.Meta.LastSeen > 0 ? x.Meta.LastSeen : (long?)null,
					createdTimestampEpochMilliseconds = x.Meta.Created > 0 ? x.Meta.Created : (long?)null,
					isCurrentSession = x.Current
				};
			}),
			nextCursor = end < all.Count ? end.ToString() : "",
			hasMore = end < all.Count
		});
	}

	public class LogoutBody { public string? token { get; set; } }

	/// <summary>
	/// Logs one of the authenticated user's other sessions out.
	/// </summary>
	/// <response code="400">1: Invalid session token. 2: Use logout to end the current session.</response>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	/// <response code="403">0: Token Validation Failed</response>
	[HttpPost("logout")]
	public async Task<IActionResult> Logout([FromBody] LogoutBody body)
	{
		var cookie = Request.Cookies[RobloSecurity.CookieName];
		var s = await _tokens.ValidateSessionAsync(cookie);
		if (s == null) return Fail(401, 0, "Authorization has been denied for this request.");
		if (!string.IsNullOrEmpty(s.CsrfToken) && Request.Headers["X-CSRF-TOKEN"].ToString() != s.CsrfToken)
		{
			Response.Headers["x-csrf-token"] = s.CsrfToken;
			return Fail(403, 0, "Token Validation Failed");
		}

		var id = (body.token ?? "").Trim();
		var mine = (await _tokens.ListSessionsAsync(s.UserId, cookie)).FirstOrDefault(x => x.Meta.Id == id);
		if (mine == null) return Fail(400, 1, "Invalid session token.");
		if (mine.Current) return Fail(400, 2, "Use logout to end the current session."); // the site's own log out clears the cookie too

		await _tokens.RevokeByIdAsync(s.UserId, id);
		return Ok(new { });
	}
}

/// <summary>
/// User agent -> what the security tab shows: Browser / App / Studio, the browser or client, the os.
/// </summary>
public static class SessionAgent
{
	public record Info(string Type, string Value, string? Os);

	public static Info Parse(string? ua)
	{
		if (string.IsNullOrWhiteSpace(ua)) return new Info("Unknown", "", null);
		var u = ua;
		bool Has(string x) => u.Contains(x, StringComparison.OrdinalIgnoreCase);

		string? os =
			Has("Xbox") ? "Xbox" :
			Has("Android") ? "Android" :
			Has("iPhone") || Has("iPad") || Has("iPod") || Has("iOS") ? "iOS" :
			Has("CrOS") ? "ChromeOS" :
			Has("Windows") || Has("WinInet") ? "Windows" :
			Has("Mac OS X") || Has("Macintosh") || Has("Darwin") ? "macOS" :
			Has("Linux") ? "Linux" : null;

		if (Has("RobloxStudio") || Has("RophixStudio")) return new Info("Studio", "Studio", os);
		if (Has("ROBLOX Android App") || Has("ROBLOX iOS App") || Has("RobloxApp") || Has("Roblox/") || Has("Rophix/") || Has("RophixPlayer"))
			return new Info("App", "App", os);

		string browser =
			Has("Edg/") || Has("Edge/") ? "Edge" :
			Has("OPR/") || Has("Opera") ? "Opera" :
			Has("SamsungBrowser") ? "Samsung Internet" :
			Has("Firefox/") || Has("FxiOS") ? "Firefox" :
			Has("CriOS") || Has("Chrome/") || Has("Chromium") ? "Chrome" :
			Has("Safari/") ? "Safari" : "";
		return new Info("Browser", browser, os);
	}
}
