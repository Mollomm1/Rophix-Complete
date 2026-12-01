using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Catalog.Database;

namespace Roblox.Catalog.Controllers;

[ApiController]
public class InternalController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly string _key;

	public InternalController(AppDbContext db, IConfiguration config)
	{
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private IActionResult Key() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

	public class BundleItemIn
	{
		public long assetId { get; set; }
		public string? name { get; set; }
		public string? type { get; set; }
		public int assetTypeId { get; set; }
	}

	public class CreateBundleRequest
	{
		public string? name { get; set; }
		public string? description { get; set; }
		public string? bundleType { get; set; }
		public long creatorId { get; set; }
		public int creatorType { get; set; }
		public int priceRobux { get; set; }
		public bool isForSale { get; set; }
		public List<BundleItemIn>? items { get; set; }
		public long? id { get; set; } // keep the roblox bundle id (importer), overwrites an existing bundle
		public string? outfitJson { get; set; }
	}

	/// <summary>
	/// Creates a bundle.
	/// </summary>
	/// <response code="403">
	/// 0: Invalid access key
	/// </response>
	[HttpPost("/i1/bundles")]
	public async Task<IActionResult> Create([FromBody] CreateBundleRequest request)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return Key(); // check key

		var now = DateTime.UtcNow;
		Database.Models.Bundle? b = request.id is > 0 ? await _db.Bundles.FindAsync(request.id.Value) : null;
		if (b == null)
		{
			b = new Database.Models.Bundle { Created = now };
			if (request.id is > 0)
			{
				// ids are identity, keep roblox's so /bundles/75 links line up
				await using var tx = await _db.Database.BeginTransactionAsync();
				await _db.Database.ExecuteSqlInterpolatedAsync($"SET IDENTITY_INSERT Bundles ON; INSERT INTO Bundles (Id, Name, Description, BundleType, CreatorId, CreatorType, PriceRobux, IsForSale, Created, Updated, OutfitJson) VALUES ({request.id.Value}, '', '', '', 0, 0, 0, 0, {now}, {now}, ''); SET IDENTITY_INSERT Bundles OFF;");
				await tx.CommitAsync();
				b = await _db.Bundles.FindAsync(request.id.Value);
			}
			else _db.Bundles.Add(b);
		}
		b!.Name = request.name ?? "";
		b.Description = request.description ?? "";
		b.BundleType = request.bundleType ?? "";
		b.CreatorId = request.creatorId;
		b.CreatorType = request.creatorType;
		b.PriceRobux = request.priceRobux;
		b.IsForSale = request.isForSale;
		b.OutfitJson = request.outfitJson ?? b.OutfitJson ?? "";
		b.Updated = now;
		await _db.SaveChangesAsync();
		await _db.BundleItems.Where(x => x.BundleId == b.Id).ExecuteDeleteAsync(); // reimport replaces the item list
		foreach (var i in request.items ?? new())
			_db.BundleItems.Add(new Database.Models.BundleItem
			{
				BundleId = b.Id,
				AssetId = i.assetId,
				Name = i.name ?? "",
				Type = i.type ?? "",
				AssetTypeId = i.assetTypeId
			});
		await _db.SaveChangesAsync();
		return Ok(new { bundleId = b.Id });
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) &&
		string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	/// <summary>
	/// One bundle with item asset types and its outfit, for thumbnails and avatar.
	/// </summary>
	[HttpGet("/i1/bundles/{bundleId}")]
	public async Task<IActionResult> GetBundle(long bundleId)
	{
		if (!KeyOk()) return Key();
		var b = await _db.Bundles.FindAsync(bundleId);
		if (b == null) return NotFound(new { errors = new[] { new { code = 1, message = "Bundle not found." } } });
		var items = await _db.BundleItems.Where(x => x.BundleId == bundleId).OrderBy(x => x.Id).ToListAsync();
		return Ok(new
		{
			id = b.Id,
			name = b.Name,
			bundleType = b.BundleType,
			outfit = string.IsNullOrEmpty(b.OutfitJson) ? (System.Text.Json.JsonElement?)null : System.Text.Json.JsonDocument.Parse(b.OutfitJson).RootElement.Clone(),
			items = items.Select(i => new { assetId = i.AssetId, name = i.Name, type = i.Type, assetTypeId = i.AssetTypeId })
		});
	}

	/// <summary>
	/// Deletes a bundle and its item list (owners keep the unpacked assets).
	/// </summary>
	[HttpDelete("/i1/bundles/{bundleId}")]
	public async Task<IActionResult> DeleteBundle(long bundleId)
	{
		if (!KeyOk()) return Key();
		await _db.BundleItems.Where(x => x.BundleId == bundleId).ExecuteDeleteAsync();
		await _db.BundlePurchases.Where(x => x.BundleId == bundleId).ExecuteDeleteAsync();
		var n = await _db.Bundles.Where(x => x.Id == bundleId).ExecuteDeleteAsync();
		return Ok(new { deleted = n });
	}

	public class ItemUpsert
	{
		public string? name { get; set; }
		public string? description { get; set; }
		public int? assetTypeId { get; set; }
		public long? creatorId { get; set; }
		public int? creatorType { get; set; }
		public int? priceRobux { get; set; }
		public bool? isForSale { get; set; }
		public bool? isLimited { get; set; }
		public bool? isLimitedUnique { get; set; }
		public int? stock { get; set; }
		public bool clearStock { get; set; }
		public string? genres { get; set; }
		public bool? isFeatured { get; set; }
	}

	/// <summary>
	/// Creates or patches a catalog listing, null fields are left alone.
	/// </summary>
	[HttpPut("/i1/items/{assetId}")]
	public async Task<IActionResult> Upsert(long assetId, [FromBody] ItemUpsert r)
	{
		if (!KeyOk()) return Key();
		var x = await _db.Items.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.AssetId == assetId);
		var now = DateTime.UtcNow;
		if (x == null)
		{
			if (r.assetTypeId == null) return BadRequest(new { errors = new[] { new { code = 0, message = "assetTypeId is required for new items." } } });
			x = new Database.Models.CatalogItem { AssetId = assetId, Created = now, CreatorId = 1 };
			_db.Items.Add(x);
		}
		if (r.name != null) x.Name = r.name;
		if (r.description != null) x.Description = r.description;
		if (r.assetTypeId != null) x.AssetTypeId = r.assetTypeId.Value;
		if (r.creatorId != null) x.CreatorId = r.creatorId.Value;
		if (r.creatorType != null) x.CreatorType = r.creatorType.Value;
		if (r.priceRobux != null) x.PriceRobux = Math.Max(0, r.priceRobux.Value);
		if (r.isForSale != null) x.IsForSale = r.isForSale.Value;
		if (r.isLimited != null) x.IsLimited = r.isLimited.Value;
		if (r.isLimitedUnique != null) x.IsLimitedUnique = r.isLimitedUnique.Value;
		if (r.stock != null) x.Stock = r.stock;
		if (r.clearStock) x.Stock = null;
		if (r.genres != null) x.Genres = r.genres;
		if (r.isFeatured != null) x.IsFeatured = r.isFeatured.Value;
		x.Updated = now;
		await _db.SaveChangesAsync();
		return Ok(x);
	}

	/// <summary>
	/// Gets a listing, economy reads price from here.
	/// </summary>
	[HttpGet("/i1/items/{assetId}")]
	public async Task<IActionResult> Get(long assetId)
	{
		if (!KeyOk()) return Key();
		var x = await _db.Items.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.AssetId == assetId);
		return x == null ? NotFound() : Ok(x);
	}

	/// <summary>
	/// Pages listings for the admin panel.
	/// </summary>
	[HttpGet("/i1/items")]
	public async Task<IActionResult> List([FromQuery] string? keyword, [FromQuery] int? assetTypeId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
	{
		if (!KeyOk()) return Key();
		pageSize = Math.Clamp(pageSize, 1, 200);
		var q = _db.Items.IgnoreQueryFilters().AsQueryable();
		if (!string.IsNullOrWhiteSpace(keyword))
		{
			var kw = keyword.Trim();
			q = long.TryParse(kw, out var id) ? q.Where(x => x.AssetId == id || x.Name.Contains(kw)) : q.Where(x => x.Name.Contains(kw));
		}
		if (assetTypeId != null) q = q.Where(x => x.AssetTypeId == assetTypeId);
		var total = await q.CountAsync();
		var rows = await q.OrderByDescending(x => x.Updated).Skip((Math.Max(1, page) - 1) * pageSize).Take(pageSize).ToListAsync();
		return Ok(new { total, data = rows });
	}

	/// <summary>
	/// Unlists an item. The asset itself stays.
	/// </summary>
	[HttpDelete("/i1/items/{assetId}")]
	public async Task<IActionResult> Delete(long assetId)
	{
		if (!KeyOk()) return Key();
		var x = await _db.Items.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.AssetId == assetId);
		if (x != null) { _db.Items.Remove(x); await _db.SaveChangesAsync(); }
		return Ok(new { });
	}

	/// <summary>
	/// Records a sale. Takes stock atomically, 409 when sold out.
	/// </summary>
	[HttpPost("/i1/items/{assetId}/sold")]
	public async Task<IActionResult> Sold(long assetId)
	{
		if (!KeyOk()) return Key();
		// one statement so two buyers cant both take the last copy
		var n = await _db.Database.ExecuteSqlInterpolatedAsync(
			$"UPDATE Items SET Sales = Sales + 1, Stock = CASE WHEN Stock IS NULL THEN NULL ELSE Stock - 1 END WHERE AssetId = {assetId} AND (Stock IS NULL OR Stock > 0)");
		if (n == 0) return Conflict(new { errors = new[] { new { code = 0, message = "Sold out." } } });
		var x = await _db.Items.IgnoreQueryFilters().AsNoTracking().FirstAsync(i => i.AssetId == assetId);
		return Ok(new { sales = x.Sales, stock = x.Stock, serial = x.Sales });
	}

	/// <summary>
	/// Rolls back a sale when the grant fails.
	/// </summary>
	[HttpPost("/i1/items/{assetId}/unsold")]
	public async Task<IActionResult> Unsold(long assetId)
	{
		if (!KeyOk()) return Key();
		await _db.Database.ExecuteSqlInterpolatedAsync(
			$"UPDATE Items SET Sales = Sales - 1, Stock = CASE WHEN Stock IS NULL THEN NULL ELSE Stock + 1 END WHERE AssetId = {assetId} AND Sales > 0");
		return Ok(new { });
	}
}
