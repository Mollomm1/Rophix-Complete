using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace Roblox.Admin.Services;

/// <summary>
/// Pages through a roblox catalog search (a www.roblox.com/catalog link, its filters as given) and keeps what a 2021
/// client can use and we don't list yet. The import goes through ImportJobs like the import page.
/// </summary>
public class RobloxScraper
{
	public class Entry
	{
		public long Id { get; init; }
		public string Kind { get; init; } = "Asset"; // Asset, Bundle
		public string Name { get; init; } = "";
		public int? AssetType { get; init; }
		public string? BundleType { get; set; }
		public int Price { get; init; }
		public DateTime? Created { get; init; }
	}

	public class Scan
	{
		public string Id { get; } = Guid.NewGuid().ToString("N")[..12];
		public string Url { get; init; } = "";
		public string State { get; set; } = "Running"; // Running, Done, Failed, Cancelled
		public int Pages { get; set; }
		public int Found { get; set; }
		public int TooNew { get; set; }
		public int Listed { get; set; } // already in our catalog
		public int Queries { get; set; } // price windows searched (roblox stops every search at 1000 results)
		public int Unreached { get; set; } // prices with more items than every sort order together reaches
		public string Error { get; set; } = "";
		public DateTime Created { get; } = DateTime.UtcNow;
		public DateTime? Finished { get; set; }
		public long StartedBy { get; init; }
		public string? ImportJobId { get; set; }
		public int PageLimit { get; init; } // stop after this many pages, 0 = no limit
		public string? Decision { get; set; } // Approved, Rejected (null: waiting for review)
		public long DecidedBy { get; set; }
		public int Removed { get; set; } // left out on approve
		public List<Entry> New { get; } = new();
		internal CancellationTokenSource Cts { get; } = new();
	}

	// 2021's newest avatar type is EmoteAnimation (61). above it: video, layered clothing, eyebrows/eyelashes, mood, dynamic heads, makeup
	public const int Newest2021Type = 61;
	private static readonly HashSet<string> OldBundleTypes = new(StringComparer.OrdinalIgnoreCase) { "BodyParts", "AvatarAnimations", "AnimationPack" };

	// web catalog link params -> catalog api v2 search params
	private static readonly Dictionary<string, string> Params = new(StringComparer.OrdinalIgnoreCase)
	{
		["taxonomy"] = "Taxonomy", ["category"] = "Category", ["subcategory"] = "Subcategory", ["keyword"] = "Keyword",
		["creatorname"] = "CreatorName", ["creatortype"] = "CreatorType", ["creatortargetid"] = "CreatorTargetId",
		["currencytype"] = "CurrencyType", ["pxmin"] = "MinPrice", ["pxmax"] = "MaxPrice", ["minprice"] = "MinPrice", ["maxprice"] = "MaxPrice",
		["salestypefilter"] = "SalesTypeFilter", ["sorttype"] = "SortType", ["sortaggregation"] = "SortAggregation",
		["includenotforsale"] = "IncludeNotForSale", ["genres"] = "Genres"
	};

	private readonly IHttpClientFactory _http;
	private readonly Sql _sql;
	private readonly ILogger<RobloxScraper> _log;
	private readonly int _maxPages;
	private readonly ConcurrentDictionary<string, Scan> _scans = new();

	public RobloxScraper(IHttpClientFactory http, Sql sql, IConfiguration config, ILogger<RobloxScraper> log)
	{
		_http = http;
		_sql = sql;
		_log = log;
		_maxPages = (config.GetValue("Scraper:MaxItems", 1_000_000) + 119) / 120; // 120 a page
	}

	public IEnumerable<Scan> All => _scans.Values.OrderByDescending(s => s.Created);
	public Scan? Get(string id) => _scans.TryGetValue(id, out var s) ? s : null;

	/// <summary>The api query for a www.roblox.com/catalog link, null when it isn't one.</summary>
	public static string? Query(string link) => QueryParams(link) is { } p ? Join(p) : null;

	/// <summary>A search built on the page instead of pasted. Empty creator = everyone.</summary>
	public class Search
	{
		public string? Taxonomy { get; set; }
		public string? Creator { get; set; }
		public string? Keyword { get; set; }
		public int SortType { get; set; } // 0 relevance (roblox's front page), 1 favorited, 2 bestselling, 3 recently published, 4 price up, 5 price down
		public int? SortAggregation { get; set; } // 5 all time, 3 past week, 1 past day (favorited / bestselling)
		public string Currency { get; set; } = "robux"; // robux, free, any
		public long? MinPrice { get; set; }
		public long? MaxPrice { get; set; }
		public bool LimitedOnly { get; set; }
	}

