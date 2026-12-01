using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Roblox.ServiceDiscovery;

namespace Roblox.Web;

/// <summary>
/// Link previews (discord, twitter, imessage...) don't run the app, they read the html head, so every link looked like
/// the home page. For detail pages this swaps in the name, a short stats line + description and an image before
/// index.html goes out. Unknown, missing or slow: the plain file.
/// </summary>
public sealed class Embeds
{
	/// <param name="Large">big image under the text (game shots) instead of the small one beside it</param>
	public sealed record Embed(string Title, string Description, string? Image, bool Large = false, string Type = "website");

	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly ConcurrentDictionary<string, (DateTime at, Embed? e)> _cache = new();
	private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(2);

	public Embeds(IServiceResolver resolver, IHttpClientFactory http)
	{
		_resolver = resolver;
		_http = http;
	}

	private static readonly Regex Route = new(@"^/(games|users|catalog|library|bundles|groups|badges|game-pass)/(\d+)(/|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	public static (string kind, long id)? Match(string path)
	{
		var m = Route.Match(path);
		return m.Success && long.TryParse(m.Groups[2].Value, out var id) && id > 0 ? (m.Groups[1].Value.ToLowerInvariant(), id) : null;
	}

	public async Task<Embed?> GetAsync(string kind, long id, TimeSpan budget)
	{
		var key = kind + ":" + id;
		if (_cache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.at < Ttl) return hit.e;
		using var cts = new CancellationTokenSource(budget);
		Embed? e;
		try { e = await BuildAsync(kind, id, cts.Token); }
		catch { return null; } // slow or down: don't cache, try again next time
		if (_cache.Count > 5000) _cache.Clear();
		_cache[key] = (DateTime.UtcNow, e);
		return e;
	}

	private async Task<Embed?> BuildAsync(string kind, long id, CancellationToken ct)
	{
		switch (kind)
		{
			case "games":
			{
				var p = await FetchAsync("games", "/v1/games/multiget-place-details?placeIds=" + id, ct);
				if (p is not { ValueKind: JsonValueKind.Array } arr || arr.GetArrayLength() == 0) return null;
				var place = arr[0];
				var universeId = Long(place, "universeId");
				var gameTask = Optional(FetchAsync("games", "/v1/games?universeIds=" + universeId, ct));
				var shotTask = ThumbAsync("/v1/games/multiget/thumbnails?universeIds=" + universeId + "&size=768x432&format=Png&countPerUniverse=1", ct);
				var iconTask = ThumbAsync("/v1/places/gameicons?placeIds=" + id + "&size=512x512&format=Png", ct);
				var stats = new List<string?> { By(Str(place, "builder")) };
				if (await gameTask is { } g && g.TryGetProperty("data", out var data) && data.GetArrayLength() > 0)
				{
					var game = data[0];
					stats.Add(Count(Long(game, "visits"), "visit"));
					stats.Add(Count(Long(game, "playing"), "playing", plural: false));
					if (Long(game, "favoritedCount") > 0) stats.Add(Count(Long(game, "favoritedCount"), "favorite"));
				}
				var shot = await shotTask;
				return Make(Str(place, "name"), stats, Str(place, "description"), "Play it on ROPHIX.", shot ?? await iconTask, large: shot != null);
			}
			case "users":
			{
				var headTask = ThumbAsync("/v1/users/avatar-headshot?userIds=" + id + "&size=420x420&format=Png", ct);
				var friendsTask = Optional(FetchAsync("friends", "/v1/users/" + id + "/friends/count", ct));
				var followersTask = Optional(FetchAsync("friends", "/v1/users/" + id + "/followers/count", ct));
				if (await FetchAsync("users", "/v1/users/" + id, ct) is not { } u || Bool(u, "isBanned")) return null;
				var name = Str(u, "name") ?? "";
				var display = Str(u, "displayName") is { Length: > 0 } d ? d : name;
				var stats = new List<string?>
				{
					await friendsTask is { } f ? Count(Long(f, "count"), "friend") : null,
					await followersTask is { } fo ? Count(Long(fo, "count"), "follower") : null,
					DateTime.TryParse(Str(u, "created"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var joined) ? "Joined " + joined.ToString("MMM yyyy", CultureInfo.InvariantCulture) : null
				};
				return Make(display == name ? name : display + " (@" + name + ")", stats, Str(u, "description"), "A player on ROPHIX.", await headTask, type: "profile");
			}
			case "catalog":
			case "library":
			{
				var imgTask = ThumbAsync("/v1/assets?assetIds=" + id + "&size=420x420&format=Png", ct);
				if (await FetchAsync("catalog", "/v1/catalog/items/" + id + "/details?itemType=Asset", ct) is not { } r || !r.TryGetProperty("item", out var item)) return null;
				var price = Long(item, "lowestPrice") > 0 ? "From " + Robux(Long(item, "lowestPrice"))
					: item.TryGetProperty("price", out var pr) && pr.ValueKind == JsonValueKind.Number ? Robux(pr.GetInt64()) : "Off sale";
				var limited = Bool(r, "isLimitedUnique") ? "Limited U" : Bool(r, "isLimited") ? "Limited" : null;
				var stats = new List<string?> { By(Str(item, "creatorName")), price, limited };
				return Make(Str(item, "name"), stats, Str(item, "description"), "On the ROPHIX catalog.", await imgTask);
			}
			case "bundles":
			{
				var imgTask = ThumbAsync("/v1/bundles/thumbnails?bundleIds=" + id + "&size=150x150&format=Png", ct);
				if (await FetchAsync("catalog", "/v1/bundles/" + id + "/details", ct) is not { } b) return null;
				var stats = new List<string?>
				{
					b.TryGetProperty("creator", out var cr) ? By(Str(cr, "name")) : null,
					b.TryGetProperty("product", out var pr) ? (Bool(pr, "isForSale") ? Robux(Long(pr, "priceInRobux")) : "Off sale") : null
				};
				return Make(Str(b, "name"), stats, Str(b, "description"), "On the ROPHIX catalog.", await imgTask);
			}
			case "groups":
			{
				var imgTask = ThumbAsync("/v1/groups/icons?groupIds=" + id + "&size=420x420&format=Png", ct);
				if (await FetchAsync("groups", "/v1/groups/" + id, ct) is not { } g || Bool(g, "isLocked")) return null;
				var stats = new List<string?>
				{
					g.TryGetProperty("owner", out var ow) && Str(ow, "username") is { Length: > 0 } o ? "Owned by " + o : null,
					Count(Long(g, "memberCount"), "member")
				};
				return Make(Str(g, "name"), stats, Str(g, "description"), "A group on ROPHIX.", await imgTask);
			}
			case "badges":
			{
				var imgTask = ThumbAsync("/v1/badges/icons?badgeIds=" + id + "&size=150x150&format=Png", ct);
				if (await FetchAsync("badges", "/v1/badges/" + id, ct) is not { } b) return null;
				var stats = new List<string?>
				{
					b.TryGetProperty("awardingUniverse", out var au) && Str(au, "name") is { Length: > 0 } gn ? "Badge from " + gn : null,
					b.TryGetProperty("statistics", out var st) ? "Won " + Count(Long(st, "awardedCount"), "time") : null
				};
				return Make(Str(b, "name"), stats, Str(b, "description"), "A badge on ROPHIX.", await imgTask);
			}
			case "game-pass":
			{
				var imgTask = ThumbAsync("/v1/game-passes?gamePassIds=" + id + "&size=150x150&format=Png", ct);
				if (await FetchAsync("games", "/v1/game-passes/" + id + "/product-info", ct) is not { } p) return null;
				var stats = new List<string?>
				{
					Str(p, "GameName") is { Length: > 0 } gn ? "Game pass for " + gn : null,
					Bool(p, "IsForSale") ? Robux(Long(p, "PriceInRobux")) : "Off sale"
				};
				return Make(Str(p, "Name"), stats, Str(p, "Description"), "A game pass on ROPHIX.", await imgTask);
			}
		}
		return null;
	}

	// "By x · 12 visits · 3 playing" then the description on its own line (discord keeps the newline)
	private static Embed? Make(string? title, List<string?> stats, string? about, string fallback, string? image, bool large = false, string type = "website")
	{
		if (string.IsNullOrWhiteSpace(title)) return null;
		var head = string.Join(" · ", stats.Where(s => !string.IsNullOrEmpty(s)));
		about = Ws.Replace(about ?? "", " ").Trim();
		if (about.Length == 0) about = fallback;
		return new Embed(title, head.Length > 0 ? head + "\n" + about : about, image, large, type);
	}

	private static string? By(string? name) => string.IsNullOrEmpty(name) ? null : "By " + name;
	private static string Robux(long n) => n <= 0 ? "Free" : "R$ " + n.ToString("N0", CultureInfo.InvariantCulture);
	private static string Count(long n, string word, bool plural = true) =>
		n.ToString("N0", CultureInfo.InvariantCulture) + " " + word + (plural && n != 1 ? "s" : "");

	// extra bits that shouldn't sink the whole embed when their service is down
	private static async Task<JsonElement?> Optional(Task<JsonElement?> t)
	{
		try { return await t; }
		catch (OperationCanceledException) { throw; }
		catch { return null; }
	}

	private async Task<JsonElement?> FetchAsync(string service, string pathAndQuery, CancellationToken ct)
	{
		var svc = await _resolver.GetServiceAsync(service);
		if (svc == null || !svc.Endpoints.Any()) throw new HttpRequestException(service + " is down");
		var ep = svc.PickEndpoint();
		using var client = _http.CreateClient();
		using var res = await client.GetAsync("http://" + ep.Host + ":" + ep.Port + pathAndQuery, ct);
		if (res.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest) return null;
		res.EnsureSuccessStatusCode();
		using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
		return doc.RootElement.Clone();
	}

	// only a finished render; no image is still a fine embed
	private async Task<string?> ThumbAsync(string pathAndQuery, CancellationToken ct)
	{
		try
		{
			if (await FetchAsync("thumbnails", pathAndQuery, ct) is not { } r || !r.TryGetProperty("data", out var data) || data.GetArrayLength() == 0) return null;
			var row = data[0];
			if (row.TryGetProperty("thumbnails", out var inner)) // game shots nest per universe
			{
				if (inner.GetArrayLength() == 0) return null;
				row = inner[0];
			}
			return Str(row, "state") == "Completed" && Str(row, "imageUrl") is { Length: > 0 } u ? u : null;
		}
		catch (OperationCanceledException) { throw; }
		catch { return null; }
	}

	// built index is minified (unquoted attributes), dev one isn't: match both
	private static readonly Regex Replaced = new(
		@"<title>[^<]*</title>|<meta\s+(?:property|name)=[""']?(?:og:(?:type|url|title|description|image[\w:]*)|twitter:[\w:]+|description)[""']?\s[^>]*>",
		RegexOptions.IgnoreCase | RegexOptions.Compiled);

	public static string Inject(string html, Embed e, string url)
	{
		var title = Clip(e.Title, 100);
		var desc = Clip(e.Description, 300);
		var sb = new StringBuilder("<title>" + Enc(title) + " - ROPHIX</title>");
		Meta(sb, "name", "description", desc);
		Meta(sb, "property", "og:type", e.Type);
		Meta(sb, "property", "og:url", url);
		Meta(sb, "property", "og:title", title);
		Meta(sb, "property", "og:description", desc);
		Meta(sb, "name", "twitter:card", e.Image != null && e.Large ? "summary_large_image" : "summary");
		Meta(sb, "name", "twitter:title", title);
		Meta(sb, "name", "twitter:description", desc);
		if (e.Image != null)
		{
			Meta(sb, "property", "og:image", e.Image);
			Meta(sb, "property", "og:image:alt", title);
			Meta(sb, "name", "twitter:image", e.Image);
		}

		var first = true;
		var html2 = Replaced.Replace(html, _ =>
		{
			if (!first) return "";
			first = false;
			return sb.ToString(); // goes where the old <title> was
		});
		if (first)
		{
			var at = html2.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
			if (at >= 0) html2 = html2.Insert(at, sb.ToString());
		}
		return html2;
	}

	private static void Meta(StringBuilder sb, string attr, string name, string content) =>
		sb.Append("<meta ").Append(attr).Append("=\"").Append(name).Append("\" content=\"").Append(Enc(content)).Append("\">");

	private static string Enc(string s) => WebUtility.HtmlEncode(s);

	private static readonly Regex Ws = new(@"\s+", RegexOptions.Compiled);

	// keeps the one newline between the stats line and the description
	private static string Clip(string s, int max)
	{
		s = string.Join("\n", (s ?? "").Split('\n').Select(l => Ws.Replace(l, " ").Trim()).Where(l => l.Length > 0));
		return s.Length <= max ? s : s[..(max - 1)].TrimEnd() + "…";
	}

	private static string? Str(JsonElement e, string prop) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

	private static long Long(JsonElement e, string prop) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

	private static bool Bool(JsonElement e, string prop) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.True;
}
