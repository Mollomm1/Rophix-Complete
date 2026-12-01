using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Games.Database;
using Roblox.ServiceDiscovery;

namespace Roblox.Games.Controllers;

/// <summary>
/// Game passes and developer products. games.roblox.com /v1/games/{id}/game-passes, develop.roblox.com developerproducts,
/// publish.roblox.com pass icons. Making a pass was a /build/upload form in 2021, here it is a multipart post.
/// Pass ids and product ids come from their own counters like 2021, ownership and receipts live here.
/// </summary>
[ApiController]
public class GamePassesController : ControllerBase
{
	private const long MaxIconBytes = 4L * 1024 * 1024;
	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly CreatorNames _creators;
	private readonly string _key;

	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public GamePassesController(AppDbContext db, AuthClient auth, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, CreatorNames creators,
		Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_filter = filter;
		_db = db;
		_auth = auth;
		_resolver = resolver;
		_http = http;
		_creators = creators;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static IActionResult Err(int status, int code, string message) => new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };
	private static IActionResult Denied() => Err(401, 0, "Authorization has been denied for this request.");
	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;
	private static string Stamp(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
	private bool KeyOk() => !string.IsNullOrEmpty(_key) && string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);
	private static IActionResult Key() => Err(403, 0, "Invalid access key");

