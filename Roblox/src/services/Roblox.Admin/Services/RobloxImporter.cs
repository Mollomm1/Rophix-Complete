using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Roblox.Admin.Services;

/// <summary>
/// Imports roblox assets by id. Tries the wayback machine first, then live roblox.
/// Keeps the original asset ids so references between assets keep working.
/// </summary>
public class RobloxImporter
{

	private readonly IHttpClientFactory _http;
	private readonly Internal _internal;
	private readonly string _stamp;
	private readonly string _cookie;
	private readonly long _creatorId;
	private readonly int _maxDepth;
	private readonly string _bundleStamp;

	private readonly Wayback _wb;

	public RobloxImporter(IHttpClientFactory http, Internal @internal, Wayback wb, IConfiguration config)
	{
		_http = http;
		_internal = @internal;
		_wb = wb;
		_stamp = config["Importer:WaybackTimestamp"] ?? "2021";
		_cookie = config["Importer:RobloSecurity"] ?? "";
		_creatorId = config.GetValue("Importer:CreatorId", 1L);
		_maxDepth = config.GetValue("Importer:MaxDepth", 3);
		_bundleStamp = config["Importer:BundlePageTimestamp"] ?? "20210108"; // pre dynamic heads
		_cut = new DateTimeOffset(int.TryParse(_stamp.PadRight(4, '0')[..4], out var y) ? y : 2021, 12, 31, 23, 59, 59, TimeSpan.Zero);
	}

	// end of the wayback year: the newest roblox version uploaded by then is what a 2021 client loaded
	private readonly DateTimeOffset _cut;

	private bool UseWayback(bool liveOnly) => !liveOnly && _wb.Usable;

	public bool HasLiveCookie => !string.IsNullOrEmpty(_cookie);

	public class Options
	{
		public bool List { get; set; } = true;
		public bool ForSale { get; set; } = true;
		public int? Price { get; set; }          // null = keep roblox price
		public bool Featured { get; set; }
		public bool Overwrite { get; set; }
		public bool Recursive { get; set; } = true;
		public bool LiveOnly { get; set; }
		public int RootTypeHint { get; set; } // known type for the root when roblox has no metadata (user importer)
		public bool RootUnlisted { get; set; } // assetdelivery misses stay out of the library like the refs do
		public Action<IReadOnlyCollection<long>>? OnRootRefs { get; set; }
		public bool Prerender { get; set; } // queue the item's thumbnails (2d, 3d) once it and its pieces are in; off for assetdelivery misses
		public bool OverwriteRefs { get; set; } = true;
		public DateTimeOffset? Cutoff { get; set; } // root only: roblox's newest version by this date instead of end of 2021, live only (template places: what studio 0.461 shipped) // false: Overwrite refetches only the root, stored pieces stay (re-date pass walks every asset itself)
	}

	public class Meta
	{
		public string Name { get; set; } = "";
		public string Description { get; set; } = "";
		public int AssetTypeId { get; set; }
		public int? Price { get; set; }
		public bool IsForSale { get; set; }
		public bool IsLimited { get; set; }
		public bool IsLimitedUnique { get; set; }
		public int? Remaining { get; set; }
		public string Source { get; set; } = "";
	}

	// types the avatar shop can list
	/// <summary>Asset types roblox never versions (image, audio, mesh, video).</summary>
	public static readonly HashSet<int> Unversioned = new() { 1, 3, 4, 62 };

	private static readonly HashSet<int> Listable = new() { 2, 8, 11, 12, 17, 18, 19, 27, 28, 29, 30, 31, 32, 41, 42, 43, 44, 45, 46, 47, 48, 50, 51, 52, 53, 54, 55, 61 };

	private string Wb(string url) => "https://web.archive.org/web/" + _stamp + "id_/" + url;

	// "2021" means closest to 2021, which can be a 2024 copy with new meshes.
	// cdx lists the real captures: the newest on or before the end of the cutoff year, else the first one after it.
	// ok=false when cdx itself didn't answer, then the caller falls back to plain closest-capture urls.
	// late=true for a capture from after the cutoff, which ranks below roblox's own dated versions
	private async Task<(string? url, bool ok, bool late)> WbCaptureAsync(string url, CancellationToken ct)
	{
		var cut = _stamp.PadRight(4, '0')[..4] + "1231";
		var q = "https://web.archive.org/cdx/search/cdx?url=" + Uri.EscapeDataString(url) + "&filter=statuscode:(200|301|302)&output=json";
		foreach (var (range, late) in new[] { ("&to=" + cut + "&limit=-1", false), ("&from=" + cut + "&limit=1", true) })
		{
			var (st, body, _) = await GetAsync(q + range, false, ct);
			if (st != 200 || body == null) return (null, false, false);
			try
			{
				using var doc = JsonDocument.Parse(body);
				var rows = doc.RootElement.EnumerateArray().Skip(1).ToList(); // first row is the header
				if (rows.Count > 0) return ("https://web.archive.org/web/" + rows[^1][1].GetString() + "id_/" + url, true, late);
			}
			catch { if (body.Length > 0) return (null, false, false); } // empty body is just no captures
		}
		return (null, true, false);
	}

