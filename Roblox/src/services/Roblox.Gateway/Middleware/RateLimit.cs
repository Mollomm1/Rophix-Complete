using Roblox.ServiceDiscovery;
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Roblox.Gateway.Middleware;

// cheap in-memory rate limits for the expensive / spammable writes (uploads, publishes, renders, signups...).
// Rules with the same Bucket share one counter. Counted per signed in user (cookie hash), else per client ip.
// ByIp rules (login/signup) always count per ip. Internal + rcc keyed calls skip all of this.
public class RateLimit
{
	private record Rule(string Bucket, string Method, Regex Path, int Max, TimeSpan Window, bool ByIp = false);

	private static Regex P(string rx) => new(rx, RegexOptions.IgnoreCase | RegexOptions.Compiled);
	private static TimeSpan S(int s) => TimeSpan.FromSeconds(s);

	private static readonly Rule[] Rules =
	{
		// uploads + publishing
		new("upload", "POST", P(@"^/v1/(develop|assets)/upload|^/v1/places/\d+/upload"), 5, S(120)),
		new("publish", "POST", P(@"^/ide/publish/upload(existingasset|newasset)|^/data/upload\.ashx"), 5, S(120)),
		new("create-game", "POST", P(@"^/(v1/)?universes/create$"), 5, S(120)),
		new("media", "POST", P(@"^/v1/(games|universes)/\d+/(thumbnails?/(image|video)|icon)$|^/v1/game-passes/\d+/icon|/developerproducts/\d+/icon|^/v1/groups/icon"), 5, S(120)),
		new("media", "PATCH", P(@"^/v1/groups/icon"), 5, S(120)),
		new("create-item", "POST", P(@"^/v1/universes/\d+/(badges|game-passes|developerproducts)$|^/v1/user-ads$|^/v1/sponsored-games$"), 5, S(120)),
		new("create-group", "POST", P(@"^/v1/groups/create"), 3, S(600)),

		// auth
		new("login", "POST", P(@"^/(v1|v2)/login|^/auth-token-service/v1/login/(create|entercode|validatecode)"), 10, S(60), ByIp: true),
		new("login", "GET", P(@"^/v1/login/discord$|^/v1/signup/discord/callback|^/v1/password-reset/discord$"), 10, S(60), ByIp: true), // discord login/reset start + oauth callback
		new("username-dm", "GET", P(@"^/v1/username-recovery/discord$"), 3, S(600), ByIp: true), // each one ends in a bot DM
		new("password", "POST", P(@"^/v1/password-reset/discord/reset$"), 5, S(600), ByIp: true),
		new("signup", "POST", P(@"^/(v1|v2|v3)/signup"), 5, S(600), ByIp: true),
		new("2sv", "POST", P(@"^/v1/twostepverification/|^/v[12]/credentials/verification/send"), 10, S(300), ByIp: true),
		new("password", "POST", P(@"^/v[12]/user/passwords/change|^/v[12]/username$"), 5, S(600)),
		new("redeem", "POST", P(@"^/v1/gamecard/redeem$"), 5, S(300)), // guessing card codes
		new("checkout", "POST", P(@"^/v1/checkout/"), 10, S(60)),
		new("starcode", "GET", P(@"^/v1/star-codes/"), 20, S(60)), // guessing star codes
		new("starcode", "POST", P(@"^/v1/star-code-affiliates$"), 20, S(60)),

		// renders + game servers
		new("redraw", "POST", P(@"^/v1/avatar/redraw-thumbnail"), 5, S(60)),
		// look-only changes each force a fresh avatar render; the editor sends one per slider release / colour pick
		new("avatar-look", "POST", P(@"^/v1/avatar/(set-scales|set-body-colors|set-player-avatar-type)$"), 20, S(60)),
		new("avatar", "POST", P(@"^/v[13]/(avatar/|outfits/|emotes/)"), 120, S(60)),
		new("outfit-create", "POST", P(@"^/v[13]/outfits/create"), 10, S(60)),
		new("join", "*", P(@"^/game/placelauncher\.ashx|^/v1/join-(game|game-instance|private-game)$|^/game/jointeamtest"), 60, S(60)), // client polls placelauncher while a server boots
		new("thumbs", "POST", P(@"^/v1/batch$"), 600, S(60)),

		// catalog reads that snipe / offsale-watch scripts poll every few ms. A person paging the shop stays far under these.
		new("catalog-search", "GET", P(@"^/v1/search/items$"), 120, S(60)),
		new("item-poll", "POST", P(@"^/v1/catalog/items/details$"), 240, S(60)),
		new("item-poll", "GET", P(@"^/v1/catalog/items/\d+/details$"), 240, S(60)),

		// social spam
		new("chat", "POST", P(@"^/v2/(send-message|send-game-link-message)"), 30, S(60)),
		new("chat-start", "POST", P(@"^/v2/(start-one-to-one-conversation|start-group-conversation|add-to-conversation|rename-group-conversation)"), 10, S(60)),
		new("pm", "POST", P(@"^/v1/messages/send"), 5, S(60)),
		new("friend", "POST", P(@"^/v1/users/\d+/(request-friendship|follow)|^/user/(request-friendship|follow)"), 60, S(60)), // client polls placelauncher while a server boots
		new("wall", "POST", P(@"^/v[12]/groups/\d+/wall/posts"), 5, S(60)),
		new("group-join", "POST", P(@"^/v1/groups/\d+/(users|join-requests)$"), 10, S(60)),
		new("trade", "POST", P(@"^/v1/trades/(send|\d+/counter)"), 10, S(60)),
		new("purchase", "POST", P(@"^/v1/purchases/|^/v2/developer-products/\d+/purchase|^/marketplace/(purchase|submitpurchase)"), 30, S(60)),
		new("profile", "PATCH", P(@"^/v1/users/\d+/(display-names|status)|^/v1/groups/\d+/(name|description|status)"), 10, S(60)),
		new("profile", "POST", P(@"^/v1/description$"), 10, S(60)),
	};