	/// <summary>The www.roblox.com/catalog link for a search, so a scan always has one link that opens the same page on roblox.</summary>
	public static string Link(Search s)
	{
		var p = new List<(string, string)>();
		p.Add(("taxonomy", string.IsNullOrWhiteSpace(s.Taxonomy) ? AllTaxonomy : s.Taxonomy.Trim())); // roblox's own "All" when none is picked
		if (!string.IsNullOrWhiteSpace(s.Creator)) p.Add(("CreatorName", s.Creator.Trim()));
		if (!string.IsNullOrWhiteSpace(s.Keyword)) p.Add(("Keyword", s.Keyword.Trim()));
		if (s.Currency == "robux")
		{
			p.Add(("CurrencyType", "3"));
			p.Add(("pxMin", Math.Clamp(s.MinPrice ?? 1, 1, int.MaxValue).ToString()));
			p.Add(("pxMax", Math.Clamp(s.MaxPrice ?? int.MaxValue, 1, int.MaxValue).ToString()));
		}
		else if (s.Currency == "free") p.Add(("CurrencyType", "5"));
		p.Add(("salesTypeFilter", s.LimitedOnly ? "2" : "1"));
		p.Add(("SortType", Math.Clamp(s.SortType, 0, 5).ToString()));
		if (s.SortType is 1 or 2) p.Add(("SortAggregation", (s.SortAggregation is 1 or 3 or 5 ? s.SortAggregation.Value : 5).ToString()));
		return "https://www.roblox.com/catalog?" + string.Join("&", p.Select(x => x.Item1 + "=" + Uri.EscapeDataString(x.Item2)));
	}

	public const string AllTaxonomy = "tZsUsd2BqGViQrJ9Vs3Wah";

	public record Category(string Name, string Taxonomy, List<Category> Subcategories);

	private (DateTime at, List<Category> list)? _menu;

