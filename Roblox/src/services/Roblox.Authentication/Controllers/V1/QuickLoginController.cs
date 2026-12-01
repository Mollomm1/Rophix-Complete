using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Roblox.Authentication.Services;
using Roblox.Users.Client;

namespace Roblox.Authentication.Controllers;

/// <summary>
/// 2021 Quick Log In (apis auth-token-service): the logged out device makes a code, a logged in device
/// enters and confirms it, then the first device logs in with /v2/login ctype AuthToken.
/// </summary>
[ApiController]
[ApiExplorerSettings(GroupName = "v1")]
public class QuickLoginController : ControllerBase
{
	public class Token
	{
		public string Code { get; set; } = "";
		public string PrivateKey { get; set; } = "";
		public string Status { get; set; } = "Created"; // Created, UserLinked, Validated, Cancelled
		public long UserId { get; set; }
		public string DeviceInfo { get; set; } = "";
		public DateTime Expires { get; set; }
	}

	public class CodeBody { public string? code { get; set; } public string? privateKey { get; set; } }

	private static readonly TimeSpan Life = TimeSpan.FromMinutes(5);
	private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no 0/O/1/I to misread

	private readonly IDistributedCache _cache;
	private readonly AuthTokenService _tokens;
	private readonly UsersClient _users;

	public QuickLoginController(IDistributedCache cache, AuthTokenService tokens, UsersClient users)
	{
		_cache = cache;
		_tokens = tokens;
		_users = users;
	}

	private static IActionResult Fail(int code, string message, int status = 400) => new ObjectResult(
		new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private static string Key(string code) => "quicklogin:" + code.ToUpperInvariant();

	public static async Task<Token?> GetAsync(IDistributedCache cache, string? code)
	{
		if (string.IsNullOrWhiteSpace(code)) return null;
		var s = await cache.GetStringAsync(Key(code.Trim()));
		if (s == null) return null;
		var t = JsonSerializer.Deserialize<Token>(s);
		return t == null || t.Expires < DateTime.UtcNow ? null : t;
	}

	private Task SaveAsync(Token t) => _cache.SetStringAsync(Key(t.Code), JsonSerializer.Serialize(t),
		new DistributedCacheEntryOptions { AbsoluteExpiration = t.Expires });

	public static Task RemoveAsync(IDistributedCache cache, string code) => cache.RemoveAsync(Key(code));

	// "Windows / Firefox" from the user agent, shown on the confirm page
	private string Device()
	{
		var ua = Request.Headers.UserAgent.ToString();
		var os = ua.Contains("Windows") ? "Windows" : ua.Contains("Android") ? "Android" : ua.Contains("iPhone") || ua.Contains("iPad") ? "iOS"
			: ua.Contains("Mac OS") ? "Mac" : ua.Contains("Linux") ? "Linux" : "Unknown";
		var browser = ua.Contains("Edg/") ? "Edge" : ua.Contains("Firefox/") ? "Firefox" : ua.Contains("Chrome/") ? "Chrome" : ua.Contains("Safari/") ? "Safari" : "Browser";
		return os + " / " + browser;
	}

	private async Task<long?> MeAsync() => (await _tokens.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;

	/// <summary>
	/// Makes a quick login code for this (logged out) device.
	/// </summary>
	[HttpPost("/auth-token-service/v1/login/create")]
	public async Task<IActionResult> Create()
	{
		Token t;
		do
		{
			var code = new string(Enumerable.Range(0, 6).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]).ToArray());
			t = new Token { Code = code, PrivateKey = Guid.NewGuid().ToString(), DeviceInfo = Device(), Expires = DateTime.UtcNow + Life };
		} while (await GetAsync(_cache, t.Code) != null);
		await SaveAsync(t);
		return Ok(new { code = t.Code, status = t.Status, privateKey = t.PrivateKey, expirationTime = t.Expires, imagePath = (string?)null });
	}

	/// <summary>
	/// Polled by the device that made the code. Needs its private key.
	/// </summary>
	[HttpPost("/auth-token-service/v1/login/status")]
	public async Task<IActionResult> Status([FromBody] CodeBody b)
	{
		var t = await GetAsync(_cache, b.code);
		if (t == null || t.PrivateKey != b.privateKey) return Fail(1, "Code is invalid or expired.");
		string? name = null;
		if (t.UserId > 0) { try { name = (await _users.GetByIdAsync(t.UserId))?.Name; } catch { } }
		return Ok(new
		{
			status = t.Status,
			accountName = name,
			accountPictureUrl = t.UserId > 0 ? "https://thumbnails.rophix.lol/v1/image/AvatarHeadShot/" + t.UserId + "?size=150x150&format=Png" : null,
			expirationTime = t.Expires
		});
	}

	/// <summary>
	/// Logged in device enters the code, gets back what device is asking.
	/// </summary>
	[HttpPost("/auth-token-service/v1/login/enterCode")]
	public async Task<IActionResult> EnterCode([FromBody] CodeBody b)
	{
		var me = await MeAsync();
		if (me == null) return Fail(0, "Authorization has been denied for this request.", 401);
		var t = await GetAsync(_cache, b.code);
		if (t == null || t.Status is "Cancelled" or "Validated") return Fail(1, "Code is invalid or expired.");
		if (t.Status == "UserLinked" && t.UserId != me) return Fail(1, "Code is invalid or expired.");
		t.Status = "UserLinked";
		t.UserId = me.Value;
		await SaveAsync(t);
		return Ok(new { code = t.Code, deviceInfo = t.DeviceInfo, location = (string?)null, status = t.Status });
	}

	/// <summary>
	/// Logged in device confirms, the other device may now log in.
	/// </summary>
	[HttpPost("/auth-token-service/v1/login/validateCode")]
	public async Task<IActionResult> ValidateCode([FromBody] CodeBody b)
	{
		var me = await MeAsync();
		if (me == null) return Fail(0, "Authorization has been denied for this request.", 401);
		var t = await GetAsync(_cache, b.code);
		if (t != null && t.UserId == me && t.Status == "Validated") return Ok(new { }); // double click
		if (t == null || t.UserId != me || t.Status != "UserLinked") return Fail(1, "Code is invalid or expired.");
		t.Status = "Validated";
		await SaveAsync(t);
		return Ok(new { });
	}

	/// <summary>
	/// Either side backs out.
	/// </summary>
	[HttpPost("/auth-token-service/v1/login/cancel")]
	public async Task<IActionResult> Cancel([FromBody] CodeBody b)
	{
		var t = await GetAsync(_cache, b.code);
		if (t == null) return Ok(new { });
		var me = await MeAsync();
		if (t.PrivateKey != b.privateKey && (me == null || t.UserId != me)) return Fail(1, "Code is invalid or expired.");
		t.Status = "Cancelled";
		await SaveAsync(t);
		return Ok(new { });
	}
}
