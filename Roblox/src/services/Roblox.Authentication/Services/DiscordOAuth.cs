using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using Roblox.Discord.Client;

namespace Roblox.Authentication.Services;

/// <summary>
/// Discord OAuth flows (signup, login, linking, password reset, username recovery). The OAuth "state" is a
/// random one-use token kept in redis and bound to the browser that started the flow (HttpOnly nonce cookie
/// on the auth host), so a leaked state or callback link can't be finished from another browser.
/// The Discord app secret isn't here: the discord service builds the authorize URL and exchanges codes.
/// </summary>
public class DiscordOAuth
{
	public const string FlowCookie = "RBXDiscordFlow";
	public const string PickCookie = "RBXDiscordPick";
	public const string ResetCookie = "RBXDiscordReset";
	public const string LoginPickPath = "/v1/login/discord";
	public const string ResetPickPath = "/v1/password-reset/discord";
	public const string KindSignup = "signup";
	public const string KindLogin = "login";
	public const string KindLink = "link";
	public const string KindReset = "reset";
	public const string KindUsernames = "usernames";

	private static readonly TimeSpan FlowLifetime = TimeSpan.FromMinutes(15); // same as a SavedState
	private static readonly TimeSpan PickLifetime = TimeSpan.FromMinutes(5);
	private static readonly TimeSpan ResetLifetime = TimeSpan.FromMinutes(10); // choosing + typing a new password

	public class Flow
	{
		public string Kind { get; set; } = "";
		public Guid? SignupId { get; set; }
		/// <summary>Link flows: the signed-in user the Discord account gets linked to.</summary>
		public long? UserId { get; set; }
		public string NonceHash { get; set; } = "";
		public string? ReturnUrl { get; set; }
	}

	/// <summary>A verified Discord login waiting for the user to choose one of several accounts.</summary>
	public class Pick
	{
		public long DiscordId { get; set; }
		public string? ReturnUrl { get; set; }
	}

	/// <summary>The Discord account that authorized: its id and username (the handle, not the display name).</summary>
	public record Identity(long Id, string? Username);

	private readonly IConfiguration _config;
	private readonly IDistributedCache _cache;
	private readonly DiscordClient _discord;

	public DiscordOAuth(IConfiguration config, IDistributedCache cache, DiscordClient discord)
	{
		_config = config;
		_cache = cache;
		_discord = discord;
	}

	/// <summary>Where the callback sends the browser back to (the main site, not the auth host).</summary>
	public string SiteUrl =>
		(_config["Discord:SiteUrl"] ?? "https://www." + (_config["Site:Domain"] ?? "rophix.lol")).TrimEnd('/');

	public int MaxAccountsPerDiscord => Math.Max(1, _config.GetValue("Discord:MaxAccountsPerUser", 1));

	public string SiteRedirect(string path, string? error = null) =>
		SiteUrl + path + (error == null ? "" : (path.Contains('?') ? "&" : "?") + "discordError=" + Uri.EscapeDataString(error));

	/// <summary>Only same-site relative paths ("/games", not "//evil.com" or "/\evil.com").</summary>
	public static string? SafeReturnUrl(string? url)
	{
		if (string.IsNullOrEmpty(url) || url.Length > 512) return null;
		if (url[0] != '/' || url.StartsWith("//") || url.StartsWith("/\\")) return null;
		if (url.Any(char.IsControl)) return null;
		return url;
	}

	private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

	private static string Hash(string value) =>
		Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

	private static CookieOptions Cookie(string path, TimeSpan lifetime) => new()
	{
		HttpOnly = true,
		Secure = true,
		SameSite = SameSiteMode.Lax, // sent on the top-level redirect back from discord.com
		Path = path,
		Expires = DateTimeOffset.UtcNow.Add(lifetime),
		IsEssential = true
	};

	private static string FlowKey(string state) => "discordflow:" + Hash(state);
	private static string PickKey(string token, bool reset) => (reset ? "discordreset:" : "discordpick:") + Hash(token);

