using Microsoft.AspNetCore.Mvc;
using Roblox.ServiceDiscovery;

namespace Roblox.Discord.Controllers;

/// <summary>
/// Internal only (/i1 never goes through the gateway). Callers: auth (internal-acl.json).
/// Errors: code 1 = the Discord side refused, code 2 = not configured / bot offline (503).
/// </summary>
[ApiController]
[Route("/i1")]
public class InternalController : ControllerBase
{
	private readonly DiscordOAuthApi _oauth;
	private readonly DiscordBot _bot;
	private readonly string _key;

	public InternalController(DiscordOAuthApi oauth, DiscordBot bot, IConfiguration config)
	{
		_oauth = oauth;
		_bot = bot;
		_key = config["Internal:AccessKey"] ?? "";
	}

	// InternalTrust swaps an allowed caller's key for ours, so "header == my key" means an allowed caller
	private bool KeyOk() => InternalTrust.Same(Request.Headers[InternalTrust.Header].ToString(), _key);

	private static IActionResult Denied() =>
		new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

	private static IActionResult Error(int status, int code, string message) =>
		new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };

	/// <summary>What's set up: the OAuth app and the bot.</summary>
	[HttpGet("status")]
	public IActionResult Status()
	{
		if (!KeyOk()) return Denied();
		return Ok(new { oauth = _oauth.Configured, bot = _bot.Configured, botReady = _bot.Ready });
	}

	/// <summary>The Discord authorize URL for a one-use state token (made and checked by auth).</summary>
	[HttpGet("oauth/authorize-url")]
	public IActionResult AuthorizeUrl([FromQuery] string? state, [FromQuery] bool join = false)
	{
		if (!KeyOk()) return Denied();
		if (!_oauth.Configured) return Error(503, 2, "Discord OAuth is not configured.");
		if (string.IsNullOrEmpty(state) || state.Length > 128) return Error(400, 1, "Invalid state.");
		return Ok(new { url = _oauth.AuthorizeUrl(state, join) });
	}

	public class ExchangeRequest { public string? code { get; set; } }

	/// <summary>Exchanges an OAuth code for the Discord account that approved it.</summary>
	[HttpPost("oauth/exchange")]
	public async Task<IActionResult> Exchange([FromBody] ExchangeRequest request)
	{
		if (!KeyOk()) return Denied();
		if (!_oauth.Configured) return Error(503, 2, "Discord OAuth is not configured.");
		if (string.IsNullOrEmpty(request.code) || request.code.Length > 256) return Error(400, 1, "Invalid code.");

		var user = await _oauth.ExchangeAsync(request.code);
		if (user == null) return Error(400, 1, "Discord authorization failed.");
		return Ok(new { id = user.Id, username = user.Username });
	}

	public class DmRequest { public string? userId { get; set; } public string? content { get; set; } }

	/// <summary>DMs a Discord user from the bot.</summary>
	[HttpPost("dm")]
	public async Task<IActionResult> Dm([FromBody] DmRequest request)
	{
		if (!KeyOk()) return Denied();
		if (!ulong.TryParse(request.userId, out var userId) || userId == 0) return Error(400, 1, "Invalid Discord user id.");
		if (string.IsNullOrWhiteSpace(request.content) || request.content.Length > 2000) return Error(400, 1, "Invalid message.");

		return await _bot.SendDmAsync(userId, request.content) switch
		{
			DiscordBot.DmResult.Sent => Ok(new { }),
			DiscordBot.DmResult.CannotDm => Error(400, 1, "Can't send a DM to this Discord user."),
			_ => Error(503, 2, "The Discord bot is offline.")
		};
	}
}
