using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Api.Security;
using Roblox.Authentication.Database;
using Roblox.Authentication.Services;
using Roblox.Authentication.Validators;
using Roblox.ServiceDiscovery;
using Roblox.Users.Client;

namespace Roblox.Authentication.Controllers;

// password + username changes from the settings page (auth v1 spec)
[ApiController]
[Route("/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class AccountController : ControllerBase
{

	private const long UsernameChangeCost = 1000; // 2021 price

	private readonly AppDbContext _db;
	private readonly AuthTokenService _tokens;
	private readonly UsersClient _users;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public AccountController(AppDbContext db, AuthTokenService tokens, UsersClient users, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config,
		Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_filter = filter;
		_db = db;
		_tokens = tokens;
		_users = users;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static IActionResult Fail(int status, int code, string message) =>
		new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private async Task<(SessionInfo? s, IActionResult? fail)> WriterAsync()
	{
		var s = await _tokens.ValidateSessionAsync(Request.Cookies[RobloSecurity.CookieName]);
		if (s == null) return (null, Fail(401, 0, "Authorization has been denied for this request."));
		if (!string.IsNullOrEmpty(s.CsrfToken) && Request.Headers["X-CSRF-TOKEN"].ToString() != s.CsrfToken)
		{
			Response.Headers["x-csrf-token"] = s.CsrfToken;
			return (null, Fail(403, 0, "Token Validation Failed"));
		}
		return (s, null);
	}

	private async Task<HttpResponseMessage?> InternalPostAsync(string service, string path, object body)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(15);
			client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
			return await client.PostAsync("http://" + ep.Host + ":" + ep.Port + path, new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));
		}
		catch { return null; }
	}

	public class ChangePasswordRequest { public string? currentPassword { get; set; } public string? newPassword { get; set; } }

	/// <summary>
	/// Changes the password for the authenticated user. Other sessions are signed out.
	/// </summary>
	/// <response code="403">0: Token Validation Failed<br />8: Your password is incorrect.</response>
	/// <response code="400">7: The password does not meet the requirements.</response>
	[HttpPost("user/passwords/change")]
	public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest r)
	{
		var (s, fail) = await WriterAsync();
		if (fail != null) return fail;
		var creds = await _db.Credentials.FirstOrDefaultAsync(x => x.UserId == s!.UserId);
		if (creds == null || !PasswordHasher.Verify(r.currentPassword ?? "", creds.PasswordHash)) return Fail(403, 8, "Your password is incorrect.");
		InternalUser? me = null;
		try { me = await _users.GetByIdAsync(s!.UserId); } catch { }
		PasswordValidator.PasswordValidationResult check;
		try { check = PasswordValidator.Validate(me?.Name, r.newPassword); }
		catch (ArgumentException) { return Fail(400, 7, "Password must be between 8 and 200 characters long"); }
		if (!check.Valid) return Fail(400, 7, check.Status switch
		{
			Api.Models.PasswordValidationStatus.ShortPasswordError => "Password must be between 8 and 200 characters long",
			Api.Models.PasswordValidationStatus.WeakPasswordError => "Password is too weak",
			Api.Models.PasswordValidationStatus.PasswordSameAsUsernameError => "Password must not be your username",
			Api.Models.PasswordValidationStatus.ForbiddenPasswordError => "Password is not allowed",
			_ => "Please create a more complex password"
		});
		if (PasswordHasher.Verify(r.newPassword!, creds.PasswordHash)) return Fail(400, 7, "Your new password must be different from your current password.");
		creds.PasswordHash = PasswordHasher.Hash(r.newPassword!);
		await _db.SaveChangesAsync();
		await _tokens.RevokeAllExceptAsync(s!.UserId, Request.Cookies[RobloSecurity.CookieName]); // anyone else holding the account is out
		return Ok(new { });
	}

	public class ChangeUsernameRequest { public string? username { get; set; } public string? password { get; set; } }

	/// <summary>
	/// Change the user's username. Costs 1000 Robux.
	/// </summary>
	/// <response code="400">10: This username is already in use.<br />12: Invalid username.</response>
	/// <response code="403">0: Token Validation Failed<br />2: You don't have enough Robux to change your username.<br />8: Your password is incorrect.</response>
	[HttpPost("username")]
	public async Task<IActionResult> ChangeUsername([FromBody] ChangeUsernameRequest r)
	{
		var (s, fail) = await WriterAsync();
		if (fail != null) return fail;
		var creds = await _db.Credentials.FirstOrDefaultAsync(x => x.UserId == s!.UserId);
		if (creds == null || !PasswordHasher.Verify(r.password ?? "", creds.PasswordHash)) return Fail(403, 8, "Your password is incorrect.");
		var name = (r.username ?? "").Trim();
		var problem = UsernameProblem(name);
		if (problem != null) return Fail(400, 12, problem);
		var nameOk = await _filter.NameOkAsync(name, s!.UserId);
		if (nameOk == null) return Fail(503, 0, Roblox.TextFilter.Client.TextFilterClient.Unavailable);
		if (nameOk == false) return Fail(400, 12, Roblox.TextFilter.Client.TextFilterClient.NotAppropriate);
		try
		{
			var taken = await _users.GetByUsernameAsync(name);
			if (taken != null) return Fail(400, 10, "This username is already in use.");
		}
		catch { return Fail(500, 0, "An unexpected error occurred."); }

		// take the robux first, give it back if the rename falls over
		using var paid = await InternalPostAsync("economy", "/i1/balances/" + s!.UserId + "/deduct", new { amount = UsernameChangeCost });
		if (paid == null || (int)paid.StatusCode >= 500) return Fail(500, 0, "An unexpected error occurred.");
		if (!paid.IsSuccessStatusCode) return Fail(403, 2, "You don't have enough Rophux to change your username.");
		using var renamed = await InternalPostAsync("users", "/i1/users/" + s.UserId + "/rename", new { username = name });
		if (renamed == null || !renamed.IsSuccessStatusCode)
		{
			using var refund = await InternalPostAsync("economy", "/i1/balances/" + s.UserId + "/credit", new { amount = UsernameChangeCost, reason = "Username change refund" });
			return renamed != null && (int)renamed.StatusCode == 400 ? Fail(400, 10, "This username is already in use.") : Fail(500, 0, "An unexpected error occurred.");
		}
		return Ok(new { });
	}

	// same rules as usernames/validate
	private static string? UsernameProblem(string v)
	{
		if (v.Length < 3 || v.Length > 20) return "Usernames can be 3 to 20 characters long.";
		if (v[0] == '_' || v[^1] == '_') return "Usernames cannot start or end with _.";
		if (v.Split('_').Length > 2) return "Usernames can have at most one _.";
		if (!System.Text.RegularExpressions.Regex.IsMatch(v, "^[a-zA-Z0-9_]*$")) return "Usernames may only contain letters, numbers, and _.";
		return null;
	}


	/// <summary>
	/// Lua app asks whether the password is still ok after login. Logged in means it is, there are no forced resets here.
	/// </summary>
	[HttpGet("/v2/passwords/current-status")]
	public async Task<IActionResult> PasswordStatus()
	{
		var s = await _tokens.ValidateSessionAsync(Request.Cookies[RobloSecurity.CookieName]);
		if (s == null) return Fail(401, 0, "Authorization has been denied for this request.");
		return Ok(new { valid = true });
	}

	/// <summary>
	/// Two step verification. Nobody has it turned on here, so there is never a challenge to answer.
	/// </summary>
	[HttpPost("/v1/twostepverification/verify")]
	[HttpPost("/v1/twostepverification/resend")]
	public IActionResult TwoStep() => Fail(400, 5, "Two step verification is not enabled for this account.");

	/// <summary>
	/// Email / phone verification send. No mail here, the app treats this as not available.
	/// </summary>
	[HttpPost("/v2/credentials/verification/send")]
	[HttpPost("/v1/credentials/verification/send")]
	public IActionResult VerificationSend() => Fail(503, 0, "Verification messages are not available.");

}