	private static readonly ConcurrentDictionary<string, Hits> Counters = new();
	private static DateTime _swept = DateTime.UtcNow;

	private sealed class Hits
	{
		public readonly Queue<DateTime> At = new();
		public DateTime Last;
	}

	private readonly RequestDelegate _next;
	private readonly string _rccKey;

	public RateLimit(RequestDelegate next, IConfiguration config)
	{
		_next = next;
		_rccKey = config["Rcc:AccessKey"] ?? "";
	}

	// apache on this box proxies to 127.0.0.1 and appends the real client as the LAST X-Forwarded-For entry
	public static string ClientIp(HttpContext context)
	{
		var remote = context.Connection.RemoteIpAddress;
		if (remote != null && IPAddress.IsLoopback(remote))
		{
			var xff = context.Request.Headers["X-Forwarded-For"].ToString();
			if (!string.IsNullOrWhiteSpace(xff)) return xff.Split(',')[^1].Trim();
		}
		return remote?.ToString() ?? "?";
	}

	public async Task InvokeAsync(HttpContext context)
	{
		var path = context.Request.Path.Value ?? "/";
		var method = context.Request.Method;
		Rule? hit = null;
		foreach (var r in Rules)
		{
			if (r.Method != "*" && !string.Equals(r.Method, method, StringComparison.OrdinalIgnoreCase)) continue;
			if (!r.Path.IsMatch(path)) continue;
			hit = r;
			break;
		}
		if (hit == null) { await _next(context); return; }

		var h = context.Request.Headers;
		if (InternalTrust.Same(h["accesskey"].ToString(), _rccKey))
		{
			await _next(context);
			return;
		}

		var cookie = context.Request.Cookies[".ROBLOSECURITY"];
		var who = hit.ByIp || string.IsNullOrEmpty(cookie)
			? "ip:" + ClientIp(context)
			: "u:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cookie))).Substring(0, 24); // never keep the cookie

		var wait = Take(hit.Bucket + "|" + who, hit.Max, hit.Window);
		if (wait > TimeSpan.Zero)
		{
			var secs = (int)Math.Ceiling(wait.TotalSeconds);
			var msg = "Too many requests, try again in " + secs + " seconds."; // Localization/26-rate-limit*.json
			context.Response.StatusCode = 429;
			context.Response.Headers["Retry-After"] = secs.ToString();
			context.Response.Headers.CacheControl = "no-store";
			await context.Response.WriteAsJsonAsync(new { errors = new[] { new { code = 0, message = msg, userFacingMessage = msg } } });
			return;
		}
		await _next(context);
	}

	// sliding window, answers how long until a slot frees (zero = allowed and counted)
	private static TimeSpan Take(string key, int max, TimeSpan window)
	{
		var now = DateTime.UtcNow;
		Sweep(now);
		var c = Counters.GetOrAdd(key, _ => new Hits());
		lock (c)
		{
			while (c.At.Count > 0 && now - c.At.Peek() >= window) c.At.Dequeue();
			c.Last = now;
			if (c.At.Count >= max) return window - (now - c.At.Peek());
			c.At.Enqueue(now);
			return TimeSpan.Zero;
		}
	}

	// drop idle counters every few minutes (longest window is 10 min)
	private static void Sweep(DateTime now)
	{
		if (now - _swept < TimeSpan.FromMinutes(5)) return;
		_swept = now;
		foreach (var kv in Counters)
			if (now - kv.Value.Last > TimeSpan.FromMinutes(15)) Counters.TryRemove(kv.Key, out _);
	}
}
