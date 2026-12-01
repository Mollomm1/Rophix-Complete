using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Catalog.Database;
using Roblox.Users.Client;
using System.Text.Json;

namespace Roblox.Catalog.Controllers;

/// <summary>
/// 2021 avatar shop search, shapes match the catalog page bundle.
/// </summary>
[ApiController]
public class SearchController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly UsersClient _users;
	private readonly Roblox.ServiceDiscovery.IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public SearchController(AppDbContext db, UsersClient users, Roblox.ServiceDiscovery.IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_db = db;
		_users = users;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private async Task<HttpClient?> EconomyAsync()
	{
		var svc = await _resolver.GetServiceAsync("economy");
		if (svc == null || !svc.Endpoints.Any()) return null;
		var ep = svc.PickEndpoint();
		var client = _http.CreateClient();
		client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
		client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
		client.Timeout = TimeSpan.FromSeconds(5);
		return client;
	}

	// 2021 library (CatalogContext=2) categories -> asset types
	private static readonly Dictionary<int, (string name, int[] types)> LibraryCategories = new()
	{
		{ 6, ("Models", new[] { 10 }) },
		{ 8, ("Decals", new[] { 13 }) },
		{ 9, ("Audio", new[] { 3 }) },
		{ 22, ("Meshes", new[] { 4, 40 }) },
		{ 7, ("Plugins", new[] { 38 }) },
		{ 23, ("Videos", new[] { 62 }) },
		{ 24, ("Animations", new[] { 24 }) },
	};

	/// <summary>
	/// Library search (develop/library), uploaded models/decals/audio/meshes/plugins from assetdelivery.
	/// </summary>
	[HttpGet("/v1/library/search")]
	public async Task<IActionResult> Library([FromQuery] string? keyword, [FromQuery] int? category, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		var take = Math.Clamp(limit ?? 30, 1, 60);
		var cat = category != null && LibraryCategories.ContainsKey(category.Value) ? category.Value : 6;
		long.TryParse(cursor, out var after);
		var rows = new List<(long id, string name, int type, long creator)>();
		var more = false;
		try
		{
			var svc = await _resolver.GetServiceAsync("assetdelivery");
			if (svc != null && svc.Endpoints.Any())
			{
				var ep = svc.PickEndpoint();
				using var client = _http.CreateClient();
				client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
				client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
				client.Timeout = TimeSpan.FromSeconds(5);
				foreach (var t in LibraryCategories[cat].types)
				{
					var url = "/i1/assets/search?listedOnly=true&assetTypeId=" + t + "&take=" + take + (after > 0 ? "&after=" + after : "") +
						(string.IsNullOrWhiteSpace(keyword) ? "" : "&keyword=" + Uri.EscapeDataString(keyword.Trim()));
					using var doc = JsonDocument.Parse(await client.GetStringAsync(url));
					more |= doc.RootElement.GetProperty("more").GetBoolean();
					foreach (var a in doc.RootElement.GetProperty("data").EnumerateArray())
						rows.Add((a.GetProperty("id").GetInt64(), a.GetProperty("name").GetString() ?? "", a.GetProperty("assetTypeId").GetInt32(), a.GetProperty("creatorId").GetInt64()));
				}
			}
		}
		catch { }
		var hidden = await Services.GiftStore.HiddenAsync(_db); // next version of an unopened gift
		rows = rows.Where(r => !hidden.Contains(r.id)).OrderByDescending(r => r.id).Take(take).ToList();
		var names = new Dictionary<long, string>();
		foreach (var cid in rows.Select(r => r.creator).Distinct())
		{
			try { names[cid] = (await _users.GetByIdAsync(cid))?.Name ?? ""; } catch { names[cid] = ""; }
		}
		return Ok(new
		{
			category = cat,
			categoryName = LibraryCategories[cat].name,
			categories = LibraryCategories.Select(kv => new { id = kv.Key, name = kv.Value.name }),
			nextPageCursor = more && rows.Count > 0 ? rows.Last().id.ToString() : null,
			data = rows.Select(r => new { id = r.id, name = r.name, assetTypeId = r.type, creatorTargetId = r.creator, creatorName = names[r.creator] })
		});
	}

	private async Task<JsonDocument?> InternalGetAsync(string service, string path)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
			client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
			client.Timeout = TimeSpan.FromSeconds(5);
			using var res = await client.GetAsync(path);
			if (!res.IsSuccessStatusCode) return null;
			return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		}
		catch { return null; }
	}

	// library assets with no listing (imports, models) still get an item page, off sale
	private async Task<Database.Models.CatalogItem?> LibraryOnlyAsync(long assetId)
	{
		if ((await Services.GiftStore.HiddenAsync(_db)).Contains(assetId)) return null; // next version of an unopened gift
		using var doc = await InternalGetAsync("assetdelivery", "/i1/assets/" + assetId);
		if (doc == null) return null;
		var a = doc.RootElement;
		var t = a.GetProperty("assetTypeId").GetInt32();
		if (t == 1) return null; // raw images had no page
		var created = a.TryGetProperty("created", out var c) && c.ValueKind == JsonValueKind.String ? c.GetDateTime() : DateTime.UtcNow;
		var updated = a.TryGetProperty("updated", out var u) && u.ValueKind == JsonValueKind.String ? u.GetDateTime() : created;
		return new Database.Models.CatalogItem
		{
			AssetId = assetId, Name = a.GetProperty("name").GetString() ?? "", AssetTypeId = t,
			CreatorId = a.GetProperty("creatorId").GetInt64(), CreatorType = a.GetProperty("creatorType").GetInt32(),
			Genres = "All", Created = created, Updated = updated
		};
	}

	private async Task<string> CreatorNameAsync(long id, int type)
	{
		if (type == 2)
		{
			using var g = await InternalGetAsync("groups", "/v1/groups/" + id);
			return g != null && g.RootElement.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
		}
		try { return (await _users.GetByIdAsync(id))?.Name ?? ""; } catch { return ""; }
	}

	private async Task<List<long>> ListedAsync()
	{
		try
		{
			using var client = await EconomyAsync();
			if (client == null) return new();
			using var doc = JsonDocument.Parse(await client.GetStringAsync("/i1/listed-assets"));
			return doc.RootElement.GetProperty("data").EnumerateArray().Select(x => x.GetInt64()).ToList();
		}
		catch { return new(); }
	}

	// cheapest resale listing per limited, from economy
	private async Task<Dictionary<long, long>> LowestAsync(IEnumerable<Database.Models.CatalogItem> rows)
	{
		var ids = rows.Where(r => r.IsLimited || r.IsLimitedUnique).Select(r => r.AssetId).ToList();
		var map = new Dictionary<long, long>();
		if (ids.Count == 0) return map;
		try
		{
			var svc = await _resolver.GetServiceAsync("economy");
			if (svc == null || !svc.Endpoints.Any()) return map;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
			client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
			client.Timeout = TimeSpan.FromSeconds(5);
			using var doc = JsonDocument.Parse(await client.GetStringAsync("/i1/lowest-prices?assetIds=" + string.Join(",", ids)));
			foreach (var r in doc.RootElement.GetProperty("data").EnumerateArray())
				map[r.GetProperty("assetId").GetInt64()] = r.GetProperty("price").GetInt64();
		}
		catch { }
		return map;
	}

	private static readonly int[] AccessoryTypes = { 8, 41, 42, 43, 44, 45, 46, 47 };
	private static readonly int[] ClothingTypes = { 2, 11, 12 };
	private static readonly int[] BodyTypes = { 17, 18, 27, 28, 29, 30, 31 };
	private static readonly int[] AnimationTypes = { 48, 50, 51, 52, 53, 54, 55, 61 };

	// subcategory id -> asset types, ids from 2021 /v1/subcategories
	private static readonly Dictionary<int, int[]> SubTypes = new()
	{
		{ 3, ClothingTypes }, { 4, BodyTypes }, { 5, new[] { 19 } },
		{ 9, new[] { 8 } }, { 10, new[] { 18 } }, { 12, new[] { 11 } }, { 13, new[] { 2 } },
		{ 14, new[] { 12 } }, { 15, new[] { 17 } }, { 19, AccessoryTypes },
		{ 20, new[] { 41 } }, { 21, new[] { 42 } }, { 22, new[] { 43 } }, { 23, new[] { 44 } },
		{ 24, new[] { 45 } }, { 25, new[] { 46 } }, { 26, new[] { 47 } },
		{ 27, AnimationTypes }, { 39, new[] { 61 } }, { 40, AccessoryTypes },
		{ 37, Array.Empty<int>() }, { 38, Array.Empty<int>() }, // bundles only, see BundleTypesFor
	};

	// genre filter ids from the 2021 menu, items store genre names
	private static readonly Dictionary<int, string> GenreNames = new()
	{
		{ 13, "Building" }, { 5, "Horror" }, { 1, "Town and City" }, { 11, "Military" }, { 9, "Comedy" }, { 2, "Medieval" },
		{ 7, "Adventure" }, { 3, "Sci-Fi" }, { 6, "Naval" }, { 14, "FPS" }, { 15, "RPG" }, { 8, "Sports" }, { 4, "Fighting" }, { 10, "Western" }
	};

	// category id -> asset types when no subcategory narrows it
	private static readonly Dictionary<int, int[]> CatTypes = new()
	{
		{ 2, AccessoryTypes.Concat(new[] { 18, 19 }).ToArray() },
		{ 3, ClothingTypes }, { 4, BodyTypes }, { 5, new[] { 19 } },
		{ 11, AccessoryTypes }, { 12, AnimationTypes }, { 13, AccessoryTypes },
	};

	private static readonly int[] AllTypes = AccessoryTypes.Concat(ClothingTypes).Concat(BodyTypes)
		.Concat(AnimationTypes).Concat(new[] { 19, 32 }).Distinct().ToArray();

	private static string TypeName(int t) => t switch
	{
		2 => "TShirt", 8 => "Hat", 11 => "Shirt", 12 => "Pants", 17 => "Head", 18 => "Face", 19 => "Gear",
		27 => "Torso", 28 => "RightArm", 29 => "LeftArm", 30 => "LeftLeg", 31 => "RightLeg", 32 => "Package",
		41 => "HairAccessory", 42 => "FaceAccessory", 43 => "NeckAccessory", 44 => "ShoulderAccessory",
		45 => "FrontAccessory", 46 => "BackAccessory", 47 => "WaistAccessory",
		48 => "ClimbAnimation", 50 => "FallAnimation", 51 => "IdleAnimation", 52 => "JumpAnimation",
		53 => "RunAnimation", 54 => "SwimAnimation", 55 => "WalkAnimation", 61 => "EmoteAnimation",
		_ => "Asset"
	};

	// which bundle types a category/subcategory shows next to its assets (2021: body bundles under body parts, packs under animations)
	private static string[]? BundleTypesFor(int cat, int? sub) => (sub ?? 0) switch
	{
		37 => new[] { "BodyParts" },
		38 => new[] { "AnimationPack" },
		27 => new[] { "AnimationPack" },
		0 => cat switch
		{
			1 => new[] { "BodyParts", "AnimationPack" },
			4 => new[] { "BodyParts" },
			12 => new[] { "AnimationPack" },
			_ => null
		},
		_ => null
	};

	/// <summary>
	/// Searches the avatar shop. Returns ids only, details come from /v1/catalog/items/details.
	/// </summary>
	[HttpGet("/v1/search/items")]
	public async Task<IActionResult> Search(
		[FromQuery] int? category, [FromQuery] int? subcategory, [FromQuery] string? keyword,
		[FromQuery] int? sortType, [FromQuery] int? sortAggregation, [FromQuery] long? creatorTargetId,
		[FromQuery(Name = "CreatorID")] long? creatorId, [FromQuery] string? creatorName, [FromQuery] string? creatorType,
		[FromQuery] int? currencyType, [FromQuery] int? pxMin, [FromQuery] int? pxMax,
		[FromQuery] bool? includeNotForSale, [FromQuery] string? genres, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		var take = Math.Clamp(limit ?? 30, 1, 120);
		var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0; // cursor is an offset
		var q = _db.Items.AsQueryable();

		var cat = category ?? 1;
		int[]? types = null;
		if (cat == 5) types = new[] { 19 }; // under gear the subcategory is a gear genre, not a type
		else if (subcategory != null && subcategory.Value != 0 && SubTypes.TryGetValue(subcategory.Value, out var st)) types = st;
		else if (CatTypes.TryGetValue(cat, out var ct)) types = ct;
		else if (cat == 0 || cat == 1) types = AllTypes;
		if (types != null) q = q.Where(x => types.Contains(x.AssetTypeId));
		if (cat == 0) q = q.Where(x => x.IsFeatured);
		if (cat == 2) q = q.Where(x => x.IsLimited || x.IsLimitedUnique);
		if (cat == 13) q = q.Where(x => x.CreatorId != 1); // ugc, not the house account
		if (cat == 14 || cat == 15) q = q.Where(x => false); // premium / recommended not stocked

		if (includeNotForSale != true)
		{
			// limiteds with resellers are buyable, 2021 listed them with the for sale items
			var listed = await ListedAsync();
			q = q.Where(x => (x.IsForSale && (x.Stock == null || x.Stock > 0)) || ((x.IsLimited || x.IsLimitedUnique) && listed.Contains(x.AssetId)));
		}

		var wanted = (genres ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
			.Select(g => int.TryParse(g, out var gi) && GenreNames.TryGetValue(gi, out var gn) ? gn : null).Where(g => g != null).ToList();
		if (wanted.Count > 0) q = q.Where(x => x.Genres.Contains("All") || wanted.Any(g => x.Genres.Contains(g!))); // "All" items fit every genre

		var kw = (keyword ?? "").Trim();
		if (kw.Length > 0) q = q.Where(x => x.Name.Contains(kw) || x.Description.Contains(kw));

		var creator = creatorTargetId ?? creatorId;
		if ((creator == null || creator == 0) && !string.IsNullOrWhiteSpace(creatorName))
		{
			InternalUser? u = null;
			try { u = await _users.GetByUsernameAsync(creatorName.Trim()); } catch { }
			creator = u?.Id ?? -1;
		}
		// CreatorType 2/Group for group stores, items store 1 user 2 group
		var groupCreator = creatorType == "2" || string.Equals(creatorType, "Group", StringComparison.OrdinalIgnoreCase);
		if (creator != null && creator != 0) q = q.Where(x => x.CreatorId == creator && (creatorType == null || x.CreatorType == (groupCreator ? 2 : 1)));

		// 3 custom range, 5 free, 1 robux only
		if (currencyType == 5) q = q.Where(x => x.PriceRobux == 0);
		else if (currencyType == 1) q = q.Where(x => x.PriceRobux > 0);
		if (currencyType == 3 || currencyType == 1)
		{
			if (pxMin != null) q = q.Where(x => x.PriceRobux >= pxMin.Value);
			if (pxMax != null) q = q.Where(x => x.PriceRobux <= pxMax.Value);
		}

		var since = sortAggregation switch { 1 => DateTime.UtcNow.AddDays(-1), 3 => DateTime.UtcNow.AddDays(-7), _ => DateTime.MinValue };

		var bundleTypes = cat == 5 ? null : BundleTypesFor(cat, subcategory);
		if (bundleTypes != null)
		{
			// bundles live in their own table, merge both lists in memory and page the result
			var bq = _db.Bundles.Where(b => bundleTypes.Contains(b.BundleType));
			if (includeNotForSale != true) bq = bq.Where(b => b.IsForSale);
			if (kw.Length > 0) bq = bq.Where(b => b.Name.Contains(kw) || b.Description.Contains(kw));
			if (creator != null && creator != 0) bq = bq.Where(b => b.CreatorId == creator && (creatorType == null || b.CreatorType == (groupCreator ? 1 : 0))); // bundles 0 user 1 group
			if (currencyType == 5) bq = bq.Where(b => b.PriceRobux == 0);
			else if (currencyType == 1) bq = bq.Where(b => b.PriceRobux > 0);
			if (currencyType == 3 || currencyType == 1)
			{
				if (pxMin != null) bq = bq.Where(b => b.PriceRobux >= pxMin.Value);
				if (pxMax != null) bq = bq.Where(b => b.PriceRobux <= pxMax.Value);
			}
			if (wanted.Count > 0) bq = bq.Where(b => false); // bundles carry no genres
			var assets = await q.Select(x => new { id = x.AssetId, featured = x.IsFeatured, x.Updated, x.Sales, price = x.PriceRobux }).ToListAsync();
			var bundles = await bq.Select(b => new { id = b.Id, b.Updated, price = b.PriceRobux, sales = _db.BundlePurchases.Count(p => p.BundleId == b.Id) }).ToListAsync();
			var favA = sortType == 1 ? await _db.Favorites.Where(f => f.TargetType == "Asset" && f.Created >= since).GroupBy(f => f.TargetId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n) : new();
			var favB = sortType == 1 ? await _db.Favorites.Where(f => f.TargetType == "Bundle" && f.Created >= since).GroupBy(f => f.TargetId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n) : new();
			var all = assets.Select(a => (type: "Asset", a.id, a.featured, a.Updated, sales: (long)a.Sales, a.price, fav: favA.GetValueOrDefault(a.id)))
				.Concat(bundles.Select(b => (type: "Bundle", b.id, featured: false, b.Updated, sales: (long)b.sales, b.price, fav: favB.GetValueOrDefault(b.id))));
			all = sortType switch
			{
				1 => all.OrderByDescending(x => x.fav).ThenByDescending(x => x.Updated),
				2 => all.OrderByDescending(x => x.sales).ThenByDescending(x => x.Updated),
				3 => all.OrderByDescending(x => x.Updated),
				4 => all.OrderBy(x => x.price).ThenByDescending(x => x.Updated),
				5 => all.OrderByDescending(x => x.price).ThenByDescending(x => x.Updated),
				_ => all.OrderByDescending(x => x.featured).ThenByDescending(x => x.Updated)
			};
			var page = all.Skip(skip).Take(take + 1).ToList();
			return Ok(new
			{
				keyword = kw.Length > 0 ? kw : null,
				elasticsearchDebugInfo = (object?)null,
				previousPageCursor = skip > 0 ? Math.Max(0, skip - take).ToString() : null,
				nextPageCursor = page.Count > take ? (skip + take).ToString() : null,
				data = page.Take(take).Select(x => new { id = x.id, itemType = x.type }).ToList()
			});
		}

		q = sortType switch
		{
			1 => q.OrderByDescending(x => _db.Favorites.Count(f => f.TargetType == "Asset" && f.TargetId == x.AssetId && f.Created >= since)).ThenByDescending(x => x.AssetId),
			2 => q.OrderByDescending(x => x.Sales).ThenByDescending(x => x.AssetId),
			3 => q.OrderByDescending(x => x.Updated),
			4 => q.OrderBy(x => x.PriceRobux).ThenByDescending(x => x.AssetId),
			5 => q.OrderByDescending(x => x.PriceRobux).ThenByDescending(x => x.AssetId),
			_ => q.OrderByDescending(x => x.IsFeatured).ThenByDescending(x => x.Updated) // relevance
		};

		var rows = await q.Skip(skip).Take(take + 1).Select(x => x.AssetId).ToListAsync();
		return Ok(new
		{
			keyword = kw.Length > 0 ? kw : null,
			elasticsearchDebugInfo = (object?)null,
			previousPageCursor = skip > 0 ? Math.Max(0, skip - take).ToString() : null,
			nextPageCursor = rows.Count > take ? (skip + take).ToString() : null,
			data = rows.Take(take).Select(id => new { id, itemType = "Asset" }).ToList()
		});
	}

	public class DetailsRequest
	{
		public List<JsonElement>? items { get; set; }
	}

	/// <summary>
	/// Item card details for search results. itemType is 1/"Asset" or 2/"Bundle".
	/// </summary>
	[HttpPost("/v1/catalog/items/details")]
	public async Task<IActionResult> Details([FromBody] DetailsRequest? body)
	{
		var order = new List<(bool bundle, long id)>();
		foreach (var e in body?.items ?? new())
		{
			if (!e.TryGetProperty("id", out var idv) || !idv.TryGetInt64(out var id)) continue;
			var isBundle = e.TryGetProperty("itemType", out var t) &&
				(t.ValueKind == JsonValueKind.Number ? t.GetInt32() == 2 : string.Equals(t.GetString(), "Bundle", StringComparison.OrdinalIgnoreCase));
			order.Add((isBundle, id));
		}
		if (order.Count > 120) return BadRequest(new { errors = new[] { new { code = 1, message = "Too many items in the request." } } });
		var ids = order.Where(o => !o.bundle).Select(o => o.id).ToList();
		var bids = order.Where(o => o.bundle).Select(o => o.id).ToList();

		var rows = await _db.Items.Where(x => ids.Contains(x.AssetId)).ToListAsync();
		var brows = await _db.Bundles.Where(x => bids.Contains(x.Id)).ToListAsync();
		var favs = await _db.Favorites.Where(f => f.TargetType == "Asset" && ids.Contains(f.TargetId))
			.GroupBy(f => f.TargetId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n);
		var bfavs = await _db.Favorites.Where(f => f.TargetType == "Bundle" && bids.Contains(f.TargetId))
			.GroupBy(f => f.TargetId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n);
		var bsales = await _db.BundlePurchases.Where(p => bids.Contains(p.BundleId))
			.GroupBy(p => p.BundleId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n);
		var names = new Dictionary<(long, int), string>();
		foreach (var (cid, ct) in rows.Select(r => (r.CreatorId, r.CreatorType)).Concat(brows.Select(r => (r.CreatorId, r.CreatorType == 1 ? 2 : 1))).Distinct())
			names[(cid, ct)] = await CreatorNameAsync(cid, ct);
		var byId = rows.ToDictionary(r => r.AssetId);
		var bById = brows.ToDictionary(r => r.Id);
		var lowest = await LowestAsync(rows);
		var data = new List<object>();
		foreach (var (bundle, id) in order)
		{
			if (!bundle && byId.TryGetValue(id, out var x))
				data.Add(Row(x, names.GetValueOrDefault((x.CreatorId, x.CreatorType), ""), favs.GetValueOrDefault(id), lowest.TryGetValue(id, out var lp) ? lp : null));
			else if (bundle && bById.TryGetValue(id, out var bb))
				data.Add(BundleCard(bb, names.GetValueOrDefault((bb.CreatorId, bb.CreatorType == 1 ? 2 : 1), ""), bfavs.GetValueOrDefault(id), bsales.GetValueOrDefault(id)));
		}
		return Ok(new { data });
	}

	// 2021 catalog card for a bundle, bundleType 1 body parts / 2 animation pack. bundle CreatorType is 1 for groups
	internal static object BundleCard(Database.Models.Bundle b, string creatorName, int favoriteCount, int sales) => new
	{
		id = b.Id,
		itemType = "Bundle",
		bundleType = b.BundleType == "AnimationPack" ? 2 : 1,
		name = b.Name,
		description = b.Description,
		productId = b.Id,
		genres = new[] { "All" },
		itemStatus = b.Created > DateTime.UtcNow.AddDays(-7) ? new[] { "New" } : Array.Empty<string>(),
		itemRestrictions = Array.Empty<string>(),
		creatorHasVerifiedBadge = false,
		creatorType = b.CreatorType == 1 ? "Group" : "User",
		creatorTargetId = b.CreatorId,
		creatorName,
		price = b.IsForSale ? b.PriceRobux : (int?)null,
		lowestPrice = (long?)null,
		priceStatus = !b.IsForSale ? "Off Sale" : b.PriceRobux == 0 ? "Free" : null,
		purchaseCount = sales,
		favoriteCount
	};

	internal static object Row(Database.Models.CatalogItem x, string creatorName, int favoriteCount, long? lowestPrice = null)
	{
		var soldOut = x.Stock != null && x.Stock <= 0;
		var restrictions = new List<string>();
		if (x.IsLimitedUnique) restrictions.Add("LimitedUnique");
		else if (x.IsLimited) restrictions.Add("Limited");
		var status = new List<string>();
		if (x.Created > DateTime.UtcNow.AddDays(-7)) status.Add("New");
		var limited = x.IsLimited || x.IsLimitedUnique;
		if (!limited) lowestPrice = null;
		// 2021: limiteds show the cheapest reseller, "No Resellers" only when nobody sells and the creator doesnt either
		string? priceStatus = !x.IsForSale || soldOut ? (limited ? (lowestPrice != null ? null : "No Resellers") : "Off Sale")
			: x.PriceRobux == 0 && lowestPrice == null ? "Free" : null;
		return new
		{
			id = x.AssetId,
			itemType = "Asset",
			assetType = x.AssetTypeId,
			name = x.Name,
			description = x.Description,
			productId = x.AssetId,
			genres = x.Genres.Split(',', StringSplitOptions.RemoveEmptyEntries),
			itemStatus = status,
			itemRestrictions = restrictions,
			creatorHasVerifiedBadge = false,
			creatorType = x.CreatorType == 2 ? "Group" : "User",
			creatorTargetId = x.CreatorId,
			creatorName,
			price = x.IsForSale && !soldOut ? x.PriceRobux : (int?)null,
			lowestPrice,
			priceStatus,
			unitsAvailableForConsumption = x.IsLimitedUnique ? x.Stock : null,
			purchaseCount = x.Sales,
			favoriteCount,
			offSaleDeadline = x.OffSaleDeadline
		};
	}

	private static string? _nav;

	/// <summary>
	/// Avatar shop sidebar, the jan 2021 response with english names (Data/navigation-menu-items.json).
	/// </summary>
	[HttpGet("/v1/search/navigation-menu-items")]
	public IActionResult Navigation([FromServices] IWebHostEnvironment env)
	{
		_nav ??= System.IO.File.ReadAllText(Path.Combine(env.ContentRootPath, "Data", "navigation-menu-items.json"));
		return Content(_nav, "application/json");
	}

	/// <summary>
	/// Avatar shop page flags, values from 2021.
	/// </summary>
	[HttpGet("/v1/catalog/metadata")]
	public IActionResult Metadata() => Ok(new
	{
		numberOfCatalogItemsToDisplayOnSplash = 25,
		numberOfCatalogItemsToDisplayOnSplashOnPhone = 15,
		isCatalogSortsFromApiEnabled = false,
		is3dInEachItemCardAbTestingEnabled = false,
		is3dInEachItemCardEnabled = false,
		timeoutOn3dThumbnailRequestInMs = 0,
		isPremiumPriceOnItemTilesEnabled = false,
		isPremiumIconOnItemTilesEnabled = true,
		isPremiumSortEnabled = true
	});

	/// <summary>
	/// Single item for the item page, includes owner state when logged in.
	/// </summary>
	[HttpGet("/v1/catalog/items/{assetId}/details")]
	public async Task<IActionResult> Item(long assetId)
	{
		var x = await _db.Items.FindAsync(assetId) ?? await LibraryOnlyAsync(assetId);
		if (x == null) return NotFound(new { errors = new[] { new { code = 0, message = "The item is invalid." } } });
		var name = await CreatorNameAsync(x.CreatorId, x.CreatorType);
		var favs = await _db.Favorites.CountAsync(f => f.TargetType == "Asset" && f.TargetId == assetId);
		var lowest = await LowestAsync(new[] { x });
		var row = Row(x, name, favs, lowest.TryGetValue(x.AssetId, out var lp) ? lp : null);
		// item page also shows dates, card details never had them
		return Ok(new { item = row, created = x.Created, updated = x.Updated, isLimited = x.IsLimited, isLimitedUnique = x.IsLimitedUnique, stock = x.Stock });
	}
}
