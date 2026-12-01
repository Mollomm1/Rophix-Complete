using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Roblox.Authentication.Api.Models;
using Roblox.Authentication.Api.Security;
using Roblox.Authentication.Database;
using Roblox.Authentication.Services;
using Roblox.ServiceDiscovery;
using Roblox.Users.Client;

namespace Roblox.Authentication.Controllers;
[ApiController]
[Route("/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class AuthenticationController : ControllerBase
{

	private readonly ServiceInfo _service;
	private readonly AppDbContext _db;
	private readonly UsersClient _users;
	private readonly AuthTokenService _tokens;
	private readonly string? _cookieDomain;
	private readonly IDistributedCache _cache;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;
	private readonly ILogger<AuthenticationController> _logger;

	public AuthenticationController(ServiceInfo service, AppDbContext db, UsersClient users, AuthTokenService tokens, IConfiguration config, IDistributedCache cache,
		IServiceResolver resolver, IHttpClientFactory http, ILogger<AuthenticationController> logger)
	{
		_cache = cache;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
		_service = service;
		_db = db;
		_users = users;
		_tokens = tokens;
		_cookieDomain = config["Auth:CookieDomain"];
		_logger = logger;
	}

	// account language -> RBXLocale, so the lua app (no site js) gets translated api text right after login
	internal static async Task SyncLocaleAsync(HttpContext ctx, IServiceResolver resolver, IHttpClientFactory http, string key, string? cookieDomain, long userId)
	{
		try
		{
			using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(800)); // never hold up login
			var svc = await resolver.GetServiceAsync("accountsettings");
			if (svc == null || !svc.Endpoints.Any()) return;
			var ep = svc.PickEndpoint();
			using var client = http.CreateClient();
			using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + "/i1/users/" + userId + "/locale");
			req.Headers.Add("X-Internal-Key", key);
			using var res = await client.SendAsync(req, cts.Token);
			if (!res.IsSuccessStatusCode) return;
			using var doc = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync(cts.Token));
			var loc = doc.RootElement.TryGetProperty("locale", out var l) && l.ValueKind == System.Text.Json.JsonValueKind.String ? l.GetString() : null;
			if (string.IsNullOrEmpty(loc) || loc == ctx.Request.Cookies["RBXLocale"]) return;
			ctx.Response.Cookies.Append("RBXLocale", loc, new CookieOptions { Domain = cookieDomain, Path = "/", Secure = true, SameSite = SameSiteMode.Lax, Expires = DateTimeOffset.UtcNow.AddYears(1) });
		}
		catch { } // settings down = keep whatever language the client had
	}

	private const int MaxFails = 10; // per account per 15 minutes

	private static IActionResult Fail(int code, string message, int status = 403) => new ObjectResult(
		new { errors = new[] { new { code, message } } }) { StatusCode = status };

	/// <summary>
	/// Authenticates a user.
	/// </summary>
	/// <response code="200">
	/// Successfully logged in.
	/// </response>
	/// <response code="400">
	/// 3: Username and Password are required. Please try again.
	/// </response>
	/// <response code="403">
	/// 0: Token Validation Failed
	/// 1: Incorrect username or password. Please try again.
	/// </response>
	[HttpPost("login")]
	[HttpPost("/v2/login")] // 2021 studio and player
	public async Task<IActionResult> Login([FromBody] LoginRequest request)
	{
		if (string.IsNullOrWhiteSpace(request.cvalue) || string.IsNullOrWhiteSpace(request.password))
			return Fail(3, "Username and Password are required. Please try again.", 400);

		InternalUser? user;
		if (string.Equals(request.ctype, "AuthToken", StringComparison.OrdinalIgnoreCase))
		{
			// quick log in: cvalue is the code, password its private key, the code must be confirmed by a logged in device
			var t = await QuickLoginController.GetAsync(_cache, request.cvalue);
			if (t == null || t.PrivateKey != request.password || t.Status != "Validated" || t.UserId <= 0)
				return Fail(1, "Incorrect username or password. Please try again.");
			await QuickLoginController.RemoveAsync(_cache, t.Code); // one use
try
{
    user = await _users.GetByIdAsync(t.UserId);
}
catch (Exception e)
{
    _logger.LogError(e, "Failed to retrieve user {UserId}", t.UserId);
    return Fail(0, "An unexpected error occurred.", 400);
}
			if (user == null) return Fail(1, "Incorrect username or password. Please try again.");
		}
		else
		{
			if (!string.Equals(request.ctype, "Username", StringComparison.OrdinalIgnoreCase))
				return Fail(8, "Login with received credential type is not supported.");

			// per account brake on top of the gateway's per ip limit (spread out guessing)
			var lockKey = "loginfail:" + request.cvalue.Trim().ToLowerInvariant();
			var fails = int.TryParse(await _cache.GetStringAsync(lockKey), out var fc) ? fc : 0;
			if (fails >= MaxFails)
				return Fail(1, "Too many failed attempts. Please try again later.", 429);

try
{
    user = await _users.GetByUsernameAsync(request.cvalue);
}
catch (Exception e)
{
    _logger.LogError(e, "Failed to retrieve user by username {Username}", request.cvalue);
    return Fail(0, "An unexpected error occurred.", 400);
}

			var creds = user == null ? null : await _db.Credentials.FirstOrDefaultAsync(x => x.UserId == user.Id);
			if (creds == null) PasswordHasher.Waste(request.password); // unknown name costs the same as a wrong password
			if (user == null || creds == null || !PasswordHasher.Verify(request.password, creds.PasswordHash))
			{
				await _cache.SetStringAsync(lockKey, (fails + 1).ToString(), new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(15) });
				return Fail(1, "Incorrect username or password. Please try again.");
			}
			await _cache.RemoveAsync(lockKey);
			if (PasswordHasher.NeedsRehash(creds.PasswordHash))
			{
				creds.PasswordHash = PasswordHasher.Hash(request.password);
				await _db.SaveChangesAsync();
			}
		}

		var tokens = await _tokens.CreateSessionAsync(user.Id);
		Response.Cookies.Append(RobloSecurity.CookieName, tokens.CookieValue, AuthTokenService.SessionCookie(_cookieDomain));
		Response.Headers["X-CSRF-TOKEN"] = tokens.CsrfToken;
		await SyncLocaleAsync(HttpContext, _resolver, _http, _key, _cookieDomain, user.Id);

		// punished users still log in, the site sends them to not-approved
		var banned = await _cache.GetStringAsync("moderated:" + user.Id) != null;
		return Ok(new { user = new { id = user.Id, name = user.Name, displayName = user.DisplayName }, isBanned = banned });
	}

	/// <summary>
	/// Destroys the current authentication session.
	/// </summary>
	/// <response code="200">
	/// OK
	/// </response>
	/// <response code="401">
	/// 0: Authorization has been denied for this request.
	/// </response>
	[HttpPost("logout")]
	[HttpPost("/v2/logout")]
	public async Task<IActionResult> Logout()
	{
		var session = await _tokens.ValidateSessionAsync(Request.Cookies[RobloSecurity.CookieName]);
		if (session == null)
			return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } }); // spec 401

		await _tokens.RevokeSessionAsync(Request.Cookies[RobloSecurity.CookieName]);
		Response.Cookies.Append(RobloSecurity.CookieName, "", AuthTokenService.DeadCookie(_cookieDomain));
		return Ok(new { });
	}

	/// <summary>
	/// Logs out user from all other sessions.
	/// </summary>
	/// <response code="200">
	/// OK
	/// </response>
	/// <response code="401">
	/// 0: Authorization has been denied for this request.
	/// </response>
	[HttpPost("logoutfromallsessionsandreauthenticate")]
	public async Task<IActionResult> LogoutFromAllSessions()
	{
		var cookie = Request.Cookies[RobloSecurity.CookieName];
		var session = await _tokens.ValidateSessionAsync(cookie);
		if (session == null)
			return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

		await _tokens.RevokeAllExceptAsync(session.UserId, cookie); // keep current
		return Ok(new { });
	}

}