	// one roblox version: its status (200 there, 404 no such version) and when it was uploaded.
	// assetdelivery redirects to the cdn, which stamps every version with Last-Modified = upload time
	private async Task<(int status, DateTimeOffset? date)> LiveVersionDateAsync(long id, int version, CancellationToken ct)
	{
		using var client = _http.CreateClient("roblox");
		for (var attempt = 0; attempt < 3; attempt++)
		{
			using var req = new HttpRequestMessage(HttpMethod.Get, "https://assetdelivery.roblox.com/v1/asset/?id=" + id + "&version=" + version);
			if (!string.IsNullOrEmpty(_cookie)) req.Headers.Add("Cookie", ".ROBLOSECURITY=" + _cookie);
			using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
			cts.CancelAfter(TimeSpan.FromSeconds(30));
			try
			{
				// headers only, the body is fetched once the version is picked
				using var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
				if (res.StatusCode == HttpStatusCode.TooManyRequests || (int)res.StatusCode == 503)
				{
					var wait = res.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(10 * (attempt + 1));
					await Task.Delay(wait > TimeSpan.FromSeconds(60) ? TimeSpan.FromSeconds(60) : wait, ct);
					continue;
				}
				return ((int)res.StatusCode, res.Content.Headers.LastModified);
			}
			catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
			catch { if (attempt < 2) await Task.Delay(2000, ct); }
		}
		return (0, null);
	}

	/// <summary>
	/// The roblox version a 2021 client got: the newest one uploaded on or before the cutoff, numbered like roblox.
	/// An asset whose version 1 is already newer (made after 2021) gets its latest version, newer=true.
	/// Null when roblox wouldn't answer (deleted, private, rate limited out). Gallops then bisects,
	/// ~2 log2(versions) header requests. A late version that reverted to 2021 bytes keeps its old cdn date,
	/// so the search can land on it, which still serves 2021 content.
	/// Roblox's numbering has holes (a deleted version 404s with later ones still there, 913402848 has no v4), so a
	/// missing number looks a few versions further before it counts as the end.
	/// A version roblox refuses (403) once version 1 answered counts as missing too.
	/// </summary>
	public async Task<(int version, DateTimeOffset date, bool newer)?> LiveVersionAsync(long id, CancellationToken ct, DateTimeOffset? cutoff = null)
	{
		var cut = cutoff ?? _cut;
		const int Gap = 8; // deleted versions in a row that still count as a hole, not the end
		var (st1, d1) = await LiveVersionDateAsync(id, 1, ct);
		if (st1 != 200 || d1 == null) return null;
		var newer = d1.Value > cut;
		// the first version that exists at or after v (below limit): ok true = from by the cutoff (or the whole asset is
		// newer, then any version counts), false = newer than the cutoff or none in reach (v = -1), null = roblox failed
		async Task<(bool? ok, int v, DateTimeOffset date)> At(int v, int limit)
		{
			for (var k = v; k < v + Gap && k < limit; k++)
			{
				var (st, date) = await LiveVersionDateAsync(id, k, ct);
				// 403: roblox keeps the number but won't hand that version out (95206881 v4, 366120910): a hole like a deleted one.
				// version 1 answered, so it isn't the whole asset being off limits
				if (st == 404 || st == 400 || st == 403) continue;
				if (st != 200 || date == null) return (null, k, default);
				return (newer || date.Value <= cut, k, date.Value);
			}
			return (false, -1, default);
		}
		int lo = 1, hi = 0;
		var loDate = d1.Value;
		for (var n = 2; n <= 1 << 14; n *= 2)
		{
			var (ok, k, d) = await At(n, int.MaxValue);
			if (ok == null) return null;
			if (ok == true) { lo = k; loDate = d; n = Math.Max(n, k); continue; }
			hi = n; // newer from n on, or nothing left
			break;
		}
		if (hi == 0) return (lo, loDate, newer); // 16k versions, take the last probed
		while (hi - lo > 1)
		{
			var mid = lo + (hi - lo) / 2;
			var (ok, k, d) = await At(mid, hi);
			if (ok == null) return null;
			if (ok == true) { lo = k; loDate = d; } // k is in [mid, hi), so the range still shrinks
			else hi = mid;
		}
		return (lo, loDate, newer);
	}

