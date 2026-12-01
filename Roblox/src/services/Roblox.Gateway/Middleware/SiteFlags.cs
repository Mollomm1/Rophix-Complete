using System.Text.Json;
using System.Text.RegularExpressions;
using Roblox.ServiceDiscovery;

namespace Roblox.Gateway.Middleware;

// site-wide switches from the admin panel (ClientSettings Data/flags/SiteFlags.json, /v2/settings/application/Site).
// Turned off features answer 403 with a plain message, maintenance closes everything but the panel, login and setup.
// Keys must match Roblox.Admin Services/SiteFlags.cs.
public class SiteFlags
{
	private record Rule(string Flag, string Host, string Method, Regex Path, string Message, string Page = "/login");

	private static Regex P(string rx) => new(rx, RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Rule[] Rules =
	{
		new("FFlagLoginEnabled", "auth", "POST", P(@"^/(v1|v2)/login|^/auth-token-service/v1/login"), "Logging in is disabled right now."),
		new("FFlagLoginEnabled", "auth", "GET", P(@"^/v1/login/discord$"), "Logging in is disabled right now."), // discord login finishes on a GET callback
		new("FFlagSignupEnabled", "auth", "POST", P(@"^/(v1|v2)/signup"), "Signing up is disabled right now."),
		// discord login on its own: starting it, the account picker and finishing it
		new("FFlagDiscordLoginEnabled", "auth", "GET", P(@"^/v1/login/discord(/accounts)?$"), "Logging in with Discord is disabled right now."),
		new("FFlagDiscordLoginEnabled", "auth", "POST", P(@"^/v1/login/discord/select$"), "Logging in with Discord is disabled right now."),
		// password reset with discord: a page navigation goes back to the forgot password page
		new("FFlagDiscordPasswordResetEnabled", "auth", "GET", P(@"^/v1/password-reset/discord(/accounts)?$"), "Resetting passwords with Discord is disabled right now.", "/login/forgot-password-or-username"),
		new("FFlagDiscordPasswordResetEnabled", "auth", "POST", P(@"^/v1/password-reset/discord/reset$"), "Resetting passwords with Discord is disabled right now."),
		new("FFlagCatalogPurchasesEnabled", "economy", "POST", P(@"^/v1/purchases/|^/v2/developer-products/\d+/purchase"), "Purchases are disabled right now."),
		new("FFlagCatalogPurchasesEnabled", "catalog", "POST", P(@"/purchase"), "Purchases are disabled right now."),
		new("FFlagTradingEnabled", "trades", "POST", P(@"^/v1/trades/(send|\d+/(accept|counter))"), "Trading is disabled right now."),
		new("FFlagGameJoinEnabled", "*", "*", P(@"^/game/placelauncher\.ashx|^/v1/join-game|^/game/jointeamtest"), "Joining games is disabled right now."),
		new("FFlagStudioPublishEnabled", "*", "POST", P(@"^/ide/publish/|^/data/upload\.ashx|^/universes/create$"), "Publishing is disabled right now."),
		new("FFlagAssetUploadsEnabled", "publish", "POST", P(@"/upload"), "Uploading is disabled right now."),
		new("FFlagAssetUploadsEnabled", "develop", "POST", P(@"^/v1/universes/create|/upload"), "Uploading is disabled right now."),
		new("FFlagUserAdsEnabled", "games", "POST", P(@"^/v1/user-ads"), "Advertising is disabled right now."),
		new("FFlagChatEnabled", "chat", "POST", P(@"^/v2/(send-message|start-|add-to-conversation)"), "Chat is disabled right now."),
		new("FFlagPrivateMessagesEnabled", "privatemessages", "POST", P(@"^/v1/messages/send"), "Messages are disabled right now."),
		new("FFlagFriendRequestsEnabled", "friends", "POST", P(@"^/v1/users/\d+/request-friendship"), "Friend requests are disabled right now."),
		new("FFlagGroupCreationEnabled", "groups", "POST", P(@"^/v1/groups/create"), "Creating groups is disabled right now."),
		new("FFlagGroupWallEnabled", "groups", "POST", P(@"^/v[12]/groups/\d+/wall/posts"), "Group walls are disabled right now."),
		// payments (billing.<domain>): all of it, or redeeming / buying robux on their own
		new("FFlagPaymentsEnabled", "billing", "POST", P(@"^/v1/(gamecard|checkout)/"), "Our payment system is currently under maintenance. Please check back shortly!"),
		// FFlagGiftCardRedeemEnabled, FFlagPromoCodesEnabled and FFlagToyCodesEnabled share /v1/gamecard/redeem: economy checks them
		new("FFlagRobuxPurchasesEnabled", "billing", "POST", P(@"^/v1/checkout/robux"), "Buying Rophux is disabled right now."),
		new("FFlagPremiumPurchasesEnabled", "billing", "POST", P(@"^/v1/checkout/premium"), "Buying Premium is disabled right now."),
		new("FFlagStarCodesEnabled", "billing", "GET", P(@"^/v1/star-codes/"), "Star codes are disabled right now."),
		new("FFlagResaleEnabled", "economy", "PATCH", P(@"^/v1/assets/\d+/resellable-copies/"), "Selling items is disabled right now."),
		new("FFlagGroupPayoutsEnabled", "groups", "POST", P(@"^/v1/groups/\d+/payouts"), "Group payouts are disabled right now."),
		new("FFlagGroupJoinsEnabled", "groups", "POST", P(@"^/v1/groups/\d+/users$"), "Joining groups is disabled right now."),
		new("FFlagUsernameChangesEnabled", "auth", "POST", P(@"^/v1/username$"), "Username changes are disabled right now."),
		new("FFlagProfileEditingEnabled", "accountinformation", "POST", P(@"^/v1/description$"), "Editing profiles is disabled right now."),
		new("FFlagAvatarEditingEnabled", "avatar", "POST", P(@"^/v1/(avatar/|outfits/\d+/wear)"), "Changing avatars is disabled right now."),
	};

	// still reachable during maintenance: the panel, signing in, flags and installers, game servers (rcc key) and internal calls
	private static readonly HashSet<string> MaintenanceOpen = new(StringComparer.OrdinalIgnoreCase) { "admin", "auth", "clientsettings", "setup", "thumbnails" };

	private static Dictionary<string, string> _flags = new();
	private static string? _page;
	private static string Page() => _page ??= File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Maintenance", "maintenance.html"));
	private static DateTime _at = DateTime.MinValue;
	private static int _loading;

	private readonly RequestDelegate _next;
	private readonly IServiceProvider _services;
	private readonly IHttpClientFactory _http;
	private readonly string _rccKey;

	public SiteFlags(RequestDelegate next, IServiceProvider services, IHttpClientFactory http, IConfiguration config)
	{
		_next = next;
		_services = services;
		_http = http;
		_rccKey = config["Rcc:AccessKey"] ?? "";
	}

	private static bool Off(string flag) => _flags.TryGetValue(flag, out var v) && string.Equals(v, "False", StringComparison.OrdinalIgnoreCase);
	private static bool On(string flag) => _flags.TryGetValue(flag, out var v) && string.Equals(v, "True", StringComparison.OrdinalIgnoreCase);

	public async Task InvokeAsync(HttpContext context)
	{
		if (DateTime.UtcNow - _at > TimeSpan.FromSeconds(5) && Interlocked.Exchange(ref _loading, 1) == 0)
			_ = RefreshAsync(); // a stale copy is fine for one more request

		var host = context.Request.Host.Host.ToLowerInvariant();
		var label = host.Contains('.') && host.Split('.').Length > 2 ? host.Split('.')[0] : "www";
		var path = context.Request.Path.Value ?? "/";
		var method = context.Request.Method;
		var trusted = InternalTrust.Same(context.Request.Headers["accesskey"].ToString(), _rccKey); // game servers keep running

		// the 2021 maintenance page and its art (Maintenance/), served by the gateway itself so it works while everything is closed
		if (HttpMethods.IsGet(method) && path.Equals("/maintenance/maintenance.jpg", StringComparison.OrdinalIgnoreCase))
		{
			context.Response.ContentType = "image/jpeg";
			context.Response.Headers.CacheControl = "public, max-age=86400";
			await context.Response.SendFileAsync(Path.Combine(AppContext.BaseDirectory, "Maintenance", "maintenance.jpg"));
			return;
		}

		if (!trusted && On("FFlagSiteMaintenance") && !MaintenanceOpen.Contains(label) && !path.StartsWith("/setup/", StringComparison.OrdinalIgnoreCase))
		{
			var custom = _flags.TryGetValue("FStringSiteMaintenanceMessage", out var m) && !string.IsNullOrWhiteSpace(m) ? m.Trim() : null;
			var end = _flags.TryGetValue("FStringSiteMaintenanceEnd", out var e) && DateTime.TryParse(e, System.Globalization.CultureInfo.InvariantCulture,
				System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var endAt) ? endAt.ToString("yyyy-MM-ddTHH:mm:ssZ") : "";
			context.Response.StatusCode = 503;
			context.Response.Headers["Retry-After"] = "300";
			context.Response.Headers.CacheControl = "no-store";
			if (context.Request.Headers.Accept.ToString().Contains("text/html") && HttpMethods.IsGet(method))
			{
				context.Response.ContentType = "text/html; charset=utf-8";
				await context.Response.WriteAsync(Page()
					.Replace("{{MESSAGE}}", custom == null ? "" : "<div class=\"notification\">" + System.Net.WebUtility.HtmlEncode(custom) + "</div>")
					.Replace("{{END}}", end));
			}
			else await context.Response.WriteAsJsonAsync(new { errors = new[] { new { code = 0, message = custom ?? "ROPHIX is down for maintenance. Please check back soon." } } });
			return;
		}

		if (!trusted)
		{
			foreach (var r in Rules)
			{
				if (r.Host != "*" && r.Host != label) continue;
				if (r.Method != "*" && !string.Equals(r.Method, method, StringComparison.OrdinalIgnoreCase)) continue;
				if (!r.Path.IsMatch(path) || !Off(r.Flag)) continue;
				// a page navigation (the "Continue with Discord" link) goes back to the site's page (login unless the rule says), not raw json
				if (HttpMethods.IsGet(method) && context.Request.Headers.Accept.ToString().Contains("text/html"))
				{
					var dot = host.IndexOf('.'); // host: the lowercased request host from above
					if (dot > 0)
					{
						context.Response.Redirect("https://www." + host[(dot + 1)..] + r.Page + "?discordError=disabled");
						return;
					}
				}
				context.Response.StatusCode = 403;
				await context.Response.WriteAsJsonAsync(new { errors = new[] { new { code = 0, message = r.Message, userFacingMessage = r.Message } } });
				return;
			}
		}
		await _next(context);
	}

	private async Task RefreshAsync()
	{
		try
		{
			using var scope = _services.CreateScope();
			var resolver = scope.ServiceProvider.GetRequiredService<IServiceResolver>();
			var svc = await resolver.GetServiceAsync("clientsettings");
			if (svc == null || !svc.Endpoints.Any()) return;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(3);
			using var doc = JsonDocument.Parse(await client.GetStringAsync("http://" + ep.Host + ":" + ep.Port + "/v2/settings/application/Site"));
			var map = new Dictionary<string, string>();
			if (doc.RootElement.TryGetProperty("applicationSettings", out var s) && s.ValueKind == JsonValueKind.Object)
				foreach (var p in s.EnumerateObject()) map[p.Name] = p.Value.ToString();
			_flags = map;
		}
		catch { } // keep the last good copy
		finally
		{
			_at = DateTime.UtcNow;
			Interlocked.Exchange(ref _loading, 0);
		}
	}
}