	private async Task<JsonDocument?> CallAsync(string service, HttpMethod method, string path, object? body = null)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromMinutes(1);
			using var req = new HttpRequestMessage(method, "http://" + ep.Host + ":" + ep.Port + path);
			req.Headers.Add("X-Internal-Key", _key);
			if (body != null) req.Content = JsonContent.Create(body);
			using var res = await client.SendAsync(req);
			if (!res.IsSuccessStatusCode) return null;
			return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		}
		catch { return null; }
	}

	// you, or a group where your role has ManageGroupGames
	private async Task<bool> CanManageAsync(long me, Database.Models.Universe u)
	{
		if (u.CreatorType == "User") return u.CreatorId == me;
		using var g = await CallAsync("groups", HttpMethod.Get, "/i1/groups/" + u.CreatorId + "?userId=" + me);
		if (g == null || !g.RootElement.TryGetProperty("permissions", out var p) || p.ValueKind != JsonValueKind.Object) return false;
		return p.TryGetProperty("ManageGroupGames", out var v) && v.ValueKind == JsonValueKind.True;
	}

	private async Task<(Database.Models.Universe? u, long me, IActionResult? err)> ManagedAsync(long universeId)
	{
		var me = await MeAsync();
		if (me == null) return (null, 0, Denied());
		var u = await _db.Universes.FindAsync(universeId);
		if (u == null) return (null, 0, Err(404, 5, "Universe not found."));
		if (!await CanManageAsync(me.Value, u)) return (null, 0, Err(403, 6, "User doesn't have access to universe."));
		return (u, me.Value, null);
	}

	private static bool IsImage(byte[] b) =>
		(b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) || // png
		(b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8) || // jpeg
		(b.Length > 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F') ||
		(b.Length > 2 && b[0] == 'B' && b[1] == 'M');

	private static async Task<byte[]?> ReadAsync(IFormFile? f)
	{
		if (f == null || f.Length == 0 || f.Length > MaxIconBytes) return null;
		using var ms = new MemoryStream();
		await f.CopyToAsync(ms);
		return ms.ToArray();
	}

	// icon image as a new local asset
	private async Task<long?> StoreIconAsync(string name, Database.Models.Universe u, byte[] content)
	{
		using var doc = await CallAsync("assetdelivery", HttpMethod.Post, "/i1/assets", new
		{
			name, assetTypeId = 1, creatorId = u.CreatorId, creatorType = u.CreatorType == "Group" ? 2 : 1,
			contentBase64 = Convert.ToBase64String(content), isUnlisted = true
		});
		return doc?.RootElement.TryGetProperty("assetId", out var v) == true ? v.GetInt64() : null;
	}

	// next id off the shared product counter
	private async Task<Database.Models.Product> NewProductAsync(string kind)
	{
		var p = new Database.Models.Product { Kind = kind };
		_db.Products.Add(p);
		await _db.SaveChangesAsync();
		return p;
	}

	private async Task<(long id, string name)> SellerAsync(Database.Models.Universe u) => (u.CreatorId, await _creators.GetAsync(u.CreatorId, u.CreatorType));

	private Task<bool> OwnsAsync(long userId, long passId) => _db.PassOwners.AnyAsync(o => o.UserId == userId && o.GamePassId == passId);

	// ---- game passes ----

	/// <summary>
	/// Gets a game's game passes.
	/// </summary>
	/// <response code="404">1: The requested universe does not exist.</response>
	[HttpGet("/v1/games/{universeId:long}/game-passes")]
	public async Task<IActionResult> List(long universeId, [FromQuery] string? sortOrder, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null) return Err(404, 1, "The requested universe does not exist.");
		var me = await MeAsync();
		var take = limit is 10 or 25 or 50 or 100 ? limit.Value : 10;
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var desc = string.Equals(sortOrder, "Desc", StringComparison.OrdinalIgnoreCase);
		var q = _db.GamePasses.AsNoTracking().Where(p => p.UniverseId == universeId);
		q = desc ? q.Where(p => after == 0 || p.Id < after).OrderByDescending(p => p.Id) : q.Where(p => p.Id > after).OrderBy(p => p.Id);
		var rows = await q.Take(take + 1).ToListAsync();
		var (sellerId, sellerName) = await SellerAsync(u);
		var data = new List<object>();
		foreach (var p in rows.Take(take))
			data.Add(new
			{
				id = p.Id, name = p.Name, displayName = p.Name, productId = p.ProductId,
				price = p.IsForSale ? p.Price : (long?)null, sellerName, sellerId, isOwned = me != null && await OwnsAsync(me.Value, p.Id)
			});
		return Ok(new { previousPageCursor = (string?)null, nextPageCursor = rows.Count > take ? rows[take - 1].Id.ToString() : null, data });
	}

	// marketplace/game-pass-product-info, PascalCase like the 2021 api
	private async Task<object?> PassInfoAsync(long gamePassId)
	{
		var p = await _db.GamePasses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == gamePassId);
		if (p == null) return null;
		var u = await _db.Universes.AsNoTracking().FirstAsync(x => x.Id == p.UniverseId);
		var (sellerId, sellerName) = await SellerAsync(u);
		var me = await MeAsync();
		return new
		{
			TargetId = p.Id, ProductType = "Game Pass", AssetId = p.Id, ProductId = p.ProductId, Name = p.Name, Description = p.Description,
			AssetTypeId = 0, Creator = new { Id = sellerId, Name = sellerName, CreatorType = u.CreatorType, CreatorTargetId = sellerId },
			IconImageAssetId = p.IconImageAssetId, Created = Stamp(p.Created), Updated = Stamp(p.Updated),
			PriceInRobux = p.IsForSale ? p.Price : (long?)null, PriceInTickets = (long?)null, Sales = p.Sales, IsNew = DateTime.UtcNow - p.Created < TimeSpan.FromDays(2),
			IsForSale = p.IsForSale, IsPublicDomain = false, IsLimited = false, IsLimitedUnique = false, Remaining = (long?)null, MinimumMembershipLevel = 0,
			ContentRatingTypeId = 0, UniverseId = u.Id, RootPlaceId = u.RootPlaceId, GameName = u.Name, IsOwned = me != null && await OwnsAsync(me.Value, p.Id)
		};
	}

	/// <summary>
	/// Gets a game pass's product info (marketplace/game-pass-product-info shape).
	/// </summary>
	/// <response code="404">1: The game pass does not exist.</response>
	[HttpGet("/v1/game-passes/{gamePassId:long}/product-info")]
	public async Task<IActionResult> ProductInfo(long gamePassId)
	{
		var info = await PassInfoAsync(gamePassId);
		return info == null ? Err(404, 1, "The game pass does not exist.") : new JsonResult(info, new JsonSerializerOptions());
	}

	/// <summary>
	/// Makes a game pass (multipart: name, description, file).
	/// </summary>
	[HttpPost("/v1/universes/{universeId:long}/game-passes")]
	[RequestSizeLimit(MaxIconBytes + 1024 * 1024)]
	public async Task<IActionResult> Create(long universeId, [FromForm] string? name, [FromForm] string? description, [FromForm] IFormFile? file)
	{
		var (u, me, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		name = (name ?? "").Trim();
		if (name.Length == 0 || name.Length > 50) return Err(400, 1, "Name is required (max 50 characters).");
		if ((description ?? "").Length > 1000) return Err(400, 2, "Description is too long.");
		if (await _filter.CheckNameAsync(name, 0, 1) is { } badName) return badName;
		description = await _filter.PublicAsync(description ?? "", 0);
		if (description == null) return Roblox.TextFilter.Client.TextFilterClient.Down();
		var bytes = await ReadAsync(file);
		if (bytes == null || !IsImage(bytes)) return Err(400, 3, "Choose an image (.png, .jpg, .gif or .bmp, max 4 MB).");
		var icon = await StoreIconAsync(name, u!, bytes);
		if (icon == null) return Err(503, 0, "Upload failed, please try again.");
		var product = await NewProductAsync("GamePass");
		var now = DateTime.UtcNow;
		var p = new Database.Models.GamePass
		{
			ProductId = product.Id, UniverseId = universeId, Name = name, Description = description ?? "", IconImageAssetId = icon.Value,
			Created = now, Updated = now
		};
		_db.GamePasses.Add(p);
		await _db.SaveChangesAsync();
		product.TargetId = p.Id;
		// the creator gets their own pass right away (not a sale), they can delete it from their inventory
		_db.PassOwners.Add(new Database.Models.GamePassOwnership { GamePassId = p.Id, UserId = me, Created = now });
		await _db.SaveChangesAsync();
		return Ok(new { gamePassId = p.Id, productId = p.ProductId, iconImageAssetId = p.IconImageAssetId });
	}

	/// <summary>
	/// Deletes a game pass from the signed in user's inventory (2021 pass page "Delete from Inventory", www /game-pass/revoke, form id).
	/// </summary>
	[HttpPost("/game-pass/revoke")]
	public async Task<IActionResult> Revoke()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		long id = 0;
		if (Request.HasFormContentType) long.TryParse(Request.Form["id"], out id);
		else
		{
			try
			{
				using var doc = await System.Text.Json.JsonDocument.ParseAsync(Request.Body);
				if (doc.RootElement.TryGetProperty("id", out var v)) id = v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetInt64() : long.Parse(v.GetString() ?? "0");
			}
			catch { }
		}
		if (id <= 0 && long.TryParse(Request.Query["id"], out var q)) id = q;
		var rows = await _db.PassOwners.Where(x => x.GamePassId == id && x.UserId == me).ToListAsync();
		if (rows.Count == 0) return Err(400, 1, "You don't own this game pass.");
		_db.PassOwners.RemoveRange(rows);
		await _db.SaveChangesAsync();
		return Ok(new { isValid = true });
	}

	/// <summary>
	/// Lists a game's passes with their settings, for the configure page.
	/// </summary>
	[HttpGet("/v1/universes/{universeId:long}/game-passes/manage")]
	public async Task<IActionResult> Manage(long universeId)
	{
		var (_, _, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		var rows = await _db.GamePasses.AsNoTracking().Where(p => p.UniverseId == universeId).OrderByDescending(p => p.Id).ToListAsync();
		return Ok(new { data = rows.Select(p => new { id = p.Id, productId = p.ProductId, name = p.Name, description = p.Description, price = p.Price, isForSale = p.IsForSale, sales = p.Sales, iconImageAssetId = p.IconImageAssetId, created = Stamp(p.Created) }) });
	}

	public class PassUpdate
	{
		public string? name { get; set; }
		public string? description { get; set; }
		public long? price { get; set; }
		public bool? isForSale { get; set; }
	}

	/// <summary>
	/// Updates a game pass.
	/// </summary>
	[HttpPatch("/v1/game-passes/{gamePassId:long}")]
	public async Task<IActionResult> Update(long gamePassId, [FromBody] PassUpdate b)
	{
		var p = await _db.GamePasses.FirstOrDefaultAsync(x => x.Id == gamePassId);
		if (p == null) return Err(404, 4, "Target item is invalid or does not exist.");
		var (_, _, err) = await ManagedAsync(p.UniverseId);
		if (err != null) return err;
		if (b.name != null)
		{
			var n = b.name.Trim();
			if (n.Length == 0 || n.Length > 50) return Err(400, 1, "Name is required (max 50 characters).");
			if (n != p.Name && await _filter.CheckNameAsync(n, 0, 1) is { } badName) return badName;
			p.Name = n;
		}
		if (b.description != null)
		{
			if (b.description.Length > 1000) return Err(400, 2, "Description is too long.");
			var desc = await _filter.PublicAsync(b.description, 0);
			if (desc == null) return Roblox.TextFilter.Client.TextFilterClient.Down();
			p.Description = desc;
		}
		if (b.price != null)
		{
			if (b.price < 1 || b.price > 1_000_000_000) return Err(400, 9, "Price must be at least 1 Rophux.");
			p.Price = b.price.Value;
		}
		if (b.isForSale != null)
		{
			if (b.isForSale.Value && p.Price < 1) return Err(400, 9, "Set a price before putting it on sale.");
			p.IsForSale = b.isForSale.Value;
		}
		p.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Replaces a game pass icon.
	/// </summary>
	/// <response code="400">2: File not present in request.</response>
	[HttpPost("/v1/game-passes/{gamePassId:long}/icon")]
	[RequestSizeLimit(MaxIconBytes + 1024 * 1024)]
	public async Task<IActionResult> Icon(long gamePassId, [FromForm(Name = "request.files")] IFormFile? files, [FromForm] IFormFile? file)
	{
		var p = await _db.GamePasses.FirstOrDefaultAsync(x => x.Id == gamePassId);
		if (p == null) return Err(404, 4, "Target item is invalid or does not exist.");
		var (u, _, err) = await ManagedAsync(p.UniverseId);
		if (err != null) return err;
		var bytes = await ReadAsync(files ?? file);
		if (bytes == null || !IsImage(bytes)) return Err(400, 2, "File not present in request.");
		var icon = await StoreIconAsync(p.Name, u!, bytes);
		if (icon == null) return Err(503, 0, "Upload failed, please try again.");
		p.IconImageAssetId = icon.Value;
		p.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { targetId = p.Id, iconImageAssetId = icon.Value });
	}

	// ---- developer products ----

	private static object ProductRow(Database.Models.DeveloperProduct d) => new
	{
		id = d.Id, productId = d.ProductId, name = d.Name, description = d.Description, shopId = d.UniverseId,
		iconImageAssetId = d.IconImageAssetId == 0 ? (long?)null : d.IconImageAssetId, priceInRobux = d.PriceInRobux, created = Stamp(d.Created), updated = Stamp(d.Updated)
	};

	/// <summary>
	/// Lists a game's developer products (for the configure page).
	/// </summary>
	[HttpGet("/v1/universes/{universeId:long}/developerproducts")]
	public async Task<IActionResult> Products(long universeId, [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 50)
	{
		var (_, _, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		pageSize = Math.Clamp(pageSize, 1, 100);
		var all = _db.DeveloperProducts.AsNoTracking().Where(d => d.UniverseId == universeId);
		var rows = await all.OrderByDescending(d => d.Id).Skip((Math.Max(1, pageNumber) - 1) * pageSize).Take(pageSize + 1).ToListAsync();
		return Ok(new { developerProducts = rows.Take(pageSize).Select(ProductRow), finalPage = rows.Count <= pageSize });
	}

	/// <summary>
	/// Creates a developer product.
	/// </summary>
	/// <response code="400">4: Developer product name already exists in the universe.</response>
	[HttpPost("/v1/universes/{universeId:long}/developerproducts")]
	public async Task<IActionResult> CreateProduct(long universeId, [FromQuery] string? name, [FromQuery] string? description, [FromQuery] long? priceInRobux, [FromQuery] long? iconImageAssetId)
	{
		var (_, _, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		name = (name ?? "").Trim();
		if (name.Length == 0 || name.Length > 50) return Err(400, 10, "Name is required (max 50 characters).");
		if (await _filter.CheckNameAsync(name, 0, 10) is { } badName) return badName;
		description = await _filter.PublicAsync(description ?? "", 0);
		if (description == null) return Roblox.TextFilter.Client.TextFilterClient.Down();
		if (priceInRobux == null || priceInRobux < 0) return Err(400, 9, "Price in robux can not be negative.");
		if (await _db.DeveloperProducts.AnyAsync(d => d.UniverseId == universeId && d.Name == name)) return Err(400, 4, "Developer product name already exists in the universe.");
		var product = await NewProductAsync("DeveloperProduct");
		var now = DateTime.UtcNow;
		var d = new Database.Models.DeveloperProduct
		{
			ProductId = product.Id, UniverseId = universeId, Name = name, Description = description ?? "", PriceInRobux = priceInRobux.Value,
			IconImageAssetId = iconImageAssetId ?? 0, Created = now, Updated = now
		};
		_db.DeveloperProducts.Add(d);
		await _db.SaveChangesAsync();
		product.TargetId = d.Id;
		await _db.SaveChangesAsync();
		return Ok(new { id = d.Id, productId = d.ProductId, name = d.Name, description = d.Description, shopId = universeId, iconImageAssetId = d.IconImageAssetId == 0 ? (long?)null : d.IconImageAssetId });
	}

	public class ProductUpdate
	{
		public string? Name { get; set; }
		public string? Description { get; set; }
		public long? IconImageAssetId { get; set; }
		public long? PriceInRobux { get; set; }
	}

	/// <summary>
	/// Updates a developer product.
	/// </summary>
	/// <response code="400">3: Developer product not found. 4: Developer product name already exists in the universe. 9: Price in robux can not be negative.</response>
	[HttpPost("/v1/universes/{universeId:long}/developerproducts/{productId:long}/update")]
	public async Task<IActionResult> UpdateProduct(long universeId, long productId, [FromBody] ProductUpdate? b)
	{
		var (_, _, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		if (b == null) return Err(400, 10, "The post body was not found or failed to parse.");
		var d = await FindProductAsync(universeId, productId);
		if (d == null) return Err(400, 3, "Developer product not found.");
		if (b.Name != null)
		{
			var n = b.Name.Trim();
			if (n.Length == 0 || n.Length > 50) return Err(400, 10, "Name is required (max 50 characters).");
			if (n != d.Name && await _db.DeveloperProducts.AnyAsync(x => x.UniverseId == universeId && x.Name == n)) return Err(400, 4, "Developer product name already exists in the universe.");
			if (n != d.Name && await _filter.CheckNameAsync(n, 0, 10) is { } badName) return badName;
			d.Name = n;
		}
		if (b.Description != null)
		{
			var desc = await _filter.PublicAsync(b.Description, 0);
			if (desc == null) return Roblox.TextFilter.Client.TextFilterClient.Down();
			d.Description = desc;
		}
		if (b.PriceInRobux != null)
		{
			if (b.PriceInRobux < 0) return Err(400, 9, "Price in robux can not be negative.");
			d.PriceInRobux = b.PriceInRobux.Value;
		}
		if (b.IconImageAssetId != null) d.IconImageAssetId = b.IconImageAssetId.Value;
		d.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	// studio sends the developer product id, the site sends the product id, take either
	private Task<Database.Models.DeveloperProduct?> FindProductAsync(long universeId, long id) =>
		_db.DeveloperProducts.FirstOrDefaultAsync(x => x.UniverseId == universeId && (x.Id == id || x.ProductId == id));

	/// <summary>
	/// Uploads a developer product icon (multipart: file), sets IconImageAssetId.
	/// </summary>
	[HttpPost("/v1/universes/{universeId:long}/developerproducts/{productId:long}/icon")]
	[RequestSizeLimit(MaxIconBytes + 1024 * 1024)]
	public async Task<IActionResult> ProductIcon(long universeId, long productId, [FromForm] IFormFile? file)
	{
		var (u, _, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		var d = await FindProductAsync(universeId, productId);
		if (d == null) return Err(400, 3, "Developer product not found.");
		var bytes = await ReadAsync(file);
		if (bytes == null || !IsImage(bytes)) return Err(400, 2, "Choose an image (.png, .jpg, .gif or .bmp, max 4 MB).");
		var icon = await StoreIconAsync(d.Name, u!, bytes);
		if (icon == null) return Err(503, 0, "Upload failed, please try again.");
		d.IconImageAssetId = icon.Value;
		d.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { iconImageAssetId = icon.Value });
	}

	// ---- internal: thumbnails, economy, apiproxy (client/rcc marketplace calls) ----

	/// <summary>
	/// Game pass by id (thumbnails icon lookup).
	/// </summary>
	[HttpGet("/i1/game-passes/{gamePassId:long}")]
	public async Task<IActionResult> InternalPass(long gamePassId)
	{
		if (!KeyOk()) return Key();
		var p = await _db.GamePasses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == gamePassId);
		if (p == null) return Err(404, 1, "The game pass does not exist.");
		return Ok(new { id = p.Id, productId = p.ProductId, iconImageAssetId = p.IconImageAssetId, universeId = p.UniverseId });
	}

	/// <summary>
	/// Game pass product info for api marketplace/game-pass-product-info.
	/// </summary>
	[HttpGet("/i1/game-passes/{gamePassId:long}/product-info")]
	public async Task<IActionResult> InternalPassInfo(long gamePassId)
	{
		if (!KeyOk()) return Key();
		var info = await PassInfoAsync(gamePassId);
		return info == null ? Err(404, 1, "The game pass does not exist.") : new JsonResult(info, new JsonSerializerOptions());
	}

	/// <summary>
	/// Developer product by id or product id (thumbnails icon lookup).
	/// </summary>
	[HttpGet("/i1/developer-products/{productId:long}")]
	public async Task<IActionResult> InternalProduct(long productId)
	{
		if (!KeyOk()) return Key();
		var d = await _db.DeveloperProducts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == productId || x.ProductId == productId);
		if (d == null) return Err(404, 1, "The developer product does not exist.");
		return Ok(new { id = d.Id, productId = d.ProductId, iconImageAssetId = d.IconImageAssetId, universeId = d.UniverseId });
	}

	/// <summary>
	/// What a product id is (game pass or developer product), for purchases and productDetails.
	/// </summary>
	[HttpGet("/i1/products/{productId:long}")]
	public async Task<IActionResult> InternalProductInfo(long productId)
	{
		if (!KeyOk()) return Key();
		var prod = await _db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == productId);
		if (prod == null) return Err(404, 1, "Unknown product.");
		if (prod.Kind == "GamePass")
		{
			var p = await _db.GamePasses.AsNoTracking().FirstAsync(x => x.Id == prod.TargetId);
			var u = await _db.Universes.AsNoTracking().FirstAsync(x => x.Id == p.UniverseId);
			return Ok(new
			{
				kind = "GamePass", productId, gamePassId = p.Id, name = p.Name, description = p.Description, price = p.Price, isForSale = p.IsForSale,
				iconImageAssetId = p.IconImageAssetId, creatorId = u.CreatorId, creatorType = u.CreatorType == "Group" ? 2 : 1,
				creatorName = await _creators.GetAsync(u.CreatorId, u.CreatorType), universeId = u.Id, created = Stamp(p.Created), updated = Stamp(p.Updated)
			});
		}
		if (prod.Kind == "GamePaidAccess")
		{
			var gu = await _db.Universes.AsNoTracking().FirstAsync(x => x.Id == prod.TargetId);
			return Ok(new
			{
				kind = "GamePaidAccess", productId, universeId = gu.Id, rootPlaceId = gu.RootPlaceId, name = gu.Name, description = gu.Description,
				price = gu.Price, isForSale = gu.IsForSale && GameAccess.IsPublic(gu), iconImageAssetId = 0L, creatorId = gu.CreatorId,
				creatorType = gu.CreatorType == "Group" ? 2 : 1, creatorName = await _creators.GetAsync(gu.CreatorId, gu.CreatorType),
				created = Stamp(gu.Created), updated = Stamp(gu.Updated)
			});
		}
		var d = await _db.DeveloperProducts.AsNoTracking().FirstAsync(x => x.Id == prod.TargetId);
		var du = await _db.Universes.AsNoTracking().FirstAsync(x => x.Id == d.UniverseId);
		return Ok(new
		{
			kind = "DeveloperProduct", productId, developerProductId = d.Id, name = d.Name, description = d.Description, price = d.PriceInRobux, isForSale = true,
			iconImageAssetId = d.IconImageAssetId, creatorId = du.CreatorId, creatorType = du.CreatorType == "Group" ? 2 : 1,
			creatorName = await _creators.GetAsync(du.CreatorId, du.CreatorType), universeId = du.Id, created = Stamp(d.Created), updated = Stamp(d.Updated)
		});
	}

	/// <summary>
	/// Developer products of the game a place belongs to (GetDeveloperProductsAsync).
	/// </summary>
	[HttpGet("/i1/places/{placeId:long}/developer-products")]
	public async Task<IActionResult> InternalPlaceProducts(long placeId)
	{
		if (!KeyOk()) return Key();
		var place = await _db.Places.AsNoTracking().FirstOrDefaultAsync(x => x.Id == placeId);
		if (place == null) return Err(404, 1, "The place does not exist.");
		var rows = await _db.DeveloperProducts.AsNoTracking().Where(d => d.UniverseId == place.UniverseId).OrderBy(d => d.Id).ToListAsync();
		return Ok(new { data = rows.Select(ProductRow) });
	}

	/// <summary>
	/// Developer products of a game (GetDeveloperProductsAsync by universe).
	/// </summary>
	[HttpGet("/i1/universes/{universeId:long}/developer-products")]
	public async Task<IActionResult> InternalUniverseProducts(long universeId)
	{
		if (!KeyOk()) return Key();
		var rows = await _db.DeveloperProducts.AsNoTracking().Where(d => d.UniverseId == universeId).OrderBy(d => d.Id).ToListAsync();
		return Ok(new { data = rows.Select(ProductRow) });
	}

	/// <summary>
	/// Does a user own a game pass.
	/// </summary>
	[HttpGet("/i1/game-passes/{gamePassId:long}/owners/{userId:long}")]
	public async Task<IActionResult> InternalOwns(long gamePassId, long userId)
	{
		if (!KeyOk()) return Key();
		var o = await _db.PassOwners.AsNoTracking().FirstOrDefaultAsync(x => x.GamePassId == gamePassId && x.UserId == userId);
		return Ok(new { owns = o != null, instanceId = o?.Id, name = o == null ? null : (await _db.GamePasses.AsNoTracking().Where(p => p.Id == gamePassId).Select(p => p.Name).FirstOrDefaultAsync()) });
	}

	public class GrantBody { public long userId { get; set; } }

	/// <summary>
	/// Does a user own paid access to a game.
	/// </summary>
	[HttpGet("/i1/universes/{universeId:long}/access/{userId:long}")]
	public async Task<IActionResult> InternalAccess(long universeId, long userId)
	{
		if (!KeyOk()) return Key();
		return Ok(new { owns = await _db.AccessOwners.AnyAsync(a => a.UniverseId == universeId && a.UserId == userId) });
	}

	/// <summary>
	/// Gives a user paid access (purchase done).
	/// </summary>
	[HttpPost("/i1/universes/{universeId:long}/access")]
	public async Task<IActionResult> InternalGrantAccess(long universeId, [FromBody] GrantBody b)
	{
		if (!KeyOk()) return Key();
		if (await _db.AccessOwners.AnyAsync(a => a.UniverseId == universeId && a.UserId == b.userId)) return Err(409, 2, "Already owned.");
		_db.AccessOwners.Add(new Database.Models.GameAccessOwner { UniverseId = universeId, UserId = b.userId, Created = DateTime.UtcNow });
		try { await _db.SaveChangesAsync(); }
		catch (DbUpdateException) { return Err(409, 2, "Already owned."); }
		return Ok(new { });
	}

	/// <summary>
	/// Gives a user a game pass (purchase done), counts the sale.
	/// </summary>
	[HttpPost("/i1/game-passes/{gamePassId:long}/owners")]
	public async Task<IActionResult> InternalGrant(long gamePassId, [FromBody] GrantBody b)
	{
		if (!KeyOk()) return Key();
		if (!await _db.GamePasses.AnyAsync(x => x.Id == gamePassId)) return Err(404, 1, "The game pass does not exist.");
		if (await OwnsAsync(b.userId, gamePassId)) return Err(409, 2, "Already owned.");
		_db.PassOwners.Add(new Database.Models.GamePassOwnership { GamePassId = gamePassId, UserId = b.userId, Created = DateTime.UtcNow });
		try { await _db.SaveChangesAsync(); }
		catch (DbUpdateException) { return Err(409, 2, "Already owned."); } // a parallel buy won
		await _db.GamePasses.Where(x => x.Id == gamePassId).ExecuteUpdateAsync(s => s.SetProperty(x => x.Sales, x => x.Sales + 1));
		return Ok(new { });
	}

	/// <summary>
	/// A user's game passes (inventory Game Passes category).
	/// </summary>
	[HttpGet("/i1/users/{userId:long}/game-passes")]
	public async Task<IActionResult> InternalUserPasses(long userId)
	{
		if (!KeyOk()) return Key();
		var rows = await (from o in _db.PassOwners.AsNoTracking()
						  join p in _db.GamePasses.AsNoTracking() on o.GamePassId equals p.Id
						  where o.UserId == userId
						  orderby o.Id descending
						  select new { id = p.Id, name = p.Name, instanceId = o.Id, created = o.Created }).ToListAsync();
		return Ok(new { data = rows });
	}

	public class ReceiptBody
	{
		public long userId { get; set; }
		public long productId { get; set; }
		public long price { get; set; }
		public long placeId { get; set; }
		public string? requestId { get; set; }
	}

	/// <summary>
	/// Records a paid developer product, the game server picks it up as a pending transaction.
	/// Same requestId twice gives back the first receipt.
	/// </summary>
	[HttpPost("/i1/receipts")]
	public async Task<IActionResult> InternalReceipt([FromBody] ReceiptBody b)
	{
		if (!KeyOk()) return Key();
		var reqId = b.requestId ?? "";
		if (reqId.Length > 0)
		{
			var dup = await _db.Receipts.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == b.userId && x.RequestId == reqId);
			if (dup != null) return Ok(new { receipt = dup.Receipt, duplicate = true });
		}
		var d = await _db.DeveloperProducts.AsNoTracking().FirstOrDefaultAsync(x => x.ProductId == b.productId);
		if (d == null) return Err(404, 1, "Unknown product.");
		var r = new Database.Models.ProductReceipt
		{
			Receipt = Guid.NewGuid().ToString("N"), RequestId = reqId, UserId = b.userId, ProductId = b.productId, DeveloperProductId = d.Id,
			UniverseId = d.UniverseId, PlaceId = b.placeId, Price = b.price, Created = DateTime.UtcNow
		};
		_db.Receipts.Add(r);
		await _db.SaveChangesAsync();
		return Ok(new { receipt = r.Receipt, duplicate = false });
	}

	/// <summary>
	/// Developer product receipts a game server still has to process for a player (any place of the same game).
	/// </summary>
	[HttpGet("/i1/receipts/pending")]
	public async Task<IActionResult> InternalPending([FromQuery] long placeId, [FromQuery] long userId)
	{
		if (!KeyOk()) return Key();
		var place = await _db.Places.AsNoTracking().FirstOrDefaultAsync(x => x.Id == placeId);
		if (place == null) return Ok(new { data = Array.Empty<object>() });
		// the v2 purchase body has no place, the first server to pick the receipt up is where it was bought
		await _db.Receipts.Where(x => x.UserId == userId && x.UniverseId == place.UniverseId && !x.Completed && x.PlaceId == 0)
			.ExecuteUpdateAsync(s => s.SetProperty(x => x.PlaceId, placeId));
		var rows = await _db.Receipts.AsNoTracking()
			.Where(x => x.UserId == userId && x.UniverseId == place.UniverseId && !x.Completed)
			.OrderBy(x => x.Id).Take(50).ToListAsync();
		return Ok(new
		{
			data = rows.Select(x => new
			{
				receipt = x.Receipt, userId = x.UserId, placeId = x.PlaceId == 0 ? placeId : x.PlaceId, productId = x.ProductId, price = x.Price, created = Stamp(x.Created)
			})
		});
	}

	/// <summary>
	/// Looks up a receipt (validatepurchase).
	/// </summary>
	[HttpGet("/i1/receipts/{receipt}")]
	public async Task<IActionResult> InternalReceiptInfo(string receipt)
	{
		if (!KeyOk()) return Key();
		var x = await _db.Receipts.AsNoTracking().FirstOrDefaultAsync(r => r.Receipt == receipt);
		if (x == null) return Err(404, 1, "Unknown receipt.");
		return Ok(new { receipt = x.Receipt, userId = x.UserId, placeId = x.PlaceId, productId = x.ProductId, price = x.Price, completed = x.Completed });
	}

	/// <summary>
	/// ProcessReceipt returned PurchaseGranted, stop handing this receipt out.
	/// </summary>
	[HttpPost("/i1/receipts/{receipt}/complete")]
	public async Task<IActionResult> InternalComplete(string receipt)
	{
		if (!KeyOk()) return Key();
		var n = await _db.Receipts.Where(r => r.Receipt == receipt && !r.Completed)
			.ExecuteUpdateAsync(s => s.SetProperty(r => r.Completed, true).SetProperty(r => r.CompletedAt, DateTime.UtcNow));
		return Ok(new { completed = n > 0 });
	}
}