	/// <summary>
	/// Roblox's catalog categories minus the ones only newer types live in (layered clothing, shoes, dynamic heads, makeup...).
	/// </summary>
	public async Task<List<Category>> CategoriesAsync(CancellationToken ct)
	{
		if (_menu is { } m && DateTime.UtcNow - m.at < TimeSpan.FromHours(6)) return m.list;
		var d = await GetJsonAsync("https://catalog.roblox.com/v1/search/navigation-menu-items", ct);
		static bool Old(JsonElement e)
		{
			var types = e.TryGetProperty("assetTypeIds", out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(x => x.GetInt32()).ToList() : new();
			var bundles = e.TryGetProperty("bundleTypeIds", out var b) && b.ValueKind == JsonValueKind.Array ? b.EnumerateArray().Select(x => x.GetInt32()).ToList() : new();
			return types.Any(t => t <= Newest2021Type) || bundles.Any(t => t is 1 or 2); // 1 body parts, 2 animations (3 shoes, 4 dynamic heads)
		}
		var list = new List<Category>();
		if (d is { } menu && menu.TryGetProperty("categories", out var cats) && cats.ValueKind == JsonValueKind.Array)
			foreach (var c in cats.EnumerateArray())
			{
				if (!Old(c)) continue;
				var subs = c.TryGetProperty("subcategories", out var s) && s.ValueKind == JsonValueKind.Array
					? s.EnumerateArray().Where(Old).Select(x => new Category(S(x, "name"), S(x, "taxonomy"), new())).Where(x => x.Taxonomy.Length > 0).ToList()
					: new();
				if (S(c, "taxonomy").Length > 0) list.Add(new Category(S(c, "name"), S(c, "taxonomy"), subs));
			}
		_menu = (DateTime.UtcNow, list);
		return list;
	}

	private static string Join(Dictionary<string, string> p) => string.Join("&", p.Select(x => x.Key + "=" + Uri.EscapeDataString(x.Value)));

	private static Dictionary<string, string>? QueryParams(string link)
	{
		if (!Uri.TryCreate(link.Trim(), UriKind.Absolute, out var u)) return null;
		if (!(u.Host.Equals("roblox.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".roblox.com", StringComparison.OrdinalIgnoreCase))) return null;
		if (!u.AbsolutePath.TrimEnd('/').EndsWith("/catalog", StringComparison.OrdinalIgnoreCase)) return null;
		var q = System.Web.HttpUtility.ParseQueryString(u.Query);
		var outp = new Dictionary<string, string>();
		foreach (var k in q.AllKeys)
		{
			if (k == null || !Params.TryGetValue(k, out var name) || string.IsNullOrWhiteSpace(q[k])) continue;
			var v = q[k]!.Trim();
			if (name is "MinPrice" or "MaxPrice") v = long.TryParse(v, out var n) ? Math.Clamp(n, 0, int.MaxValue).ToString() : "";
			if (v.Length > 0) outp[name] = v;
		}
		// a price floor without a ceiling: any price
		if (outp.ContainsKey("MinPrice") && !outp.ContainsKey("MaxPrice")) outp["MaxPrice"] = int.MaxValue.ToString();
		return outp;
	}

	public Scan Start(string link, long adminId, int pageLimit = 0)
	{
		var scan = new Scan { Url = link.Trim(), StartedBy = adminId, PageLimit = Math.Max(0, pageLimit) };
		_scans[scan.Id] = scan;
		foreach (var old in _scans.Values.OrderByDescending(s => s.Created).Skip(20)) _scans.TryRemove(old.Id, out _);
		_ = Task.Run(() => RunAsync(scan));
		return scan;
	}

	public bool Cancel(string id)
	{
		if (!_scans.TryGetValue(id, out var s) || s.State != "Running") return false;
		s.Cts.Cancel();
		return true;
	}

	// catalog search allows 12 requests a minute per ip (x-ratelimit-limit: 12;w=60) and says what's left and when the
	// window resets. go by that, shared by every scan: guessing a pace got 429s and lost whole scans
	private class Limit
	{
		public readonly SemaphoreSlim Gate = new(1, 1);
		public DateTime WaitUntil = DateTime.MinValue;
	}

	// per host: thumbnail lookups for the review list shouldn't queue behind a scan waiting out the search limit
	private readonly ConcurrentDictionary<string, Limit> _limits = new(StringComparer.OrdinalIgnoreCase);

	private static int? Header(HttpResponseMessage res, string name) =>
		res.Headers.TryGetValues(name, out var v) && int.TryParse(v.First().Split(',', ';')[0].Trim(), out var n) ? n : null;

	private async Task<JsonElement?> GetJsonAsync(string url, CancellationToken ct)
	{
		using var client = _http.CreateClient("roblox");
		var lim = _limits.GetOrAdd(new Uri(url).Host, _ => new Limit());
		for (var errors = 0; ;)
		{
			HttpResponseMessage res;
			await lim.Gate.WaitAsync(ct);
			try
			{
				var wait = lim.WaitUntil - DateTime.UtcNow;
				if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
				res = await client.GetAsync(url, ct);
				var left = Header(res, "x-ratelimit-remaining");
				var reset = Header(res, "x-ratelimit-reset");
				if (res.StatusCode == HttpStatusCode.TooManyRequests)
					lim.WaitUntil = DateTime.UtcNow + (res.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(Math.Max(reset ?? 30, 5)));
				else if (left is <= 0 && reset != null) lim.WaitUntil = DateTime.UtcNow + TimeSpan.FromSeconds(reset.Value + 1);
			}
			finally { lim.Gate.Release(); }
			using (res)
			{
				if (res.StatusCode == HttpStatusCode.TooManyRequests) continue; // waits out the window, as long as it takes
				if ((int)res.StatusCode >= 500 && ++errors < 6) { await Task.Delay(TimeSpan.FromSeconds(5 * errors), ct); continue; }
				var body = await res.Content.ReadAsStringAsync(ct);
				if (!res.IsSuccessStatusCode) throw new InvalidOperationException("roblox answered " + (int)res.StatusCode + " " + body[..Math.Min(body.Length, 200)]);
				return JsonDocument.Parse(body).RootElement.Clone();
			}
		}
	}

	// review list pictures: roblox's image urls, looked up a page at a time, and the image bytes (the panel only loads its own images)
	private readonly ConcurrentDictionary<string, string> _thumbUrls = new();
	private readonly ConcurrentDictionary<string, byte[]> _thumbs = new();

	public async Task ResolveThumbsAsync(IEnumerable<Entry> entries, CancellationToken ct)
	{
		foreach (var kind in new[] { "Asset", "Bundle" })
		{
			var ids = entries.Where(e => e.Kind == kind && !_thumbUrls.ContainsKey(kind + ":" + e.Id)).Select(e => e.Id).Distinct().ToList();
			foreach (var chunk in ids.Chunk(100))
			{
				var url = kind == "Asset"
					? "https://thumbnails.roblox.com/v1/assets?assetIds=" + string.Join(",", chunk) + "&size=150x150&format=Png&isCircular=false"
					: "https://thumbnails.roblox.com/v1/bundles/thumbnails?bundleIds=" + string.Join(",", chunk) + "&size=150x150&format=Png&isCircular=false";
				try
				{
					if (await GetJsonAsync(url, ct) is { } d && d.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
						foreach (var t in data.EnumerateArray())
							if (S(t, "state") == "Completed" && S(t, "imageUrl").StartsWith("https://", StringComparison.Ordinal))
								_thumbUrls[kind + ":" + L(t, "targetId")] = S(t, "imageUrl");
				}
				catch (Exception e) when (e is not OperationCanceledException) { _log.LogInformation("scraper thumbnails: {Error}", e.Message); }
			}
		}
	}

	public async Task<byte[]?> ThumbAsync(string kind, long id, CancellationToken ct)
	{
		var key = kind + ":" + id;
		if (_thumbs.TryGetValue(key, out var hit)) return hit;
		if (!_thumbUrls.TryGetValue(key, out var url) || !new Uri(url).Host.EndsWith(".rbxcdn.com", StringComparison.OrdinalIgnoreCase)) return null;
		using var client = _http.CreateClient("roblox");
		try
		{
			var bytes = await client.GetByteArrayAsync(url, ct);
			if (_thumbs.Count > 5000) _thumbs.Clear(); // a few MB at most, the next look fetches again
			_thumbs[key] = bytes;
			return bytes;
		}
		catch (HttpRequestException) { return null; }
	}

	private static string S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
	private static long L(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
	private static int? I(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;

	private const int Cap = 1000;

	// the scan's own page limit (from the page) under the overall one (Scraper:MaxItems)
	private int PageCap(Scan s) => s.PageLimit > 0 ? Math.Min(s.PageLimit, _maxPages) : _maxPages;

	// one search, all its pages. returns how many rows it gave (Cap = it was cut off)
	private async Task<int> SearchAsync(Scan scan, Dictionary<string, string> q, List<Entry> assets, List<Entry> bundles, HashSet<(string, long)> seen, CancellationToken ct)
	{
		var query = Join(q);
		var rows = 0;
		string? cursor = null;
		scan.Queries++;
		do
		{
			var page = await GetJsonAsync("https://catalog.roblox.com/v2/search/items/details?" + query + "&Limit=120"
				+ (cursor == null ? "" : "&Cursor=" + Uri.EscapeDataString(cursor)), ct);
			scan.Pages++;
			if (page is not { } p || !p.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) break;
			foreach (var i in data.EnumerateArray())
			{
				rows++;
				var e = new Entry
				{
					Id = L(i, "id"), Kind = S(i, "itemType") == "Bundle" ? "Bundle" : "Asset", Name = S(i, "name"), AssetType = I(i, "assetType"),
					Price = I(i, "price") ?? I(i, "lowestPrice") ?? 0,
					Created = DateTime.TryParse(S(i, "itemCreatedUtc"), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var c) ? c : null
				};
				if (e.Id <= 0 || !seen.Add((e.Kind, e.Id))) continue;
				scan.Found++;
				if (e.Kind == "Bundle") bundles.Add(e);
				else if (e.AssetType is null or > Newest2021Type) scan.TooNew++;
				else assets.Add(e);
			}
			cursor = p.TryGetProperty("nextPageCursor", out var nc) && nc.ValueKind == JsonValueKind.String ? nc.GetString() : null;
		} while (!string.IsNullOrEmpty(cursor) && scan.Pages < PageCap(scan));
		return rows;
	}

	private async Task RunAsync(Scan scan)
	{
		var ct = scan.Cts.Token;
		try
		{
			var baseQ = QueryParams(scan.Url) ?? throw new InvalidOperationException("not a roblox catalog link");
			long lo = baseQ.TryGetValue("MinPrice", out var mn) ? long.Parse(mn) : 0, hi = baseQ.TryGetValue("MaxPrice", out var mx) ? long.Parse(mx) : int.MaxValue;
			var assets = new List<Entry>();
			var bundles = new List<Entry>();
			var seen = new HashSet<(string, long)>();
			// roblox ends every search at 1000 results: a price window that fills up gets split until each one fits,
			// a single price that still doesn't fit is searched again in every sort order
			var windows = new Stack<(long lo, long hi)>();
			windows.Push((lo, hi));
			while (windows.Count > 0 && scan.Pages < PageCap(scan))
			{
				var (wlo, whi) = windows.Pop();
				var q = new Dictionary<string, string>(baseQ) { ["MinPrice"] = wlo.ToString(), ["MaxPrice"] = whi.ToString() };
				var rows = await SearchAsync(scan, q, assets, bundles, seen, ct);
				if (rows < Cap) continue;
				if (whi > wlo)
				{
					// prices bunch up low: split geometrically, 1..2^31 is ~31 halvings of the exponent instead of the value
					var mid = (long)Math.Sqrt(Math.Max(wlo, 1) * (double)whi);
					mid = Math.Clamp(mid, wlo, whi - 1);
					windows.Push((mid + 1, whi));
					windows.Push((wlo, mid));
					continue;
				}
				var before = seen.Count;
				foreach (var sort in new[] { "0", "1", "2", "3", "4", "5" }.Where(x => !q.TryGetValue("SortType", out var cur) || cur != x))
				{
					if (scan.Pages >= PageCap(scan)) break;
					var qs = new Dictionary<string, string>(q) { ["SortType"] = sort };
					await SearchAsync(scan, qs, assets, bundles, seen, ct);
				}
				scan.Unreached++;
				_log.LogInformation("scrape {Id}: price {Price} has more than {Cap} items, other sorts added {N}", scan.Id, wlo, Cap, seen.Count - before);
			}

			// bundles: the search doesn't say what's inside. dynamic heads, mood and newer character bundles hold types 2021 can't use
			var oldBundles = new List<Entry>();
			foreach (var chunk in bundles.Chunk(50))
			{
				var details = await GetJsonAsync("https://catalog.roblox.com/v1/bundles/details?bundleIds=" + string.Join(",", chunk.Select(b => b.Id)), ct);
				var byId = new Dictionary<long, JsonElement>();
				if (details is { ValueKind: JsonValueKind.Array } arr) foreach (var d in arr.EnumerateArray()) byId[L(d, "id")] = d;
				foreach (var b in chunk)
				{
					if (!byId.TryGetValue(b.Id, out var d)) { scan.TooNew++; continue; }
					b.BundleType = S(d, "bundleType");
					var newPart = d.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array && items.EnumerateArray()
						.Any(x => S(x, "type") == "Asset" && (I(x, "assetType") ?? 0) > Newest2021Type);
					if (!OldBundleTypes.Contains(b.BundleType) || newPart) scan.TooNew++;
					else oldBundles.Add(b);
				}
			}

			// unique: what our catalog doesn't list yet
			var haveItems = new HashSet<long>();
			foreach (var chunk in assets.Select(a => a.Id).Distinct().Chunk(1000))
				haveItems.UnionWith(await _sql.QueryAsync<long>("catalog", "SELECT AssetId FROM Items WHERE AssetId IN @ids", new { ids = chunk }));
			var haveBundles = new HashSet<long>();
			foreach (var chunk in oldBundles.Select(b => b.Id).Distinct().Chunk(1000))
				haveBundles.UnionWith(await _sql.QueryAsync<long>("catalog", "SELECT Id FROM Bundles WHERE Id IN @ids", new { ids = chunk }));
			foreach (var e in assets.Concat(oldBundles))
			{
				if (e.Kind == "Bundle" ? haveBundles.Contains(e.Id) : haveItems.Contains(e.Id)) scan.Listed++;
				else lock (scan.New) scan.New.Add(e);
			}
			scan.State = "Done";
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested) { scan.State = "Cancelled"; }
		catch (Exception e)
		{
			scan.State = "Failed";
			scan.Error = e.Message;
			_log.LogWarning(e, "scrape {Id} failed", scan.Id);
		}
		finally { scan.Finished = DateTime.UtcNow; }
	}
}