	private async Task<(int status, byte[]? body, string? type)> GetAsync(string url, bool live, CancellationToken ct)
	{
		var wayback = url.StartsWith("https://web.archive.org/", StringComparison.Ordinal);
		using var client = _http.CreateClient("roblox");
		for (var attempt = 0; attempt < 3; attempt++)
		{
			if (wayback)
			{
				if (!_wb.Usable) return (0, null, null);
				await _wb.WaitTurnAsync(ct);
			}
			using var req = new HttpRequestMessage(HttpMethod.Get, url);
			if (live && !string.IsNullOrEmpty(_cookie)) req.Headers.Add("Cookie", ".ROBLOSECURITY=" + _cookie);
			using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
			cts.CancelAfter(TimeSpan.FromSeconds(45));
			try
			{
				using var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
				if (res.StatusCode == HttpStatusCode.TooManyRequests || (int)res.StatusCode == 503)
				{
					var wait = res.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(10 * (attempt + 1));
					if (wait > TimeSpan.FromSeconds(60)) wait = TimeSpan.FromSeconds(60);
					if (wayback)
					{
						if ((int)res.StatusCode == 503) _wb.Failed("answered 503"); // outage page, a 429 still means it's up
						_wb.Backoff(wait);
					}
					else await Task.Delay(wait, ct);
					continue;
				}
				var bytes = await res.Content.ReadAsByteArrayAsync(cts.Token);
				if (wayback && (int)res.StatusCode >= 500) { _wb.Failed("answered " + (int)res.StatusCode); continue; }
				if (wayback) _wb.Answered();
				return ((int)res.StatusCode, bytes, res.Content.Headers.ContentType?.MediaType);
			}
			catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
			catch (Exception e)
			{
				// timeout or no connection
				if (wayback) _wb.Failed(e is OperationCanceledException ? "timed out" : e.InnerException?.Message ?? e.Message);
				if (attempt < 2) await Task.Delay(2000, ct);
			}
		}
		return (0, null, null);
	}

	private static bool LooksLikeHtml(byte[] b)
	{
		var head = Encoding.ASCII.GetString(b, 0, Math.Min(b.Length, 200)).TrimStart().ToLowerInvariant();
		return head.StartsWith("<!doctype html") || head.StartsWith("<html") || head.Contains("<head>");
	}

	// some old cdn copies are gzip without the header saying so
	private static byte[] Gunzip(byte[] b)
	{
		if (b.Length < 2 || b[0] != 0x1F || b[1] != 0x8B) return b;
		using var gz = new GZipStream(new MemoryStream(b), CompressionMode.Decompress);
		using var ms = new MemoryStream();
		gz.CopyTo(ms);
		return ms.ToArray();
	}

