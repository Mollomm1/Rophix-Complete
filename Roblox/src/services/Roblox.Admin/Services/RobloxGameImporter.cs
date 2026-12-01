using System.Net;
using System.Text.Json;

namespace Roblox.Admin.Services;

/// <summary>
/// Copies a public roblox game: game page, places, game passes, developer products, icon and thumbnails, all under their
/// roblox ids so the game's scripts keep working. Place files aren't public, the owner uploads them on the configure page.
/// </summary>
public class RobloxGameImporter
{
	private readonly IHttpClientFactory _http;
	private readonly Internal _internal;

	public RobloxGameImporter(IHttpClientFactory http, Internal @internal)
	{
		_http = http;
		_internal = @internal;
	}

	private async Task<(int status, byte[]? body)> GetAsync(string url, CancellationToken ct)
	{
		using var client = _http.CreateClient("roblox");
		for (var attempt = 0; attempt < 4; attempt++)
		{
			ct.ThrowIfCancellationRequested();
			try
			{
				using var req = new HttpRequestMessage(HttpMethod.Get, url);
				req.Headers.UserAgent.ParseAdd("Mozilla/5.0");
				using var res = await client.SendAsync(req, ct);
				if (res.StatusCode == HttpStatusCode.TooManyRequests || (int)res.StatusCode >= 500)
				{
					await Task.Delay(TimeSpan.FromSeconds(3 * (attempt + 1)), ct);
					continue;
				}
				return ((int)res.StatusCode, await res.Content.ReadAsByteArrayAsync(ct));
			}
			catch (Exception e) when (e is not OperationCanceledException && attempt < 3)
			{
				await Task.Delay(2000, ct);
			}
		}
		return (429, null);
	}

	private async Task<JsonElement?> JsonAsync(string url, CancellationToken ct)
	{
		var (status, body) = await GetAsync(url, ct);
		if (status != 200 || body == null) return null;
		try { using var doc = JsonDocument.Parse(body); return doc.RootElement.Clone(); }
		catch (JsonException) { return null; }
	}

	private static string Str(JsonElement e, params string[] names)
	{
		foreach (var n in names)
			if (e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s) return s;
		return "";
	}