	/// <summary>Starts a flow and returns the Discord authorize URL. Throws DiscordUnavailableException when Discord isn't set up.</summary>
	public async Task<string> BeginAsync(HttpRequest req, HttpResponse res, string kind, Guid? signupId, string? returnUrl, long? userId = null)
	{
		// one nonce per browser, reused, so two tabs signing in at once don't knock each other out
		var nonce = req.Cookies[FlowCookie];
		if (string.IsNullOrEmpty(nonce) || nonce.Length != 64) nonce = NewToken();
		res.Cookies.Append(FlowCookie, nonce, Cookie("/v1/", FlowLifetime));

		var state = NewToken();
		var flow = new Flow { Kind = kind, SignupId = signupId, UserId = userId, NonceHash = Hash(nonce), ReturnUrl = returnUrl };
		await _cache.SetStringAsync(FlowKey(state), JsonSerializer.Serialize(flow),
			new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = FlowLifetime });

		// signups also grant guilds.join so the discord service can drop them into the Rophix server
		return await _discord.AuthorizeUrlAsync(state, joinServer: kind == KindSignup);
	}

	/// <summary>Takes (one use) the flow for a callback, only if this browser started it.</summary>
	public async Task<Flow?> TakeFlowAsync(HttpRequest req, string? state)
	{
		if (string.IsNullOrEmpty(state) || state.Length != 64) return null;

		var key = FlowKey(state);
		var json = await _cache.GetStringAsync(key);
		if (json == null) return null;

		Flow? flow;
		try { flow = JsonSerializer.Deserialize<Flow>(json); }
		catch { return null; }
		if (flow == null) return null;

		var nonce = req.Cookies[FlowCookie];
		if (string.IsNullOrEmpty(nonce) ||
			!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(nonce)), Encoding.ASCII.GetBytes(flow.NonceHash)))
			return null; // another browser: leave the flow for its owner

		await _cache.RemoveAsync(key);
		return flow;
	}

	/// <summary>Exchanges the code (in the discord service) for the Discord account, or null when Discord refused it.</summary>
	public async Task<Identity?> ExchangeAsync(string code)
	{
		var user = await _discord.ExchangeAsync(code);
		return user == null ? null : new Identity(user.Id, user.Username);
	}

	/// <summary>
	/// Remembers a verified Discord account for this browser while the user picks one of its accounts:
	/// to log in to (reset false) or to set a new password for (reset true). Separate cookies and paths.
	/// </summary>
	public async Task SavePickAsync(HttpResponse res, Pick pick, bool reset = false)
	{
		var token = NewToken();
		await _cache.SetStringAsync(PickKey(token, reset), JsonSerializer.Serialize(pick),
			new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = reset ? ResetLifetime : PickLifetime });
		res.Cookies.Append(reset ? ResetCookie : PickCookie, token,
			Cookie(reset ? ResetPickPath : LoginPickPath, reset ? ResetLifetime : PickLifetime));
	}

	public async Task<Pick?> GetPickAsync(HttpRequest req, bool reset = false)
	{
		var token = req.Cookies[reset ? ResetCookie : PickCookie];
		if (string.IsNullOrEmpty(token) || token.Length != 64) return null;

		var json = await _cache.GetStringAsync(PickKey(token, reset));
		if (json == null) return null;

		try { return JsonSerializer.Deserialize<Pick>(json); }
		catch { return null; }
	}

	public async Task ClearPickAsync(HttpRequest req, HttpResponse res, bool reset = false)
	{
		var name = reset ? ResetCookie : PickCookie;
		var token = req.Cookies[name];
		if (!string.IsNullOrEmpty(token)) await _cache.RemoveAsync(PickKey(token, reset));
		res.Cookies.Delete(name, new CookieOptions { Path = reset ? ResetPickPath : LoginPickPath, Secure = true, SameSite = SameSiteMode.Lax });
	}
}