	public async Task<Meta?> FetchMetaAsync(long id, bool liveOnly, Action<string> log, CancellationToken ct)
	{
		var sources = new List<(string url, bool live, string label)>();
		if (UseWayback(liveOnly))
		{
			sources.Add((Wb("https://economy.roblox.com/v2/assets/" + id + "/details"), false, "wayback economy"));
			sources.Add((Wb("https://api.roblox.com/marketplace/productinfo?assetId=" + id), false, "wayback productinfo"));
		}
		sources.Add(("https://economy.roblox.com/v2/assets/" + id + "/details", true, "live economy"));
		foreach (var (url, live, label) in sources)
		{
			var (st, body, _) = await GetAsync(url, live, ct);
			if (st != 200 || body == null || body.Length == 0 || LooksLikeHtml(body)) continue;
			try
			{
				using var doc = JsonDocument.Parse(body);
				var r = doc.RootElement;
				string S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
				int? I(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
				bool B(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
				var m = new Meta
				{
					Name = S("Name"), Description = S("Description"), AssetTypeId = I("AssetTypeId") ?? 0,
					Price = I("PriceInRobux"), IsForSale = B("IsForSale"), IsLimited = B("IsLimited"),
					IsLimitedUnique = B("IsLimitedUnique"), Remaining = I("Remaining"), Source = label
				};
				if (m.AssetTypeId == 0 && string.IsNullOrEmpty(m.Name)) continue;
				return m;
			}
			catch { }
		}
		log("  no metadata for " + id);
		return null;
	}

	/// <summary>
	/// Content as a 2021 client saw it, and roblox's number for that version (null when only wayback had it).
	/// Order: roblox's own newest version by the cutoff (exact bytes and number), wayback captures by the cutoff
	/// (deleted or private on roblox now), later wayback captures, roblox's latest.
	/// </summary>
	public async Task<(byte[]? data, string source, int? version)> FetchContentAsync(long id, bool liveOnly, CancellationToken ct, int typeId = 0, DateTimeOffset? cutoff = null)
	{
		var sources = new List<(string url, bool live, string label, int? version)>();
		// images, sounds, meshes and videos never get a second version on roblox: no date search, version 1 it is
		var dated = Unversioned.Contains(typeId) ? (1, default(DateTimeOffset), false) : await LiveVersionAsync(id, ct, cutoff);
		if (dated is { } dv)
			sources.Add(("https://assetdelivery.roblox.com/v1/asset/?id=" + id + "&version=" + dv.version, true,
				"live v" + dv.version + (dv.date == default ? "" : " " + dv.date.ToString("yyyy-MM-dd")) + (dv.newer ? ", made after " + (cutoff ?? _cut).ToString("yyyy-MM-dd") : ""), dv.version));
		// a dated pick only: wayback "by 2021" captures and roblox's latest can both be newer than the cutoff
		if (cutoff != null) liveOnly = true;
		var late = new List<(string url, bool live, string label, int? version)>();
		if (UseWayback(liveOnly))
		{
			// cdx (scheme-less) says which captures exist, so no blind guessing per url. only when cdx
			// itself fails fall back to the closest-capture urls
			var cdxOk = true;
			foreach (var u in new[] { "https://assetdelivery.roblox.com/v1/asset/?id=" + id, "http://www.roblox.com/asset/?id=" + id })
			{
				var (cap, ok, after) = await WbCaptureAsync(u, ct);
				if (cap != null) (after ? late : sources).Add((cap, false, "wayback " + cap.Split('/')[4][..8], null));
				cdxOk &= ok;
			}
			if (!cdxOk && _wb.Usable)
			{
				late.Add((Wb("https://assetdelivery.roblox.com/v1/asset/?id=" + id), false, "wayback assetdelivery", null));
				late.Add((Wb("http://www.roblox.com/asset/?id=" + id), false, "wayback www", null));
			}
		}
		sources.AddRange(late);
		if (cutoff == null) sources.Add(("https://assetdelivery.roblox.com/v1/asset/?id=" + id, true, HasLiveCookie ? "live latest (auth)" : "live latest", null));
		LastLiveError = "";
		foreach (var (url, live, label, version) in sources)
		{
			var (st, body, _) = await GetAsync(url, live, ct);
			if (live && st != 200) LastLiveError = LiveError(st, body);
			if (st != 200 || body == null || body.Length == 0) continue;
			body = Gunzip(body);
			if (LooksLikeHtml(body)) continue; // wayback error page
			if (body.Length < 4096 && body[0] == (byte)'{' && Encoding.UTF8.GetString(body).Contains("\"errors\"")) continue; // api error json
			return (body, label, version);
		}
		return (null, "", null);
	}

	/// <summary>
	/// Why live roblox refused the last content fetch (deleted, private, login expired), for the job log.
	/// </summary>
	public string LastLiveError { get; private set; } = "";

	private static string LiveError(int status, byte[]? body)
	{
		var msg = "";
		try
		{
			if (body is { Length: > 0 and < 4096 })
			{
				using var doc = JsonDocument.Parse(body);
				if (doc.RootElement.TryGetProperty("errors", out var errs) && errs.ValueKind == JsonValueKind.Array && errs.GetArrayLength() > 0
					&& errs[0].TryGetProperty("message", out var m)) msg = m.GetString() ?? "";
			}
		}
		catch { }
		return status == 0 ? "no answer" : status + (msg.Length > 0 ? " " + msg : "");
	}

	private static int InferType(byte[] d) => AssetPatcher.Detect(d) switch
	{
		AssetPatcher.Kind.Mesh => 4,
		AssetPatcher.Kind.Image => 1,
		_ => 10
	};

	private async Task<JsonElement?> JsonFromAsync(IEnumerable<(string url, bool live)> sources, CancellationToken ct)
	{
		foreach (var (url, live) in sources)
		{
			var (st, body, _) = await GetAsync(url, live, ct);
			if (st != 200 || body == null || body.Length == 0 || LooksLikeHtml(body)) continue;
			try { return JsonDocument.Parse(body).RootElement.Clone(); } catch { }
		}
		return null;
	}

	/// <summary>
	/// Asset ids from the Included Items of an archived www bundle page (closest capture to Importer:BundlePageTimestamp).
	/// </summary>
	private async Task<List<long>> ArchivedBundleItemsAsync(long bundleId, string name, CancellationToken ct)
	{
		var seo = System.Text.RegularExpressions.Regex.Replace(name, "[^A-Za-z0-9]+", "-").Trim('-');
		var url = "https://web.archive.org/web/" + _bundleStamp + "id_/https://www.roblox.com/bundles/" + bundleId + "/" + seo;
		var (st, body, _) = await GetAsync(url, false, ct);
		if (st != 200 || body == null) return new();
		var html = Encoding.UTF8.GetString(Gunzip(body)); // wayback serves some pages gzipped without saying so
		var at = html.IndexOf("Included Items", StringComparison.Ordinal);
		if (at < 0) return new();
		var block = html.Substring(at, Math.Min(20000, html.Length - at));
		var end = block.IndexOf("</ul>", StringComparison.Ordinal);
		if (end > 0) block = block[..end];
		return System.Text.RegularExpressions.Regex.Matches(block, @"/catalog/(\d+)/")
			.Select(m => long.Parse(m.Groups[1].Value)).Distinct().ToList();
	}

	/// <summary>
	/// Imports a bundle: its assets (listed off sale, 2021 sold parts and pack animations only in the bundle),
	/// its UserOutfit colors/scales, then the bundle itself under the roblox bundle id.
	/// </summary>
	public async Task<bool> ImportBundleAsync(long bundleId, Options opt, Action<string> log, CancellationToken ct)
	{
		var src = new List<(string, bool)>();
		if (UseWayback(opt.LiveOnly)) src.Add((Wb("https://catalog.roblox.com/v1/bundles/" + bundleId + "/details"), false));
		else if (!opt.LiveOnly && _wb.Enabled) log("bundle " + bundleId + ": wayback is down, using live roblox's item list");
		src.Add(("https://catalog.roblox.com/v1/bundles/" + bundleId + "/details", true));
		var d = await JsonFromAsync(src, ct);
		if (d is not { } b || !b.TryGetProperty("items", out var items))
		{
			log("bundle " + bundleId + ": FAILED, no details on wayback or live roblox");
			return false;
		}
		string S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
		var name = S(b, "name");
		// 2021 called packs AnimationPack, the api says AvatarAnimations now
		var type = S(b, "bundleType") is "AvatarAnimations" or "AnimationPack" ? "AnimationPack" : "BodyParts";
		log("bundle " + bundleId + ": " + name + " [" + type + "]");

		// roblox swapped parts of old bundles (dynamic heads etc), the archived 2021 page has the original Included Items
		var itemList = items.EnumerateArray().ToList();
		if (UseWayback(opt.LiveOnly))
		{
			var old = await ArchivedBundleItemsAsync(bundleId, name, ct);
			if (old.Count > 0)
			{
				log("  using the archived " + _stamp + " item list (" + old.Count + " items)");
				var outfits = itemList.Where(i => S(i, "type") == "UserOutfit");
				itemList = old.Select(o => JsonSerializer.SerializeToElement(new { id = o, type = "Asset" })).Concat(outfits).ToList();
			}
		}

		var assetOpt = new Options { List = opt.List, ForSale = false, Price = 0, Overwrite = opt.Overwrite, Recursive = opt.Recursive, LiveOnly = opt.LiveOnly, Prerender = opt.Prerender };
		var rows = new List<object>();
		var assetsIn = 0;
		var piecesMissing = 0;
		string outfitJson = "";
		foreach (var it in itemList)
		{
			ct.ThrowIfCancellationRequested();
			var id = it.TryGetProperty("id", out var iv) && iv.ValueKind == JsonValueKind.Number ? iv.GetInt64() : 0;
			var kind = S(it, "type");
			if (id <= 0) continue;
			var listedType = it.TryGetProperty("assetType", out var lt) && lt.ValueKind == JsonValueKind.Number ? lt.GetInt32() : 0;
			if (kind == "Asset" && listedType > 62)
			{
				log("  " + id + ": skipped, asset type " + listedType + " is newer than 2021 clients");
				continue;
			}
			if (kind == "UserOutfit" && outfitJson.Length > 0) continue; // newer bundles list extra outfits, the first is the main look
			if (kind == "UserOutfit")
			{
				// body colors/scales the bundle wears with, as avatar json
				var o = await JsonFromAsync(new[] { ("https://avatar.roblox.com/v1/outfits/" + id + "/details", true) }, ct);
				if (o is { } oj)
				{
					outfitJson = JsonSerializer.Serialize(new
					{
						bodyColors = oj.TryGetProperty("bodyColors", out var bc) ? bc : default(JsonElement?),
						scales = oj.TryGetProperty("scale", out var sc) ? sc : default(JsonElement?),
						playerAvatarType = S(oj, "playerAvatarType")
					});
					log("  outfit " + id + ": body colors and scales saved");
				}
				else log("  outfit " + id + ": no details, bundle uses default colors");
				rows.Add(new { assetId = id, name = S(it, "name"), type = "UserOutfit", assetTypeId = 0 });
				continue;
			}
			var ok = await ImportAsync(id, assetOpt, l => log("  " + l), ct);
			piecesMissing += LastMissing;
			var typeId = it.TryGetProperty("assetType", out var at) && at.ValueKind == JsonValueKind.Number ? at.GetInt32() : 0;
			var itemName = S(it, "name");
			if (typeId == 0 || itemName.Length == 0)
			{
				// archived item lists only have ids, the stored asset knows the rest
				var info = await _internal.GetAsync("assetdelivery", "/i1/assets/" + id);
				if (info.Body is { } ib)
				{
					if (typeId == 0 && ib.TryGetProperty("assetTypeId", out var tv) && tv.ValueKind == JsonValueKind.Number) typeId = tv.GetInt32();
					if (itemName.Length == 0 && ib.TryGetProperty("name", out var nv) && nv.ValueKind == JsonValueKind.String) itemName = nv.GetString() ?? "";
				}
			}
			if (!ok) { log("  " + id + ": left out of the bundle"); continue; }
			if (typeId > 62) { log("  " + id + ": skipped, asset type " + typeId + " is newer than 2021 clients"); continue; }
			rows.Add(new { assetId = id, name = itemName, type = "Asset", assetTypeId = typeId });
			assetsIn++;
		}
		if (assetsIn == 0)
		{
			log("bundle " + bundleId + ": FAILED, none of its items imported");
			return false;
		}

		var product = b.TryGetProperty("product", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;
		var price = opt.Price ?? (product.ValueKind == JsonValueKind.Object && product.TryGetProperty("priceInRobux", out var pr) && pr.ValueKind == JsonValueKind.Number ? pr.GetInt32() : 0);
		var onSale = opt.ForSale && (product.ValueKind != JsonValueKind.Object || !product.TryGetProperty("isForSale", out var fs) || fs.ValueKind != JsonValueKind.False);
		var made = await _internal.CallAsync("catalog", "POST", "/i1/bundles", new
		{
			id = bundleId,
			name,
			description = S(b, "description"),
			bundleType = type,
			creatorId = _creatorId,
			creatorType = 0,
			priceRobux = price,
			isForSale = opt.List && onSale,
			outfitJson,
			items = rows
		});
		log(made.Ok ? "bundle " + bundleId + ": listed for " + price + " R$" + (opt.List && onSale ? "" : " (off sale)") : "bundle " + bundleId + ": FAILED to create (" + made.Status + ")");
		if (made.Ok && opt.Prerender) await PrerenderAsync("Bundle", bundleId, log);
		if (made.Ok && piecesMissing > 0) log("bundle " + bundleId + ": FAILED, " + piecesMissing + " pieces of its items are missing, it may render broken");
		LastMissing = piecesMissing;
		return made.Ok;
	}

	/// <summary>Pieces the last ImportAsync couldn't get even on a second try (the item itself went in).</summary>
	public int LastMissing { get; private set; }

	/// <summary>
	/// Imports one asset and everything it references.
	/// </summary>
	public async Task<bool> ImportAsync(long rootId, Options opt, Action<string> log, CancellationToken ct)
	{
		var queue = new Queue<(long id, int depth)>();
		queue.Enqueue((rootId, 0));
		var seen = new HashSet<long>();
		var rootOk = false;
		var rootChanged = true; // false when an overwrite fetched the very bytes already stored
		var wbNoted = false;
		var missing = new List<(long id, int depth)>();
		var retried = false;
		LastMissing = 0;
		while (true)
		{
			if (queue.Count == 0)
			{
				if (missing.Count == 0 || retried || !rootOk) break;
				// a 429, a timeout, a cdn hiccup: the same piece usually comes through a few seconds later
				retried = true;
				log("  trying " + missing.Count + " failed piece" + (missing.Count == 1 ? "" : "s") + " again");
				await Task.Delay(3000, ct);
				foreach (var m in missing) { seen.Remove(m.id); queue.Enqueue(m); }
				missing.Clear();
				continue;
			}
			ct.ThrowIfCancellationRequested();
			if (!wbNoted && !opt.LiveOnly && _wb.Enabled && !_wb.Usable)
			{
				wbNoted = true;
				log((rootOk ? "  " : "") + rootId + ": wayback is down, using live roblox");
			}
			var (id, depth) = queue.Dequeue();
			if (!seen.Add(id)) continue;
			var isRoot = id == rootId;

			var have = await _internal.GetAsync("assetdelivery", "/i1/assets/" + id);
			var exists = have.Ok;
			if (exists && have.Body is { } hb && hb.TryGetProperty("isLocal", out var hl) && hl.ValueKind == System.Text.Json.JsonValueKind.True)
			{
				// our 2021 counter already gave this id to a local upload, the roblox asset can't take it
				log((isRoot ? "" : "  ") + id + ": FAILED, id is used by a local asset");
				if (isRoot) return false;
				missing.Add((id, depth));
				continue;
			}
			Meta? meta = null;
			if (exists && !(opt.Overwrite && (isRoot || opt.OverwriteRefs)))
			{
				log((isRoot ? "" : "  ") + id + ": already stored");
				// an earlier import may have missed some of its pieces (a failed fetch, the old id scan): check them, fetch what's gone
				var storedType = have.Body is { } sb && sb.TryGetProperty("assetTypeId", out var st) && st.ValueKind == System.Text.Json.JsonValueKind.Number ? st.GetInt32() : 0;
				if (opt.Recursive && depth < _maxDepth && storedType is not (1 or 3 or 4) && await _internal.GetBytesAsync("assetdelivery", "/i1/assets/" + id + "/content") is { } stored)
				{
					var storedRefs = new HashSet<long>();
					try { AssetPatcher.Patch(stored, storedRefs); } catch { }
					storedRefs.Remove(id);
					foreach (var r in storedRefs) queue.Enqueue((r, depth + 1));
				}
				if (!isRoot) continue;
			}
			else
			{
				meta = await FetchMetaAsync(id, opt.LiveOnly, log, ct);
				if (meta?.AssetTypeId > 62)
				{
					// layered clothing hsr (75), dynamic head parts...: nothing a 2021 client reads, assetdelivery won't take it
					if (isRoot) { log(id + ": FAILED, asset type " + meta.AssetTypeId + " is newer than 2021 clients"); return false; }
					log("  " + id + ": skipped, asset type " + meta.AssetTypeId + " is newer than 2021 clients");
					continue;
				}
				var (data, source, robloxVersion) = await FetchContentAsync(id, opt.LiveOnly, ct, meta?.AssetTypeId ?? 0, isRoot ? opt.Cutoff : null);
				if (data == null)
				{
					var tried = UseWayback(opt.LiveOnly) ? "wayback or live roblox" : !opt.LiveOnly && _wb.Enabled ? "live roblox (wayback is down)" : "live roblox";
					log((isRoot ? "" : "  ") + id + ": FAILED, content not on " + tried + (HasLiveCookie ? "" : ", live roblox needs Importer:RobloSecurity")
					+ (LastLiveError.Length > 0 ? " (roblox said: " + LastLiveError + ")" : ""));
					if (isRoot) return false;
					missing.Add((id, depth));
					continue;
				}
				var refs = new HashSet<long>();
				byte[] patched;
				try { patched = AssetPatcher.Patch(data, refs); }
				catch (Exception e)
				{
					log((isRoot ? "" : "  ") + id + ": FAILED to patch, " + e.Message);
					if (isRoot) return false;
					missing.Add((id, depth));
					continue;
				}
				refs.Remove(id);
				// an overwrite without roblox metadata keeps the stored type, guessing from content can turn a hat into an accessory
				var storedTypeId = exists && have.Body is { } tb && tb.TryGetProperty("assetTypeId", out var stv) && stv.ValueKind == JsonValueKind.Number ? stv.GetInt32() : 0;
				var typeId = meta?.AssetTypeId > 0 ? meta.AssetTypeId : storedTypeId > 0 ? storedTypeId : isRoot && opt.RootTypeHint > 0 ? opt.RootTypeHint
					: AssetPatcher.TypeFromContent(patched) is > 0 and var fromContent ? fromContent : InferType(data);
				var kind = AssetPatcher.Detect(data);
				if (kind == AssetPatcher.Kind.Image && typeId == 4) typeId = 1; // roblox metadata mislabels some textures
				// a mesh file is a mesh whatever roblox says: some old limbs are labelled leftarm/torso (27-31) but hold a bare mesh,
				// the thumbnailer then tries to build a body part out of it and fails
				if (kind == AssetPatcher.Kind.Mesh && typeId != 4) typeId = 4;
				if (kind == AssetPatcher.Kind.Mesh && MeshConverter.NeedsConvert(patched))
				{
					// newer than 2021 clients read, rewrite as 2.00
					var ver = MeshConverter.Version(patched);
					var conv = MeshConverter.ToV2(patched, out var why);
					if (conv != null)
					{
						patched = conv;
						log((isRoot ? "" : "  ") + id + ": converted mesh " + ver + " to 2.00");
					}
					else log((isRoot ? "" : "  ") + id + ": WARNING mesh " + ver + " could not be converted (" + why + "), it may render invisible");
				}
				if (AnimationConverter.HasCurveAnimation(patched))
				{
					// new and ugc emotes ship CurveAnimations, 2021 clients only play KeyframeSequences
					var kfs = AnimationConverter.ToKeyframeSequence(patched, out var awhy, out var frames);
					if (kfs != null)
					{
						patched = kfs;
						log((isRoot ? "" : "  ") + id + ": converted CurveAnimation to KeyframeSequence (" + frames + " keyframes)");
					}
					else log((isRoot ? "" : "  ") + id + ": WARNING CurveAnimation could not be converted (" + awhy + "), 2021 clients won't play it");
				}
				var name = string.IsNullOrEmpty(meta?.Name) ? (exists ? null : "Asset " + id) : meta!.Name; // null keeps the stored name
				var store = await _internal.CallAsync("assetdelivery", "POST", "/i1/assets", new
				{
					assetId = id,
					name,
					assetTypeId = typeId,
					creatorId = _creatorId,
					contentBase64 = Convert.ToBase64String(patched),
					isUnlisted = isRoot && !opt.RootUnlisted ? (bool?)null : true, // meshes/textures an item pulls in stay out of the library
					prerender = false, // pieces land after their parent, the parent would render without them: queued at the end
					replace = true, // the one version a 2021 client knew, under roblox's number; older copies of it go
					version = robloxVersion
				}, TimeSpan.FromMinutes(2));
				if (!store.Ok)
				{
					log((isRoot ? "" : "  ") + id + ": FAILED to store (" + store.Status + ")" + (store.Body?.ToString() ?? ""));
					if (isRoot) return false;
					missing.Add((id, depth));
					continue;
				}
				var same = store.Body is { } ub && ub.TryGetProperty("unchanged", out var uv) && uv.ValueKind == JsonValueKind.True;
				if (isRoot) rootChanged = !same;
				log((isRoot ? "" : "  ") + id + ": " + (same ? "unchanged, already " : "stored ") + name + " [type " + typeId + ", " + patched.Length / 1024 + " KB, " + source
					+ (meta != null ? ", meta from " + meta.Source : "") + "]" + (refs.Count > 0 ? " refs " + string.Join(",", refs) : ""));
				if (opt.Recursive && depth < _maxDepth)
					foreach (var r in refs) queue.Enqueue((r, depth + 1));
				if (isRoot && refs.Count > 0) opt.OnRootRefs?.Invoke(refs);
			}

			if (isRoot)
			{
				rootOk = true;
				if (opt.List)
				{
					meta ??= await FetchMetaAsync(id, opt.LiveOnly, log, ct);
					var info = await _internal.GetAsync("assetdelivery", "/i1/assets/" + id);
					var typeId = meta?.AssetTypeId > 0 ? meta.AssetTypeId
						: info.Body is { } b && b.TryGetProperty("assetTypeId", out var tv) ? tv.GetInt32() : 0;
					if (!Listable.Contains(typeId))
					{
						log("  not listed: type " + typeId + " is not an avatar shop type");
						continue;
					}
					// collectibles that were off sale on roblox stay off sale, selling them unlimited makes no sense
					var forSale = opt.ForSale && !(meta != null && (meta.IsLimited || meta.IsLimitedUnique) && !meta.IsForSale);
					if (opt.ForSale && !forSale) log("  limited was off sale on roblox, listed off sale");
					var listed = await _internal.CallAsync("catalog", "PUT", "/i1/items/" + id, new
					{
						name = meta?.Name ?? (info.Body is { } nb && nb.TryGetProperty("name", out var nv) ? nv.GetString() : "Asset " + id),
						description = meta?.Description ?? "",
						assetTypeId = typeId,
						creatorId = _creatorId,
						priceRobux = opt.Price ?? meta?.Price ?? 0,
						isForSale = forSale,
						isLimited = meta?.IsLimited ?? false,
						isLimitedUnique = meta?.IsLimitedUnique ?? false,
						stock = meta?.IsLimitedUnique == true ? meta.Remaining : null,
						isFeatured = opt.Featured
					});
					log(listed.Ok ? "  listed in catalog for " + (opt.Price ?? meta?.Price ?? 0) + " R$" + (forSale ? "" : " (off sale)") : "  FAILED to list (" + listed.Status + ")");
				}
			}
		}
		LastMissing = missing.Select(m => m.id).Distinct().Count();
		if (rootOk && LastMissing > 0)
			log(rootId + ": FAILED, " + LastMissing + " of its pieces are missing (" + string.Join(",", missing.Select(m => m.id).Distinct()) + "), it may render broken");
		if (rootOk && opt.Prerender && rootChanged) await PrerenderAsync("Asset", rootId, log);
		return rootOk;
	}

	// whole tree is stored now: drop what was drawn of an older copy and queue the 2d + 3d renders
	private async Task PrerenderAsync(string kind, long id, Action<string> log)
	{
		var r = await _internal.PostAsync("thumbnails", "/i1/cache/prerender", new { kind, id, drop = true });
		if (!r.Ok) log("  " + id + ": thumbnails not queued (" + r.Status + ")");
	}
}
