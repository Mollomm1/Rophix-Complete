using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Inventory.Database;
using Roblox.Users.Client;

namespace Roblox.Inventory.Controllers;

[ApiController]
public class InventoryController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly UsersClient _users;
	private readonly Roblox.AccountSettings.Client.PrivacyClient _privacy;

	public InventoryController(AppDbContext db, AuthClient auth, UsersClient users, Roblox.AccountSettings.Client.PrivacyClient privacy)
	{
		_db = db;
		_auth = auth;
		_users = users;
		_privacy = privacy;
	}

	// owner's "who can see my inventory" setting, signed out viewers are user 0
	private async Task<bool> CanViewAsync(long userId) =>
		(await _privacy.CheckAsync("inventory", await MeAsync() ?? 0, userId)).allowed;

	private static IActionResult Hidden() => new ObjectResult(
		new { errors = new[] { new { code = 11, message = "You don't have permissions to view the specified user's inventory." } } }) { StatusCode = 403 };

	// pre-2021 asset types
	private static readonly Dictionary<string, int> AssetTypes = new(StringComparer.OrdinalIgnoreCase)
	{
		{ "Image", 1 }, { "TeeShirt", 2 }, { "TShirt", 2 }, { "Audio", 3 }, { "Mesh", 4 }, { "Lua", 5 },
		{ "Hat", 8 }, { "Hats", 8 }, { "Place", 9 }, { "Model", 10 }, { "Shirt", 11 }, { "Shirts", 11 },
		{ "Pants", 12 }, { "Decal", 13 }, { "Decals", 13 }, { "Head", 17 }, { "Heads", 17 },
		{ "Face", 18 }, { "Faces", 18 }, { "Gear", 19 }, { "Badge", 21 }, { "Animation", 24 },
		{ "Torso", 27 }, { "RightArm", 28 }, { "LeftArm", 29 }, { "LeftLeg", 30 }, { "RightLeg", 31 },
		{ "Package", 32 }, { "Packages", 32 }, { "GamePass", 34 }, { "Plugin", 38 }, { "MeshPart", 40 },
		{ "HairAccessory", 41 }, { "FaceAccessory", 42 }, { "NeckAccessory", 43 },
		{ "ShoulderAccessory", 44 }, { "FrontAccessory", 45 }, { "BackAccessory", 46 },
		{ "WaistAccessory", 47 }, { "ClimbAnimation", 48 }, { "DeathAnimation", 49 },
		{ "FallAnimation", 50 }, { "IdleAnimation", 51 }, { "JumpAnimation", 52 },
		{ "RunAnimation", 53 }, { "SwimAnimation", 54 }, { "WalkAnimation", 55 },
		{ "PoseAnimation", 56 }, { "EarAccessory", 57 }, { "EyeAccessory", 58 },
		{ "EmoteAnimation", 61 }, { "Video", 62 }, { "TShirtAccessory", 64 },
		{ "ShirtAccessory", 65 }, { "PantsAccessory", 66 }, { "JacketAccessory", 67 },
		{ "SweaterAccessory", 68 }, { "ShortsAccessory", 69 }, { "LeftShoeAccessory", 70 },
		{ "RightShoeAccessory", 71 }, { "DressSkirtAccessory", 72 }
	};

	private static readonly Dictionary<int, string> TypeNames = new()
	{
		{ 1, "Image" }, { 2, "TeeShirt" }, { 3, "Audio" }, { 4, "Mesh" }, { 5, "Lua" },
		{ 8, "Hat" }, { 9, "Place" }, { 10, "Model" }, { 11, "Shirt" }, { 12, "Pants" },
		{ 13, "Decal" }, { 17, "Head" }, { 18, "Face" }, { 19, "Gear" }, { 21, "Badge" },
		{ 24, "Animation" }, { 27, "Torso" }, { 28, "RightArm" }, { 29, "LeftArm" },
		{ 30, "LeftLeg" }, { 31, "RightLeg" }, { 32, "Package" }, { 34, "GamePass" },
		{ 38, "Plugin" }, { 40, "MeshPart" }, { 41, "HairAccessory" }, { 42, "FaceAccessory" },
		{ 43, "NeckAccessory" }, { 44, "ShoulderAccessory" }, { 45, "FrontAccessory" },
		{ 46, "BackAccessory" }, { 47, "WaistAccessory" }, { 48, "ClimbAnimation" },
		{ 49, "DeathAnimation" }, { 50, "FallAnimation" }, { 51, "IdleAnimation" },
		{ 52, "JumpAnimation" }, { 53, "RunAnimation" }, { 54, "SwimAnimation" },
		{ 55, "WalkAnimation" }, { 56, "PoseAnimation" }, { 57, "EarAccessory" },
		{ 58, "EyeAccessory" }, { 61, "EmoteAnimation" }, { 62, "Video" },
		{ 64, "TShirtAccessory" }, { 65, "ShirtAccessory" }, { 66, "PantsAccessory" },
		{ 67, "JacketAccessory" }, { 68, "SweaterAccessory" }, { 69, "ShortsAccessory" },
		{ 70, "LeftShoeAccessory" }, { 71, "RightShoeAccessory" }, { 72, "DressSkirtAccessory" }
	};

	private static bool IsAccessory(int typeId) =>
		(typeId >= 41 && typeId <= 47) || typeId == 57 || typeId == 58 || (typeId >= 64 && typeId <= 72);

	private static int? ResolveType(string assetType)
	{
		if (int.TryParse(assetType, out var id)) return TypeNames.ContainsKey(id) ? id : null;
		return AssetTypes.TryGetValue(assetType, out var t) ? t : null;
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	private static IActionResult BadUser() => new BadRequestObjectResult(
		new { errors = new[] { new { code = 1, message = "The user is invalid." } } });

	private static IActionResult Missing() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "The item is invalid." } } }) { StatusCode = 404 };

	private static string Stamp(DateTime d) => d.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

	private async Task<long?> MeAsync()
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]); // check session
		return check?.UserId;
	}

	private async Task<bool> UserExistsAsync(long userId)
	{
		try { return await _users.GetByIdAsync(userId) != null; }
		catch { return false; }
	}

	// explorer tree
	private static object Cat(string name, string display, string filter, int id) => new
	{
		name, displayName = display, categoryType = "Avatar",
		items = new[] { new { name = filter, displayName = display, filter, id, type = "Asset", categoryType = "Avatar" } }
	};

	private static readonly object[] Categories = new object[]
	{
		Cat("hats", "Hats", "Hats", 8),
		Cat("faces", "Faces", "Faces", 18),
		Cat("gear", "Gear", "Gear", 19),
		Cat("heads", "Heads", "Heads", 17),
		Cat("shirts", "Shirts", "Shirts", 11),
		Cat("tshirts", "T-Shirts", "TeeShirt", 2),
		Cat("pants", "Pants", "Pants", 12),
		Cat("decals", "Decals", "Decals", 13),
		Cat("models", "Models", "Model", 10),
		Cat("audio", "Audio", "Audio", 3),
		Cat("packages", "Packages", "Packages", 32),
		Cat("animations", "Animations", "Animation", 24),
	};

	private static readonly object[] FavoriteCategories = new object[]
	{
		Cat("hats", "Hats", "Hats", 8),
		Cat("faces", "Faces", "Faces", 18),
		Cat("gear", "Gear", "Gear", 19),
		Cat("shirts", "Shirts", "Shirts", 11),
		Cat("pants", "Pants", "Pants", 12),
	};

	/// <summary>
	/// Gets asset ids in a package.
	/// </summary>
	[HttpGet("/v1/packages/{packageID}/assets")]
	public IActionResult PackageAssets(long packageID) => Ok(new { assetIds = Array.Empty<long>() }); // no packages yet

	/// <summary>
	/// Gets collectibles owned by the user.
	/// </summary>
	[HttpGet("/v1/users/{userId}/assets/collectibles")]
	public async Task<IActionResult> Collectibles(long userId, [FromQuery] string? assetType,
		[FromQuery] string? sortOrder, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		if (!await UserExistsAsync(userId)) return BadUser();
		if (!await CanViewAsync(userId)) return Hidden();

		var take = limit switch { 10 or 25 or 50 or 100 => limit.Value, _ => 10 };
		var desc = !string.Equals(sortOrder, "Asc", StringComparison.OrdinalIgnoreCase);
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var typeId = string.IsNullOrEmpty(assetType) ? null : ResolveType(assetType);

		var hidden = (await HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.HiddenAssets>().GetAsync()).ToList(); // next version of an unopened gift
		var q = _db.UserAssets.Where(x => x.UserId == userId && x.IsLimited);
		if (hidden.Count > 0) q = q.Where(x => !hidden.Contains(x.AssetId));
		if (typeId != null) q = q.Where(x => x.AssetTypeId == typeId.Value);
		q = desc ? q.Where(x => after == 0 || x.Id < after).OrderByDescending(x => x.Id)
			: q.Where(x => x.Id > after).OrderBy(x => x.Id);

		var rows = await q.Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var stats = new Dictionary<long, (long rap, long orig, long stock)>();
		foreach (var id in page.Select(x => x.AssetId).Distinct())
			stats[id] = await StatsAsync(id);
		var data = page.Select(x => new
		{
			userAssetId = x.Id,
			serialNumber = x.SerialNumber,
			assetId = x.AssetId,
			name = x.Name,
			recentAveragePrice = stats[x.AssetId].rap,
			originalPrice = stats[x.AssetId].orig,
			assetStock = stats[x.AssetId].stock,
			buildersClubMembershipType = "None"
		}).ToList();

		return Ok(new
		{
			previousPageCursor = (string?)null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data
		});
	}

	/// <summary>
	/// Checks inventory visibility.
	/// </summary>
	[HttpGet("/v1/users/{userId}/can-view-inventory")]
	public async Task<IActionResult> CanView(long userId) =>
		Ok(new { canView = await UserExistsAsync(userId) && await CanViewAsync(userId) });

	/// <summary>
	/// Gets explorer categories.
	/// </summary>
	[HttpGet("/v1/users/{userId}/categories")]
	public async Task<IActionResult> CategoriesFor(long userId)
	{
		if (!await UserExistsAsync(userId)) return BadUser();
		return Ok(new { categories = Categories });
	}

	/// <summary>
	/// Gets favorite categories.
	/// </summary>
	[HttpGet("/v1/users/{userId}/categories/favorites")]
	public async Task<IActionResult> FavoriteCategoriesFor(long userId)
	{
		if (!await UserExistsAsync(userId)) return BadUser();
		return Ok(new { categories = FavoriteCategories });
	}

	/// <summary>
	/// Gets legacy paged inventory for an asset type.
	/// </summary>
	[HttpGet("/v1/users/{userId}/inventory/{assetType}")]
	public async Task<IActionResult> LegacyInventory(long userId, string assetType,
		[FromQuery] int? pageNumber, [FromQuery] int? itemsPerPage, [FromQuery] string? keyword)
	{
		if (!await UserExistsAsync(userId)) return BadUser();
		if (!await CanViewAsync(userId)) return Hidden();
		var typeId = ResolveType(assetType);
		if (typeId == null) return Missing();

		var page = Math.Max(1, pageNumber ?? 1);
		var per = itemsPerPage switch { 10 or 25 or 50 or 100 => itemsPerPage.Value, _ => 10 };

		var hidden = (await HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.HiddenAssets>().GetAsync()).ToList(); // next version of an unopened gift
		var q = _db.UserAssets.Where(x => x.UserId == userId && x.AssetTypeId == typeId.Value);
		if (hidden.Count > 0) q = q.Where(x => !hidden.Contains(x.AssetId));
		if (!string.IsNullOrEmpty(keyword)) q = q.Where(x => x.Name.Contains(keyword));
		var total = await q.CountAsync();
		var rows = await q.OrderByDescending(x => x.Id).Skip((page - 1) * per).Take(per).ToListAsync();

		var name = TypeNames[typeId.Value];
		return Ok(new
		{
			data = rows.Select(x => new { Id = x.Id, Name = x.Name, Type = name, InstanceId = x.Id }).ToList(),
			total,
			includesAccessories = IsAccessory(typeId.Value)
		});
	}

	/// <summary>
	/// Gets a single owned item.
	/// </summary>
	[HttpGet("/v1/users/{userId}/items/{itemType}/{itemTargetId}")]
	public async Task<IActionResult> Item(long userId, string itemType, long itemTargetId)
	{
		if (!await UserExistsAsync(userId)) return BadUser();
		// page of what they own, empty data = not owned (UserOwnsGamePassAsync / PlayerOwnsAsset read it like that)
		object Page(params object[] rows) => new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = rows };

		if (string.Equals(itemType, "GamePass", StringComparison.OrdinalIgnoreCase))
		{
			using var own = await GamesAsync("/i1/game-passes/" + itemTargetId + "/owners/" + userId);
			if (own == null) return new BadRequestObjectResult(new { errors = new[] { new { code = 5, message = "The specified game pass does not exist! Are you using the new game pass ID?" } } });
			var r = own.RootElement;
			if (!r.TryGetProperty("owns", out var o) || o.ValueKind != System.Text.Json.JsonValueKind.True) return Ok(Page());
			return Ok(Page(new { type = "GamePass", id = itemTargetId, name = r.GetProperty("name").GetString(), instanceId = r.GetProperty("instanceId").GetInt64() }));
		}
		if (!string.Equals(itemType, "Asset", StringComparison.OrdinalIgnoreCase))
			return new BadRequestObjectResult(new { errors = new[] { new { code = 6, message = "The specified item type does not exist." } } });

		if (await HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.HiddenAssets>().IsHiddenAsync(itemTargetId)) return Ok(Page()); // next version of an unopened gift
		var row = await _db.UserAssets.FirstOrDefaultAsync(x => x.UserId == userId && x.AssetId == itemTargetId);
		if (row == null) return Ok(Page());
		return Ok(Page(new { type = "Asset", id = itemTargetId, name = row.Name, instanceId = row.Id }));
	}

	private async Task<System.Text.Json.JsonDocument?> GamesAsync(string path)
	{
		try
		{
			var resolver = HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.IServiceResolver>();
			var svc = await resolver.GetServiceAsync("games");
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = HttpContext.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient();
			client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
			client.DefaultRequestHeaders.Add("X-Internal-Key", HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Internal:AccessKey"] ?? "");
			client.Timeout = TimeSpan.FromSeconds(10);
			using var res = await client.GetAsync(path);
			if (!res.IsSuccessStatusCode) return null;
			return System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		}
		catch { return null; }
	}

	// sentinel row: user has made their own picks, stop auto filling
	private const string Seeded = "Seeded";

	private static bool Showcase(int t) => t == 8 || t == 19 || (t >= 41 && t <= 47);

	// newest hats/accessories/gear, what profiles show before you pick anything
	private async Task<List<Database.Models.UserAsset>> AutoPicksAsync(long userId) =>
		(await _db.UserAssets.Where(x => x.UserId == userId).ToListAsync())
			.Where(o => Showcase(o.AssetTypeId)).OrderByDescending(o => o.Created)
			.GroupBy(o => o.AssetId).Select(g => g.First()).Take(6).ToList();

	// first add/remove turns the auto picks into real rows so removing one sticks
	private async Task SeedAsync(long userId)
	{
		if (await _db.UserCollections.AnyAsync(x => x.UserId == userId && x.ItemType == Seeded)) return;
		var now = DateTime.UtcNow;
		var auto = await AutoPicksAsync(userId);
		for (var i = 0; i < auto.Count; i++)
		{
			var id = auto[i].AssetId;
			if (!await _db.UserCollections.AnyAsync(x => x.UserId == userId && x.ItemType == "Asset" && x.ItemTargetId == id))
				_db.UserCollections.Add(new Database.Models.UserCollection { UserId = userId, ItemType = "Asset", ItemTargetId = id, Created = now.AddSeconds(-i) });
		}
		_db.UserCollections.Add(new Database.Models.UserCollection { UserId = userId, ItemType = Seeded, ItemTargetId = 0, Created = now });
		await _db.SaveChangesAsync();
	}

	private async Task<bool> InCollectionAsync(long userId, long assetId)
	{
		if (await _db.UserCollections.AnyAsync(x => x.UserId == userId && x.ItemType == Seeded))
			return await _db.UserCollections.AnyAsync(x => x.UserId == userId && x.ItemType == "Asset" && x.ItemTargetId == assetId);
		return (await AutoPicksAsync(userId)).Any(o => o.AssetId == assetId);
	}

	/// <summary>
	/// Whether an item is on the authenticated user's profile (item page "Add to Profile"/"Remove from Profile").
	/// </summary>
	[HttpGet("/v1/collections/items/{itemType}/{itemTargetId}")]
	public async Task<IActionResult> InCollection(string itemType, long itemTargetId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		return Ok(new { isInCollection = await InCollectionAsync(me.Value, itemTargetId) });
	}

	// rap lives in economy (resale history)
	private async Task<(long rap, long orig, long stock)> StatsAsync(long assetId)
	{
		try
		{
			var resolver = HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.IServiceResolver>();
			var svc = await resolver.GetServiceAsync("economy");
			if (svc == null || !svc.Endpoints.Any()) return (0, 0, 0);
			var ep = svc.PickEndpoint();
			using var client = HttpContext.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient();
			client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
			client.DefaultRequestHeaders.Add("X-Internal-Key", HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Internal:AccessKey"] ?? "");
			client.Timeout = TimeSpan.FromSeconds(5);
			using var doc = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync("/i1/asset-stats/" + assetId));
			var r = doc.RootElement;
			return (r.GetProperty("recentAveragePrice").GetInt64(), r.GetProperty("originalPrice").GetInt64(), r.GetProperty("assetStock").GetInt64());
		}
		catch { return (0, 0, 0); }
	}

	/// <summary>
	/// Adds an item to the authenticated user's collection.
	/// </summary>
	[HttpPost("/v1/collections/items/{itemType}/{itemTargetId}")]
	public async Task<IActionResult> AddCollection(string itemType, long itemTargetId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (!await _db.UserAssets.AnyAsync(x => x.UserId == me.Value && x.AssetId == itemTargetId))
			return BadRequest(new { errors = new[] { new { code = 1, message = "You do not own this item." } } });

		await SeedAsync(me.Value);
		var has = await _db.UserCollections.AnyAsync(x =>
			x.UserId == me.Value && x.ItemType == itemType && x.ItemTargetId == itemTargetId);
		if (!has)
		{
			_db.UserCollections.Add(new Database.Models.UserCollection
			{
				UserId = me.Value, ItemType = itemType, ItemTargetId = itemTargetId, Created = DateTime.UtcNow
			});
			await _db.SaveChangesAsync();
		}
		return Ok(new { });
	}

	/// <summary>
	/// Removes an item from the authenticated user's collection.
	/// </summary>
	[HttpDelete("/v1/collections/items/{itemType}/{itemTargetId}")]
	public async Task<IActionResult> RemoveCollection(string itemType, long itemTargetId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		await SeedAsync(me.Value);
		var row = await _db.UserCollections.FirstOrDefaultAsync(x =>
			x.UserId == me.Value && x.ItemType == itemType && x.ItemTargetId == itemTargetId);
		if (row != null)
		{
			_db.UserCollections.Remove(row);
			await _db.SaveChangesAsync();
		}
		return Ok(new { });
	}

	/// <summary>
	/// Deletes an asset from the authenticated user's inventory. Limiteds can't be deleted.
	/// </summary>
	[HttpDelete("/v2/inventory/asset/{assetId}")]
	public async Task<IActionResult> DeleteAsset(long assetId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var rows = await _db.UserAssets.Where(x => x.UserId == me.Value && x.AssetId == assetId).ToListAsync();
		if (rows.Count == 0) return BadRequest(new { errors = new[] { new { code = 1, message = "You do not own this item." } } });
		if (rows.Any(x => x.IsLimited)) return BadRequest(new { errors = new[] { new { code = 2, message = "Limited items cannot be deleted." } } });
		await SeedAsync(me.Value); // keep the rest of the profile picks as they are
		_db.UserAssets.RemoveRange(rows);
		_db.UserCollections.RemoveRange(await _db.UserCollections.Where(x =>
			x.UserId == me.Value && x.ItemType == "Asset" && x.ItemTargetId == assetId).ToListAsync());
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Profile collections (2021 robloxcollections-json): your picks, or newest hats/accessories/gear until you pick, max 6.
	/// </summary>
	[HttpGet("/v1/users/{userId}/profile-collections")]
	public async Task<IActionResult> ProfileCollections(long userId)
	{
		List<Database.Models.UserAsset> rows;
		if (await _db.UserCollections.AnyAsync(x => x.UserId == userId && x.ItemType == Seeded))
		{
			var picked = await _db.UserCollections.Where(x => x.UserId == userId && x.ItemType == "Asset")
				.OrderByDescending(x => x.Created).Select(x => x.ItemTargetId).ToListAsync();
			var owned = await _db.UserAssets.Where(x => x.UserId == userId && picked.Contains(x.AssetId)).ToListAsync();
			rows = picked.Select(id => owned.FirstOrDefault(o => o.AssetId == id)).Where(o => o != null).Select(o => o!).Take(6).ToList();
		}
		else rows = await AutoPicksAsync(userId);
		rows = await HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.HiddenAssets>().FilterAsync(rows, o => o.AssetId); // next version of an unopened gift
		return Ok(new
		{
			data = rows.Select(o => new { assetId = o.AssetId, name = o.Name, assetTypeId = o.AssetTypeId, isLimited = o.IsLimited })
		});
	}
}
