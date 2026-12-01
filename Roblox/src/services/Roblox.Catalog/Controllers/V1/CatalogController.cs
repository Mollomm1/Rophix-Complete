using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Catalog.Database;
using Roblox.ServiceDiscovery;
using Roblox.Users.Client;
using System.Text;
using System.Text.Json;

namespace Roblox.Catalog.Controllers;

[ApiController]
public class CatalogController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly UsersClient _users;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public CatalogController(AppDbContext db, AuthClient auth, UsersClient users, IServiceResolver resolver,
		IHttpClientFactory http, IConfiguration config)
	{
		_db = db;
		_auth = auth;
		_users = users;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	private static IActionResult Missing() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "The item is invalid." } } }) { StatusCode = 404 };

	private static string Stamp(DateTime d) => d.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
	private static int Take(int? limit) => limit switch { 10 or 25 or 50 or 100 => limit.Value, _ => 10 };

	private async Task<long?> MeAsync()
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]); // check session
		return check?.UserId;
	}

	// talks to owning services, never their databases
	private async Task<JsonDocument?> CallAsync(string service, string method, string path, object? body = null)
	{
		Service? svc;
		try { svc = await _resolver.GetServiceAsync(service); }
		catch { return null; }
		if (svc == null || !svc.Endpoints.Any()) return null;
		var ep = svc.PickEndpoint();
		using var client = _http.CreateClient();
		client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
		client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
		using var req = new HttpRequestMessage(new HttpMethod(method), path);
		if (body != null)
			req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
		using var res = await client.SendAsync(req);
		if (!res.IsSuccessStatusCode) return null;
		return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
	}

	private async Task<string> NameAsync(long userId)
	{
		try
		{
			var u = await _users.GetByIdAsync(userId);
			if (u != null) return u.Name;
		}
		catch { }
		return "";
	}

	private static long L(object? v) => v == null ? 0 : Convert.ToInt64(v);
	private static string S(object? v) => v?.ToString() ?? "";

	private static readonly Dictionary<string, int> SearchCats = new(StringComparer.OrdinalIgnoreCase)
	{
		{ "Hats", 8 }, { "Faces", 18 }, { "Gear", 19 }, { "Shirts", 11 }, { "TShirts", 2 },
		{ "Pants", 12 }, { "Decals", 13 }, { "Models", 10 }, { "Audio", 3 }, { "Packages", 32 },
		{ "Animations", 24 }, { "Heads", 17 }, { "Meshes", 4 }, { "Plugins", 38 },
	};

	private static readonly Dictionary<int, string> SearchTypeNames = new()
	{
		{ 1, "Image" }, { 2, "TShirt" }, { 3, "Audio" }, { 4, "Mesh" }, { 5, "Lua" },
		{ 8, "Hat" }, { 9, "Place" }, { 10, "Model" }, { 11, "Shirt" }, { 12, "Pants" },
		{ 13, "Decal" }, { 17, "Head" }, { 18, "Face" }, { 19, "Gear" }, { 21, "Badge" },
		{ 24, "Animation" }, { 27, "Torso" }, { 32, "Package" }, { 34, "GamePass" },
	};

	public class SearchItem
	{
		public long id { get; set; }
		public string? itemType { get; set; }
	}

	public class SearchBody
	{
		public string? keyword { get; set; }
		public string? category { get; set; }
		public int? limit { get; set; }
		public string? cursor { get; set; }
		public string? sortType { get; set; }
		public string? sortAggregation { get; set; }
		public long? creatorTargetId { get; set; }
		public string? creatorName { get; set; }
		public int? minPrice { get; set; }
		public int? maxPrice { get; set; }
	}

	private async Task<object> SearchRowAsync(JsonElement a)
	{
		var creatorId = G(a, "creatorId");
		var typeId = (int)G(a, "assetTypeId");
		return new
		{
			id = G(a, "id"),
			itemType = "Asset",
			assetType = typeId,
			name = GS(a, "name"),
			description = "",
			productId = G(a, "id"),
			genres = Array.Empty<string>(),
			itemStatus = Array.Empty<string>(),
			itemRestrictions = Array.Empty<string>(),
			creatorHasVerifiedBadge = false,
			creatorType = "User",
			creatorTargetId = creatorId,
			creatorName = await NameAsync(creatorId),
			price = 0,
			lowestPrice = (int?)null,
			priceStatus = "",
			unitsAvailableForConsumption = (int?)null,
			purchaseCount = 0,
			favoriteCount = await _db.Favorites.CountAsync(x => x.TargetType == "Asset" && x.TargetId == G(a, "id"))
		};
	}

	private static long G(JsonElement e, string name) =>
		e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

	private static string GS(JsonElement e, string name) =>
		e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

	private async Task<bool> OwnsAsync(long? userId, long assetId)
	{
		if (userId == null) return false;
		using var doc = await CallAsync("inventory", "GET",
			"/i1/ownerships/check?userId=" + userId.Value + "&assetId=" + assetId);
		return doc != null && doc.RootElement.TryGetProperty("owns", out var v) && v.ValueKind == JsonValueKind.True;
	}

	private async Task GrantAsync(long userId, long assetId, int assetTypeId, string name)
	{
		await CallAsync("inventory", "POST", "/i1/ownerships",
			new { userId, assetId, assetTypeId, name, once = true }); // grant item, no second copy of parts already owned
	}

	private async Task<object> BundleRowAsync(Database.Models.Bundle b, long? me)
	{
		var items = await _db.BundleItems.Where(x => x.BundleId == b.Id).ToListAsync();
		var rows = new List<object>();
		foreach (var i in items)
			rows.Add(new
			{
				owned = i.Type == "Asset" && await OwnsAsync(me, i.AssetId),
				id = i.AssetId,
				name = i.Name,
				type = i.Type,
				assetType = i.AssetTypeId // newer api field, the bundle page labels items with it
			});
		string creatorName = "";
		if (b.CreatorType != 1) { try { creatorName = (await _users.GetByIdAsync(b.CreatorId))?.Name ?? ""; } catch { } }
		return new
		{
			id = b.Id,
			name = b.Name,
			description = b.Description,
			bundleType = b.BundleType,
			items = rows,
			creator = new
			{
				id = b.CreatorId,
				name = creatorName,
				type = b.CreatorType == 1 ? "Group" : "User"
			},
			product = new
			{
				id = b.Id,
				type = "Bundle",
				isPublicDomain = false,
				isForSale = b.IsForSale,
				priceInRobux = b.PriceRobux,
				isFree = b.PriceRobux == 0,
				noPriceText = (string?)null,
				premiumPricing = (object?)null
			}
		};
	}

	/// <summary>
	/// Gets bundle details.
	/// </summary>
	[HttpGet("/v1/bundles/{bundleId}/details")]
	public async Task<IActionResult> Details(long bundleId)
	{
		var b = await _db.Bundles.FindAsync(bundleId);
		if (b == null) return Missing();
		return Ok(await BundleRowAsync(b, await MeAsync()));
	}

	/// <summary>
	/// Gets many bundle details.
	/// </summary>
	[HttpGet("/v1/bundles/details")]
	public async Task<IActionResult> DetailsMany([FromQuery] string? bundleIds)
	{
		var me = await MeAsync();
		var ids = (bundleIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
			.Select(s => long.TryParse(s.Trim(), out var t) ? t : -1).Where(t => t > 0).ToList();
		var data = new List<object>();
		foreach (var id in ids)
		{
			var b = await _db.Bundles.FindAsync(id);
			if (b != null) data.Add(await BundleRowAsync(b, me));
		}
		return Ok(new { data });
	}

	/// <summary>
	/// Gets recommendations.
	/// </summary>
	[HttpGet("/v1/bundles/{bundleId}/recommendations")]
	public async Task<IActionResult> Recommendations(long bundleId, [FromQuery] int? numItems)
	{
		var me = await MeAsync();
		var b = await _db.Bundles.FindAsync(bundleId);
		if (b == null) return Missing();
		var take = Math.Clamp(numItems ?? 6, 1, 20);
		var rows = await _db.Bundles.Where(x => x.Id != bundleId && x.BundleType == b.BundleType)
			.OrderByDescending(x => x.Id).Take(take).ToListAsync();
		var data = new List<object>();
		foreach (var r in rows) data.Add(await BundleRowAsync(r, me));
		return Ok(new { data });
	}

	/// <summary>
	/// Gets bundles holding an asset.
	/// </summary>
	[HttpGet("/v1/assets/{assetId}/bundles")]
	public async Task<IActionResult> AssetBundles(long assetId,
		[FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
	{
		var me = await MeAsync();
		var take = Take(limit);
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var ids = _db.BundleItems.Where(x => x.AssetId == assetId && (after == 0 || x.BundleId < after))
			.OrderByDescending(x => x.BundleId).Take(take + 1).Select(x => x.BundleId).ToList();
		var page = ids.Take(take).ToList();
		var data = new List<object>();
		foreach (var id in page)
		{
			var b = await _db.Bundles.FindAsync(id);
			if (b != null) data.Add(await BundleRowAsync(b, me));
		}
		return Ok(new
		{
			previousPageCursor = (string?)null,
			nextPageCursor = ids.Count > take ? page.Last().ToString() : null,
			data
		});
	}

	/// <summary>
	/// Gets owned bundles.
	/// </summary>
	[HttpGet("/v1/users/{userId}/bundles")]
	public async Task<IActionResult> Owned(long userId,
		[FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
	{
		var take = Take(limit);
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var rows = await _db.BundlePurchases
			.Where(x => x.UserId == userId && (after == 0 || x.Id < after))
			.OrderByDescending(x => x.Id).Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var data = new List<object>();
		foreach (var p in page)
		{
			var b = await _db.Bundles.FindAsync(p.BundleId);
			if (b == null) continue;
			data.Add(new
			{
				id = b.Id,
				name = b.Name,
				bundleType = b.BundleType,
				creator = new
				{
					id = b.CreatorId,
					name = "",
					type = b.CreatorType == 1 ? "Group" : "User"
				}
			});
		}
		return Ok(new
		{
			previousPageCursor = (string?)null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data
		});
	}

	/// <summary>
	/// Gets owned bundles of a type.
	/// </summary>
	[HttpGet("/v1/users/{userId}/bundles/{bundleType}")]
	public async Task<IActionResult> OwnedByType(long userId, string bundleType,
		[FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
	{
		var take = Take(limit);
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var rows = await _db.BundlePurchases
			.Where(x => x.UserId == userId && (after == 0 || x.Id < after))
			.OrderByDescending(x => x.Id).Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var data = new List<object>();
		foreach (var p in page)
		{
			var b = await _db.Bundles.FindAsync(p.BundleId);
			if (b == null || !string.Equals(b.BundleType, bundleType, StringComparison.OrdinalIgnoreCase)) continue;
			data.Add(new
			{
				id = b.Id,
				name = b.Name,
				bundleType = b.BundleType,
				creator = new
				{
					id = b.CreatorId,
					name = "",
					type = b.CreatorType == 1 ? "Group" : "User"
				}
			});
		}
		return Ok(new
		{
			previousPageCursor = (string?)null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data
		});
	}

	/// <summary>
	/// Buys and unpacks a bundle.
	/// </summary>
	[HttpPost("/v1/bundles/{bundleId}/unpack")]
	public async Task<IActionResult> Unpack(long bundleId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var (reason, _) = await BuyBundleAsync(me.Value, bundleId, null, null, null);
		return reason switch
		{
			"Success" or "AlreadyOwned" => Ok(new { }),
			"InsufficientFunds" => BadRequest(new { errors = new[] { new { code = 0, message = "Insufficient funds." } } }),
			_ => Missing()
		};
	}

	// charge, grant the parts, record it. expectedPrice null = take the listed price (site unpack). affiliate: the owner of
	// the game it was bought in (economy works it out), who gets 10% when they didn't make it
	private async Task<(string reason, long price)> BuyBundleAsync(long me, long bundleId, long? expectedPrice, long? affiliateId, string? affiliateType)
	{
		var b = await _db.Bundles.FindAsync(bundleId);
		if (b == null) return ("InvalidProduct", 0);
		if (await _db.BundlePurchases.AnyAsync(x => x.UserId == me && x.BundleId == bundleId)) return ("AlreadyOwned", b.PriceRobux);
		if (!b.IsForSale) return ("NotForSale", b.PriceRobux);
		if (expectedPrice != null && expectedPrice != b.PriceRobux) return ("PriceChanged", b.PriceRobux);
		// claim the purchase row before charging, in one locked statement, so parallel buys of the same bundle can't
		// both pass the owned check and charge twice. Released again if the charge fails.
		var now = DateTime.UtcNow;
		var claimed = await _db.Database.ExecuteSqlInterpolatedAsync($@"
INSERT INTO BundlePurchases (UserId, BundleId, Created)
SELECT {me}, {bundleId}, {now}
WHERE NOT EXISTS (SELECT 1 FROM BundlePurchases WITH (UPDLOCK, HOLDLOCK) WHERE UserId = {me} AND BundleId = {bundleId})");
		if (claimed == 0) return ("AlreadyOwned", b.PriceRobux);
		if (b.PriceRobux > 0)
		{
			async Task<(string, long)> Release(string reason)
			{
				await _db.BundlePurchases.Where(x => x.UserId == me && x.BundleId == bundleId && x.Created == now).ExecuteDeleteAsync();
				return (reason, b.PriceRobux);
			}
			using var bal = await CallAsync("economy", "GET", "/i1/balances/" + me);
			if (bal == null || G(bal.RootElement, "robux") < b.PriceRobux) return await Release("InsufficientFunds");
			using var chg = await CallAsync("economy", "POST", "/i1/balances/" + me + "/deduct",
				new { amount = b.PriceRobux, itemId = b.Id, itemName = b.Name, itemType = "Bundle",
					sellerId = b.CreatorId, sellerType = b.CreatorType == 1 ? "Group" : "User", affiliateId, affiliateType }); // charge buyer, pay creator
			if (chg == null) return await Release("InsufficientFunds");
		}
		var items = await _db.BundleItems.Where(x => x.BundleId == bundleId).ToListAsync();
		foreach (var i in items.Where(x => x.Type == "Asset")) await GrantAsync(me, i.AssetId, i.AssetTypeId, i.Name); // the UserOutfit id is not an asset
		return ("Success", b.PriceRobux);
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) && string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	/// <summary>
	/// Can this user buy the bundle (economy's /v1/products/{id}?showPurchasable for the app's bundle prompt).
	/// </summary>
	[HttpGet("/i1/bundles/{bundleId}/purchasable")]
	public async Task<IActionResult> BundlePurchasable(long bundleId, [FromQuery] long userId)
	{
		if (!KeyOk()) return StatusCode(403);
		var b = await _db.Bundles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == bundleId);
		if (b == null) return Missing();
		var reason = await _db.BundlePurchases.AnyAsync(x => x.UserId == userId && x.BundleId == bundleId) ? "AlreadyOwned"
			: !b.IsForSale ? "NotForSale" : null;
		return Ok(new { productId = b.Id, name = b.Name, price = b.PriceRobux, purchasable = reason == null, reason, creatorId = b.CreatorId, creatorType = b.CreatorType == 1 ? "Group" : "User" });
	}

	/// <summary>
	/// Bundle bought through economy (in game / app purchase prompt).
	/// </summary>
	[HttpPost("/i1/bundles/{bundleId}/purchase")]
	public async Task<IActionResult> BundlePurchase(long bundleId, [FromQuery] long userId, [FromQuery] long expectedPrice,
		[FromQuery] long? affiliateId, [FromQuery] string? affiliateType)
	{
		if (!KeyOk()) return StatusCode(403);
		var (reason, price) = await BuyBundleAsync(userId, bundleId, expectedPrice, affiliateId, affiliateType);
		if (reason == "InvalidProduct") return Missing();
		var name = (await _db.Bundles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == bundleId))?.Name ?? "";
		return Ok(new { purchased = reason == "Success", reason, price, name });
	}

	/// <summary>
	/// Gets asset favorite count.
	/// </summary>
	[HttpGet("/v1/favorites/assets/{assetId}/count")]
	public async Task<IActionResult> AssetFavCount(long assetId) => Ok(new
	{
		assetId,
		count = await _db.Favorites.CountAsync(x => x.TargetType == "Asset" && x.TargetId == assetId)
	});

	/// <summary>
	/// A user's favorited assets of one type, newest first (2021 favorites page).
	/// </summary>
	[HttpGet("/v1/favorites/users/{userId}/favorites/{assetTypeId}/assets")]
	public async Task<IActionResult> UserFavorites(long userId, int assetTypeId, [FromQuery] int limit = 30, [FromQuery] string? cursor = null)
	{
		limit = Math.Clamp(limit, 1, 100);
		var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
		var rows = await (from f in _db.Favorites
			join i in _db.Items on f.TargetId equals i.AssetId
			where f.UserId == userId && f.TargetType == "Asset" && i.AssetTypeId == assetTypeId
			orderby f.Created descending
			select new { assetId = i.AssetId, name = i.Name, assetTypeId = i.AssetTypeId })
			.Skip(skip).Take(limit + 1).ToListAsync();
		return Ok(new
		{
			previousPageCursor = skip > 0 ? Math.Max(0, skip - limit).ToString() : null,
			nextPageCursor = rows.Count > limit ? (skip + limit).ToString() : null,
			data = rows.Take(limit)
		});
	}

	/// <summary>
	/// Gets bundle favorite count.
	/// </summary>
	[HttpGet("/v1/favorites/bundles/{bundleId}/count")]
	public async Task<IActionResult> BundleFavCount(long bundleId) => Ok(new
	{
		bundleId,
		count = await _db.Favorites.CountAsync(x => x.TargetType == "Bundle" && x.TargetId == bundleId)
	});

	/// <summary>
	/// Gets asset favorite state.
	/// </summary>
	[HttpGet("/v1/favorites/users/{userId}/assets/{assetId}/favorite")]
	public async Task<IActionResult> AssetFav(long userId, long assetId)
	{
		var f = await _db.Favorites.FirstOrDefaultAsync(x =>
			x.UserId == userId && x.TargetType == "Asset" && x.TargetId == assetId);
		if (f == null) return Content("null", "application/json"); // 2021: 200 null when not favorited (engine/app read it that way)
		return Ok(new { assetId, userId, created = Stamp(f.Created) });
	}

	/// <summary>
	/// Favorites an asset. Self only.
	/// </summary>
	[HttpPost("/v1/favorites/users/{userId}/assets/{assetId}/favorite")]
	public async Task<IActionResult> FavAsset(long userId, long assetId)
	{
		var me = await MeAsync();
		if (me == null || me.Value != userId) return Denied();
		if (!await _db.Favorites.AnyAsync(x => x.UserId == userId && x.TargetType == "Asset" && x.TargetId == assetId))
		{
			_db.Favorites.Add(new Database.Models.Favorite
			{ UserId = userId, TargetType = "Asset", TargetId = assetId, Created = DateTime.UtcNow });
			await _db.SaveChangesAsync();
		}
		return Ok(new { });
	}

	/// <summary>
	/// Unfavorites an asset. Self only.
	/// </summary>
	[HttpDelete("/v1/favorites/users/{userId}/assets/{assetId}/favorite")]
	public async Task<IActionResult> UnfavAsset(long userId, long assetId)
	{
		var me = await MeAsync();
		if (me == null || me.Value != userId) return Denied();
		var f = await _db.Favorites.FirstOrDefaultAsync(x =>
			x.UserId == userId && x.TargetType == "Asset" && x.TargetId == assetId);
		if (f != null)
		{
			_db.Favorites.Remove(f);
			await _db.SaveChangesAsync();
		}
		return Ok(new { });
	}

	/// <summary>
	/// Gets bundle favorite state.
	/// </summary>
	[HttpGet("/v1/favorites/users/{userId}/bundles/{bundleId}/favorite")]
	public async Task<IActionResult> BundleFav(long userId, long bundleId)
	{
		var f = await _db.Favorites.FirstOrDefaultAsync(x =>
			x.UserId == userId && x.TargetType == "Bundle" && x.TargetId == bundleId);
		if (f == null) return Content("null", "application/json");
		return Ok(new { bundleId, userId, created = Stamp(f.Created) });
	}

	/// <summary>
	/// Favorites a bundle. Self only.
	/// </summary>
	[HttpPost("/v1/favorites/users/{userId}/bundles/{bundleId}/favorite")]
	public async Task<IActionResult> FavBundle(long userId, long bundleId)
	{
		var me = await MeAsync();
		if (me == null || me.Value != userId) return Denied();
		if (!await _db.Favorites.AnyAsync(x => x.UserId == userId && x.TargetType == "Bundle" && x.TargetId == bundleId))
		{
			_db.Favorites.Add(new Database.Models.Favorite
			{ UserId = userId, TargetType = "Bundle", TargetId = bundleId, Created = DateTime.UtcNow });
			await _db.SaveChangesAsync();
		}
		return Ok(new { });
	}

	/// <summary>
	/// Unfavorites a bundle. Self only.
	/// </summary>
	[HttpDelete("/v1/favorites/users/{userId}/bundles/{bundleId}/favorite")]
	public async Task<IActionResult> UnfavBundle(long userId, long bundleId)
	{
		var me = await MeAsync();
		if (me == null || me.Value != userId) return Denied();
		var f = await _db.Favorites.FirstOrDefaultAsync(x =>
			x.UserId == userId && x.TargetType == "Bundle" && x.TargetId == bundleId);
		if (f != null)
		{
			_db.Favorites.Remove(f);
			await _db.SaveChangesAsync();
		}
		return Ok(new { });
	}

	// 2021 shapes, name -> id maps
	private static readonly Dictionary<string, int> Categories = new()
	{
		{ "Featured", 0 }, { "All", 1 }, { "Collectibles", 2 }, { "Clothing", 3 }, { "BodyParts", 4 }, { "Gear", 5 },
		{ "Models", 6 }, { "Plugins", 7 }, { "Decals", 8 }, { "Audio", 9 }, { "Meshes", 10 }, { "Accessories", 11 },
		{ "AvatarAnimations", 12 }, { "CommunityCreations", 13 }, { "Video", 14 }, { "Recommended", 15 }
	};

	private static readonly Dictionary<string, int> SubcategoryIds = new()
	{
		{ "Featured", 0 }, { "All", 1 }, { "Collectibles", 2 }, { "Clothing", 3 }, { "BodyParts", 4 }, { "Gear", 5 },
		{ "Models", 6 }, { "Plugins", 7 }, { "Decals", 8 }, { "Hats", 9 }, { "Faces", 10 }, { "Packages", 11 },
		{ "Shirts", 12 }, { "Tshirts", 13 }, { "Pants", 14 }, { "Heads", 15 }, { "Audio", 16 }, { "RobloxCreated", 17 },
		{ "Meshes", 18 }, { "Accessories", 19 }, { "HairAccessories", 20 }, { "FaceAccessories", 21 },
		{ "NeckAccessories", 22 }, { "ShoulderAccessories", 23 }, { "FrontAccessories", 24 }, { "BackAccessories", 25 },
		{ "WaistAccessories", 26 }, { "AvatarAnimations", 27 }, { "ClimbAnimations", 28 }, { "FallAnimations", 30 },
		{ "IdleAnimations", 31 }, { "JumpAnimations", 32 }, { "RunAnimations", 33 }, { "SwimAnimations", 34 },
		{ "WalkAnimations", 35 }, { "AnimationPackage", 36 }, { "Bundles", 37 }, { "AnimationBundles", 38 },
		{ "EmoteAnimations", 39 }, { "CommunityCreations", 40 }, { "Video", 41 }, { "Recommended", 51 }
	};

	// asset type id -> category / subcategory, what inventory uses to link back
	private static readonly Dictionary<string, int> AssetCategory = new()
	{
		{ "2", 3 }, { "8", 11 }, { "11", 3 }, { "12", 3 }, { "17", 4 }, { "18", 4 }, { "19", 5 }, { "41", 11 }, { "42", 11 },
		{ "43", 11 }, { "44", 11 }, { "45", 11 }, { "46", 11 }, { "47", 11 }, { "48", 12 }, { "50", 12 }, { "51", 12 },
		{ "52", 12 }, { "53", 12 }, { "54", 12 }, { "55", 12 }, { "61", 12 }
	};

	private static readonly Dictionary<string, int> AssetSubcategory = new()
	{
		{ "2", 13 }, { "8", 9 }, { "11", 12 }, { "12", 14 }, { "17", 15 }, { "18", 10 }, { "19", 5 }, { "41", 20 }, { "42", 21 },
		{ "43", 22 }, { "44", 23 }, { "45", 24 }, { "46", 25 }, { "47", 26 }, { "48", 28 }, { "50", 30 }, { "51", 31 },
		{ "52", 32 }, { "53", 33 }, { "54", 34 }, { "55", 35 }, { "61", 39 }
	};

	/// <summary>
	/// Lists Category Names and their Ids
	/// </summary>
	[HttpGet("/v1/categories")]
	public IActionResult GetCategories() => Ok(Categories);

	/// <summary>
	/// Lists Subcategory Names and their Ids
	/// </summary>
	[HttpGet("/v1/subcategories")]
	public IActionResult Subcategories() => Ok(SubcategoryIds);

	/// <summary>
	/// Lists a mapping for assets to category IDs
	/// </summary>
	[HttpGet("/v1/asset-to-category")]
	public IActionResult AssetToCategory() => Ok(AssetCategory);

	/// <summary>
	/// Lists a mapping for assets to subcategory IDs
	/// </summary>
	[HttpGet("/v1/asset-to-subcategory")]
	public IActionResult AssetToSubcategory() => Ok(AssetSubcategory);

	/// <summary>
	/// Gets store bundles. Empty until store stocking exists.
	/// </summary>
	[HttpGet("/v1/exclusive-items/{appStoreType}/bundles")]
	public IActionResult Exclusive(string appStoreType) => Ok(new { data = Array.Empty<object>() });

	/// <summary>
	/// Searches assets and bundles.
	/// </summary>
	[HttpPost("/v1/search/items")]
	public async Task<IActionResult> Search([FromBody] SearchBody? body)
	{
		body ??= new SearchBody();
		var take = Math.Clamp(body.limit ?? 28, 1, 120);
		var after = long.TryParse(body.cursor, out var c) ? c : 0;
		var kw = (body.keyword ?? "").Trim();
		var data = new List<object>();

		if (string.IsNullOrEmpty(body.category) || string.Equals(body.category, "All", StringComparison.OrdinalIgnoreCase))
		{
			using var found = await CallAsync("assetdelivery", "GET",
				"/i1/assets/search?keyword=" + Uri.EscapeDataString(kw) +
				"&after=" + after + "&take=" + (take + 1));
			var hidden = await Services.GiftStore.HiddenAsync(_db); // next version of an unopened gift
			var rows = found == null ? new List<JsonElement>() :
				found.RootElement.GetProperty("data").EnumerateArray().Where(x => !hidden.Contains(G(x, "id"))).ToList();
			foreach (var r in rows.Take(take)) data.Add(await SearchRowAsync(r));
			if (!string.IsNullOrEmpty(kw) || after == 0)
			{
				var bundles = await _db.Bundles
					.Where(x => (after == 0 || x.Id < after) && (string.IsNullOrEmpty(kw) || x.Name.Contains(kw)))
					.OrderByDescending(x => x.Id).Take(take).ToListAsync();
				foreach (var b in bundles)
					data.Add(new
					{
						id = b.Id,
						itemType = "Bundle",
						name = b.Name,
						description = b.Description,
						productId = b.Id,
						creatorType = b.CreatorType == 1 ? "Group" : "User",
						creatorTargetId = b.CreatorId,
						creatorName = "",
						price = b.PriceRobux,
						favoriteCount = await _db.Favorites.CountAsync(x => x.TargetType == "Bundle" && x.TargetId == b.Id)
					});
			}
			return Ok(new
			{
				previousPageCursor = (string?)null,
				nextPageCursor = rows.Count > take ? G(rows[take - 1], "id").ToString() : null,
				data
			});
		}

		if (!SearchCats.TryGetValue(body.category, out var typeId))
			return Ok(new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data });
		using var tfound = await CallAsync("assetdelivery", "GET",
			"/i1/assets/search?keyword=" + Uri.EscapeDataString(kw) +
			"&assetTypeId=" + typeId + "&after=" + after + "&take=" + (take + 1));
		var thidden = await Services.GiftStore.HiddenAsync(_db);
		var typed = tfound == null ? new List<JsonElement>() :
			tfound.RootElement.GetProperty("data").EnumerateArray().Where(x => !thidden.Contains(G(x, "id"))).ToList();
		foreach (var r in typed.Take(take)) data.Add(await SearchRowAsync(r));
		return Ok(new
		{
			previousPageCursor = (string?)null,
			nextPageCursor = typed.Count > take ? G(typed[take - 1], "id").ToString() : null,
			data
		});
	}

	/// <summary>
	/// Bulk item details.
	/// </summary>
	[HttpPost("/v1/search/items/details")]
	public async Task<IActionResult> SearchDetails([FromBody] List<SearchItem>? items)
	{
		var data = new List<object>();
		foreach (var it in items ?? new())
		{
			if (string.Equals(it.itemType, "Bundle", StringComparison.OrdinalIgnoreCase))
			{
				var b = await _db.Bundles.FindAsync(it.id);
				if (b == null) continue;
				data.Add(new
				{
					id = b.Id,
					itemType = "Bundle",
					name = b.Name,
					description = b.Description,
					productId = b.Id,
					creatorType = b.CreatorType == 1 ? "Group" : "User",
					creatorTargetId = b.CreatorId,
					creatorName = "",
					price = b.PriceRobux,
					favoriteCount = await _db.Favorites.CountAsync(x => x.TargetType == "Bundle" && x.TargetId == b.Id)
				});
				continue;
			}
			if ((await Services.GiftStore.HiddenAsync(_db)).Contains(it.id)) continue; // next version of an unopened gift
			using var info = await CallAsync("assetdelivery", "GET", "/i1/assets/" + it.id);
			if (info == null) continue;
			var a = info.RootElement;
			data.Add(await SearchRowAsync(a));
		}
		return Ok(new { data });
	}

	// 2021 CatalogCategory / CatalogSubcategory names, the lua app sends names, the site sends numbers
	private static readonly Dictionary<string, int> CatNames = new(StringComparer.OrdinalIgnoreCase)
	{
		{ "Featured", 0 }, { "All", 1 }, { "Collectibles", 2 }, { "Clothing", 3 }, { "BodyParts", 4 }, { "Gear", 5 },
		{ "Accessories", 11 }, { "AvatarAnimations", 12 }, { "CommunityCreations", 13 }, { "Premium", 14 }, { "Recommended", 15 },
	};

	private static readonly Dictionary<string, int> SubNames = new(StringComparer.OrdinalIgnoreCase)
	{
		{ "Featured", 0 }, { "All", 1 }, { "Collectibles", 2 }, { "Clothing", 3 }, { "BodyParts", 4 }, { "Gear", 5 },
		{ "Hats", 9 }, { "Faces", 10 }, { "Shirts", 12 }, { "TShirts", 13 }, { "Pants", 14 }, { "Heads", 15 },
		{ "Accessories", 19 }, { "HairAccessories", 20 }, { "FaceAccessories", 21 }, { "NeckAccessories", 22 },
		{ "ShoulderAccessories", 23 }, { "FrontAccessories", 24 }, { "BackAccessories", 25 }, { "WaistAccessories", 26 },
		{ "AvatarAnimations", 27 }, { "ClimbAnimations", 28 }, { "FallAnimations", 30 }, { "IdleAnimations", 31 },
		{ "JumpAnimations", 32 }, { "RunAnimations", 33 }, { "SwimAnimations", 34 }, { "WalkAnimations", 35 },
		{ "AnimationPackage", 36 }, { "Bundles", 37 }, { "AnimationBundles", 38 }, { "EmoteAnimations", 39 },
		{ "CommunityCreations", 40 }, { "Recommended", 51 },
	};

	// CatalogSortType / CatalogSortAggregation names
	private static readonly Dictionary<string, int> SortNames = new(StringComparer.OrdinalIgnoreCase)
	{
		{ "Relevance", 0 }, { "Favorited", 1 }, { "Sales", 2 }, { "Updated", 3 }, { "PriceLowToHigh", 4 }, { "PriceHighToLow", 5 },
	};

	private static readonly Dictionary<string, int> AggNames = new(StringComparer.OrdinalIgnoreCase)
	{
		{ "PastDay", 1 }, { "PastWeek", 3 }, { "PastMonth", 4 }, { "AllTime", 5 },
	};

	private static string? Num(string? v, Dictionary<string, int> names) =>
		string.IsNullOrEmpty(v) ? null : int.TryParse(v, out var n) ? n.ToString() : names.TryGetValue(v, out var m) ? m.ToString() : null;

	// runs the normal search, then expands the ids into full rows like POST details does
	private async Task<IActionResult> SearchWithDetailsAsync(string? category, string? subcategory)
	{
		var qs = new List<string>();
		foreach (var kv in Request.Query)
		{
			var k = kv.Key.StartsWith("model.", StringComparison.OrdinalIgnoreCase) ? kv.Key[6..] : kv.Key;
			if (k.Equals("category", StringComparison.OrdinalIgnoreCase) || k.Equals("subcategory", StringComparison.OrdinalIgnoreCase)
				|| k.Equals("categoryFilter", StringComparison.OrdinalIgnoreCase) || k.Equals("subcategoryFilter", StringComparison.OrdinalIgnoreCase)) continue;
			var v = kv.Value.ToString();
			if (k.Equals("sortType", StringComparison.OrdinalIgnoreCase)) v = Num(v, SortNames) ?? "0";
			else if (k.Equals("sortAggregation", StringComparison.OrdinalIgnoreCase)) v = Num(v, AggNames) ?? "5";
			qs.Add(Uri.EscapeDataString(k) + "=" + Uri.EscapeDataString(v));
		}
		var c = Num(category, CatNames);
		var sc = Num(subcategory, SubNames);
		if (c != null) qs.Add("category=" + c);
		if (sc != null) qs.Add("subcategory=" + sc);
		using var ids = await CallAsync("catalog", "GET", "/v1/search/items?" + string.Join("&", qs));
		if (ids == null) return BadRequest(new { errors = new[] { new { code = 0, message = "Invalid search." } } });
		var r = ids.RootElement;
		var items = r.GetProperty("data").EnumerateArray()
			.Select(x => new SearchItem { id = x.GetProperty("id").GetInt64(), itemType = x.GetProperty("itemType").GetString() }).ToList();
		var details = await SearchDetails(items) as OkObjectResult;
		var rows = details?.Value?.GetType().GetProperty("data")?.GetValue(details.Value);
		string? Cur(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
		return Ok(new
		{
			keyword = Cur("keyword"),
			previousPageCursor = Cur("previousPageCursor"),
			nextPageCursor = Cur("nextPageCursor"),
			data = rows
		});
	}

	/// <summary>
	/// Avatar shop search with full rows (lua app / mobile shop). category and subcategory take ids or names.
	/// </summary>
	[HttpGet("/v1/search/items/details")]
	public Task<IActionResult> SearchDetailsGet([FromQuery(Name = "category")] string? category, [FromQuery(Name = "subcategory")] string? subcategory) =>
		SearchWithDetailsAsync(category ?? Request.Query["Category"], subcategory ?? Request.Query["Subcategory"]);

	/// <summary>
	/// v2 of the same, model.categoryFilter instead of category.
	/// </summary>
	[HttpGet("/v2/search/items/details")]
	public Task<IActionResult> SearchDetailsV2() =>
		SearchWithDetailsAsync(Request.Query["model.categoryFilter"].FirstOrDefault() ?? Request.Query["categoryFilter"].FirstOrDefault(),
			Request.Query["model.subcategoryFilter"].FirstOrDefault() ?? Request.Query["subcategoryFilter"].FirstOrDefault());

	/// <summary>
	/// Items like this one (same asset type), shown under the item in the app shop.
	/// </summary>
	[HttpGet("/v1/recommendations/asset/{assetTypeId}")]
	public async Task<IActionResult> Recommendations(int assetTypeId, [FromQuery] long? contextAssetId, [FromQuery] int? numItems)
	{
		var n = Math.Clamp(numItems ?? 10, 1, 50);
		var rows = await _db.Items.AsNoTracking().Where(x => x.AssetTypeId == assetTypeId && x.IsForSale && x.AssetId != (contextAssetId ?? 0))
			.OrderByDescending(x => x.Sales).Take(n).ToListAsync();
		var data = new List<object>();
		foreach (var x in rows)
			data.Add(new
			{
				assetId = x.AssetId, name = x.Name, price = (long?)x.PriceRobux, premiumPrice = (long?)null,
				creator = new { creatorId = x.CreatorId, creatorType = x.CreatorType == 2 ? "Group" : "User", name = await NameAsync(x.CreatorId), creatorProfileLink = "" },
				product = new { id = x.AssetId, priceInRobux = (long?)x.PriceRobux, isForSale = true, isPublicDomain = x.PriceRobux == 0, isResellable = x.IsLimited || x.IsLimitedUnique, isLimited = x.IsLimited, isLimitedUnique = x.IsLimitedUnique, totalPrivateSales = 0, offsaleDeadline = (string?)null, noPriceText = (string?)null, isRebateEnabled = false }
			});
		return Ok(new { data });
	}
}