	private static long Num(JsonElement e, params string[] names)
	{
		foreach (var n in names)
			if (e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var l)) return l;
		return 0;
	}

	// place link or id first (what people paste), "u123" / "universe 123" for a universe id
	private async Task<long> UniverseOfAsync(string query, CancellationToken ct)
	{
		var u = System.Text.RegularExpressions.Regex.Match(query, @"^\s*u(?:niverse)?[\s:#]*(\d+)\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
		if (u.Success) return long.Parse(u.Groups[1].Value);
		var m = System.Text.RegularExpressions.Regex.Match(query, @"games/(\d+)|^\s*(\d+)\s*$");
		if (!m.Success) return 0;
		var id = long.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
		var r = await JsonAsync("https://apis.roblox.com/universes/v1/places/" + id + "/universe", ct);
		var fromPlace = r is { } j ? Num(j, "universeId") : 0;
		return fromPlace > 0 ? fromPlace : m.Groups[2].Success ? id : 0; // a bare number that isn't a place may be a universe id
	}

	// rendered pngs from roblox's thumbnail cdn, by asset id
	private async Task<Dictionary<long, string>> RenderedAsync(IEnumerable<long> assetIds, string size, CancellationToken ct)
	{
		var urls = new Dictionary<long, string>();
		foreach (var chunk in assetIds.Where(i => i > 0).Distinct().Chunk(50))
		{
			var r = await JsonAsync("https://thumbnails.roblox.com/v1/assets?assetIds=" + string.Join(",", chunk) + "&size=" + size + "&format=Png&isCircular=false", ct);
			if (r is not { } j || !j.TryGetProperty("data", out var data)) continue;
			foreach (var t in data.EnumerateArray())
				if (Str(t, "state") == "Completed" && Str(t, "imageUrl") is { Length: > 0 } url) urls[Num(t, "targetId")] = url;
		}
		return urls;
	}

	// stores a png as a local image asset owned by the game's owner, answers its id (0 when it failed)
	private async Task<long> StoreImageAsync(string url, string name, long ownerId, string ownerType, CancellationToken ct)
	{
		var (status, body) = await GetAsync(url, ct);
		if (status != 200 || body == null || body.Length < 8) return 0;
		var r = await _internal.PostAsync("assetdelivery", "/i1/assets", new
		{
			name = name.Length > 50 ? name[..50] : name, assetTypeId = 1, creatorId = ownerId, creatorType = ownerType == "Group" ? 2 : 1,
			contentBase64 = Convert.ToBase64String(body), isUnlisted = true, local = true, approved = true
		});
		return r.Ok && r.Body is { } b && b.TryGetProperty("assetId", out var id) ? id.GetInt64() : 0;
	}

	public async Task<bool> ImportAsync(string query, long ownerId, string ownerType, Action<string> log, CancellationToken ct)
	{
		var universeId = await UniverseOfAsync(query, ct);
		if (universeId <= 0) { log("FAILED, no roblox game found for " + query); return false; }
		var info = await JsonAsync("https://games.roblox.com/v1/games?universeIds=" + universeId, ct);
		var game = info is { } gi && gi.TryGetProperty("data", out var gd) ? gd.EnumerateArray().FirstOrDefault() : default;
		if (game.ValueKind != JsonValueKind.Object) { log("FAILED, roblox has no public game " + universeId); return false; }
		var name = Str(game, "name");
		var rootPlaceId = Num(game, "rootPlaceId");
		log("game " + name + " (universe " + universeId + ", root place " + rootPlaceId + ")");

		// places
		var places = new List<object>();
		var placeNames = new List<string>();
		string? cursor = null;
		do
		{
			var r = await JsonAsync("https://develop.roblox.com/v1/universes/" + universeId + "/places?limit=100&sortOrder=Asc" + (cursor == null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)), ct);
			if (r is not { } j) break;
			foreach (var p in j.GetProperty("data").EnumerateArray())
			{
				places.Add(new { id = Num(p, "id"), name = Str(p, "name"), description = Str(p, "description") });
				placeNames.Add(Num(p, "id") + " " + Str(p, "name"));
			}
			cursor = Str(j, "nextPageCursor");
		} while (!string.IsNullOrEmpty(cursor) && places.Count < 1000);
		if (places.Count == 0)
		{
			places.Add(new { id = rootPlaceId, name, description = Str(game, "description") });
			placeNames.Add(rootPlaceId + " " + name);
		}
		log(places.Count + " place(s)");

		// game passes
		var passRows = new List<(long id, long productId, string name, string description, long icon, long price, bool forSale)>();
		string? token = null;
		do
		{
			var r = await JsonAsync("https://apis.roblox.com/game-passes/v1/universes/" + universeId + "/game-passes?passView=Full&pageSize=100" + (token == null ? "" : "&pageToken=" + Uri.EscapeDataString(token)), ct);
			if (r is not { } j || !j.TryGetProperty("gamePasses", out var list)) break;
			foreach (var p in list.EnumerateArray())
				passRows.Add((Num(p, "id"), Num(p, "productId"), Str(p, "displayName", "name"), Str(p, "displayDescription", "description"),
					Num(p, "displayIconImageAssetId", "iconImageAssetId"), Num(p, "price"), p.TryGetProperty("isForSale", out var fs) && fs.ValueKind == JsonValueKind.True));
			token = Str(j, "nextPageToken");
		} while (!string.IsNullOrEmpty(token) && passRows.Count < 2000);
		log(passRows.Count + " game pass(es)");

		// developer products
		var productRows = new List<(long id, long productId, string name, string description, long icon, long price)>();
		cursor = null;
		do
		{
			var r = await JsonAsync("https://apis.roblox.com/developer-products/v2/universes/" + universeId + "/developerproducts?limit=50" + (cursor == null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)), ct);
			if (r is not { } j || !j.TryGetProperty("developerProducts", out var list)) break;
			foreach (var p in list.EnumerateArray())
				productRows.Add((Num(p, "DeveloperProductId", "TargetId"), Num(p, "ProductId"), Str(p, "Name", "displayName"), Str(p, "Description", "displayDescription"),
					Num(p, "IconImageAssetId", "DisplayIconImageAssetId", "displayIcon"), Num(p, "PriceInRobux")));
			cursor = Str(j, "nextPageCursor");
		} while (!string.IsNullOrEmpty(cursor) && productRows.Count < 5000);
		log(productRows.Count + " developer product(s)");

		// images: icon, thumbnails, pass and product icons, stored here as images owned by the game's owner
		long iconId = 0;
		var icon = await JsonAsync("https://thumbnails.roblox.com/v1/games/icons?universeIds=" + universeId + "&size=512x512&format=Png&isCircular=false", ct);
		if (icon is { } ic && ic.TryGetProperty("data", out var icd) && icd.EnumerateArray().FirstOrDefault() is { ValueKind: JsonValueKind.Object } i0 && Str(i0, "imageUrl") is { Length: > 0 } iconUrl)
			iconId = await StoreImageAsync(iconUrl, name + " icon", ownerId, ownerType, ct);
		log(iconId > 0 ? "stored icon as image " + iconId : "no icon");

		var mediaIds = new List<long>();
		var media = await JsonAsync("https://games.roblox.com/v2/games/" + universeId + "/media", ct);
		if (media is { } md && md.TryGetProperty("data", out var mdd))
			mediaIds = mdd.EnumerateArray().Where(x => Num(x, "assetTypeId") == 1).Select(x => Num(x, "imageId")).Where(x => x > 0).Distinct().Take(10).ToList();
		var mediaUrls = await RenderedAsync(mediaIds, "768x432", ct);
		var media2 = new List<long>();
		foreach (var id in mediaIds)
			if (mediaUrls.TryGetValue(id, out var u) && await StoreImageAsync(u, name + " thumbnail", ownerId, ownerType, ct) is > 0 and var stored) media2.Add(stored);
		log("stored " + media2.Count + " of " + mediaIds.Count + " thumbnail(s)");

		var iconUrls = await RenderedAsync(passRows.Select(p => p.icon).Concat(productRows.Select(p => p.icon)), "420x420", ct);
		var iconMap = new Dictionary<long, long>(); // roblox icon asset id -> image here
		foreach (var (rid, url) in iconUrls)
		{
			ct.ThrowIfCancellationRequested();
			var stored = await StoreImageAsync(url, name + " item icon", ownerId, ownerType, ct);
			if (stored > 0) iconMap[rid] = stored;
		}
		log("stored " + iconMap.Count + " pass/product icon(s)");

		var res = await _internal.PostAsync("games", "/i1/import/universe", new
		{
			universeId, rootPlaceId, name, description = Str(game, "description"), creatorType = ownerType, creatorId = ownerId,
			maxPlayers = (int)Num(game, "maxPlayers"), genre = Str(game, "genre"), avatarType = Str(game, "universeAvatarType"),
			copyingAllowed = game.TryGetProperty("copyingAllowed", out var ca) && ca.ValueKind == JsonValueKind.True,
			iconImageId = iconId, places,
			gamePasses = passRows.Select(p => new { p.id, p.productId, p.name, p.description, iconImageAssetId = iconMap.GetValueOrDefault(p.icon), p.price, isForSale = p.forSale }),
			developerProducts = productRows.Select(p => new { p.id, p.productId, p.name, p.description, iconImageAssetId = iconMap.GetValueOrDefault(p.icon), p.price }),
			media = media2
		});
		if (!res.Ok || res.Body is not { } body)
		{
			var msg = res.Body is { } eb && eb.TryGetProperty("errors", out var errs) ? errs[0].GetProperty("message").GetString() : "status " + res.Status;
			log("FAILED, " + msg);
			return false;
		}
		foreach (var s in body.GetProperty("skipped").EnumerateArray()) log("skipped " + s.GetString());
		log("stored " + name + ": universe " + universeId + ", " + body.GetProperty("places").GetInt32() + " place(s), "
			+ body.GetProperty("gamePasses").GetInt32() + " pass(es), " + body.GetProperty("developerProducts").GetInt32() + " product(s)");
		log("private until the owner uploads the place file(s) on the game's configure page: " + string.Join(", ", placeNames));
		return true;
	}
}
