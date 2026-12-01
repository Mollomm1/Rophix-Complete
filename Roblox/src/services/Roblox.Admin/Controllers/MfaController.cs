using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;
using System.Collections.Concurrent;

namespace Roblox.Admin.Controllers;

// panel 2FA: enroll an authenticator app, then trade a code for a panel session
[StepUpExempt]
public class MfaController : AdminBase
{
	private readonly AdminMfa _mfa;
	private readonly IConfiguration _config;

	public MfaController(AdminMfa mfa, IConfiguration config)
	{
		_mfa = mfa;
		_config = config;
	}

	// 5 wrong codes per admin in 10 minutes, then wait
	private static readonly ConcurrentDictionary<long, Queue<DateTime>> Fails = new();

	private static bool Locked(long id)
	{
		var q = Fails.GetOrAdd(id, _ => new Queue<DateTime>());
		lock (q)
		{
			while (q.Count > 0 && DateTime.UtcNow - q.Peek() > TimeSpan.FromMinutes(10)) q.Dequeue();
			return q.Count >= 5;
		}
	}

	private static void Fail(long id)
	{
		var q = Fails.GetOrAdd(id, _ => new Queue<DateTime>());
		lock (q) q.Enqueue(DateTime.UtcNow);
	}

	public class CodeBody { public string? code { get; set; } }

	[HttpGet("mfa")]
	public async Task<IActionResult> State()
	{
		var s = await _mfa.StateAsync(AdminId);
		return Ok(new { enrolled = s.Enrolled, required = _config.GetValue("Admin:RequireMfa", true) });
	}

	[HttpPost("mfa/enroll")]
	public async Task<IActionResult> Enroll()
	{
		var secret = await _mfa.StartAsync(AdminId);
		if (secret == null) return Bad("Two-step verification is already set up.");
		var issuer = Uri.EscapeDataString(_config["Site:Name"] ?? "ROPHIX");
		var label = Uri.EscapeDataString((_config["Site:Name"] ?? "ROPHIX") + " Admin:" + AdminName);
		Audit(new { started = true });
		return Ok(new { secret, uri = $"otpauth://totp/{label}?secret={secret}&issuer={issuer}&algorithm=SHA1&digits=6&period=30" });
	}

	[HttpPost("mfa/confirm")]
	public Task<IActionResult> Confirm([FromBody] CodeBody b) => Check(b, true);

	[HttpPost("mfa/verify")]
	public Task<IActionResult> Verify([FromBody] CodeBody b) => Check(b, false);

	private async Task<IActionResult> Check(CodeBody b, bool confirm)
	{
		if (Locked(AdminId)) return StatusCode(429, new { errors = new[] { new { code = 0, message = "Too many wrong codes, try again in a few minutes." } } });
		if (!await _mfa.CheckAsync(AdminId, b.code, confirm))
		{
			Fail(AdminId);
			return Bad("That code is not right.");
		}
		var token = await _mfa.CreateSessionAsync(AdminId, (string)HttpContext.Items["siteCookie"]!, AdminGate.ClientIp(HttpContext));
		Response.Cookies.Append(AdminMfa.Cookie, token, AdminMfa.CookieOptions());
		return Ok(new { });
	}

	[HttpPost("mfa/logout")]
	public async Task<IActionResult> Logout()
	{
		await _mfa.EndSessionAsync(Request.Cookies[AdminMfa.Cookie]);
		Response.Cookies.Delete(AdminMfa.Cookie, AdminMfa.CookieOptions());
		return Ok(new { });
	}
}
