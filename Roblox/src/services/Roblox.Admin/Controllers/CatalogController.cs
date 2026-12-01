using Dapper;
using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;
using System.Text.Json;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Avatar shop listings and bundles.
/// </summary>
public class CatalogController : AdminBase
{
	private readonly Internal _i;
	private readonly Sql _sql;

	public CatalogController(Internal i, Sql sql)
	{
		_i = i;
		_sql = sql;
	}

	[HttpGet("items")]
	[Perm("catalog.view")]
	public async Task<IActionResult> Items([FromQuery] string? keyword, [FromQuery] int? assetTypeId, [FromQuery] string? filter, [FromQuery] string? sort,
		[FromQuery] int page = 1, [FromQuery] int pageSize = 50)
	{
		pageSize = Math.Clamp(pageSize, 10, 200);
		var where = new List<string>();
		var kw = (keyword ?? "").Trim();
		if (kw != "") where.Add(long.TryParse(kw, out _) ? "(AssetId = @id OR Name LIKE @kw)" : "Name LIKE @kw");
		if (assetTypeId != null) where.Add("AssetTypeId = @assetTypeId");
		where.Add(filter switch
		{
			"onsale" => "IsForSale = 1",
			"offsale" => "IsForSale = 0",
			"limited" => "(IsLimited = 1 OR IsLimitedUnique = 1)",
			"featured" => "IsFeatured = 1",
			"free" => "PriceRobux = 0 AND IsForSale = 1",
			_ => "1 = 1"
		});
		var order = sort switch { "sales" => "Sales DESC", "price" => "PriceRobux DESC", "name" => "Name ASC", "updated" => "Updated DESC", _ => "Created DESC, AssetId DESC" };
		var p = new { id = long.TryParse(kw, out var n) ? n : 0, kw = "%" + kw + "%", assetTypeId, skip = (Math.Max(1, page) - 1) * pageSize, take = pageSize };
		var w = " WHERE " + string.Join(" AND ", where);
		using var c = _sql.Open("catalog");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Items" + w, p);
		var rows = await c.QueryAsync("SELECT AssetId, Name, AssetTypeId, CreatorId, CreatorType, PriceRobux, IsForSale, IsLimited, IsLimitedUnique, Stock, Sales, IsFeatured, OffSaleDeadline, Created, Updated FROM Items"
			+ w + " ORDER BY " + order + " OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", p);
		return Ok(new { total, data = rows });
	}

	[HttpGet("items/{assetId:long}")]
	[Perm("catalog.view")]
	public async Task<IActionResult> Item(long assetId)
	{
		var r = await _i.GetAsync("catalog", "/i1/items/" + assetId);
		if (!r.Ok) return Pass(r);
		var stats = (await _sql.TryQueryAsync("economy", "SELECT AssetStock, Sales, NumberRemaining, RecentAveragePrice, OriginalPrice FROM AssetStats WHERE AssetId = @assetId", new { assetId })).FirstOrDefault();
		var resellers = await _sql.TryScalarAsync<int>("economy", "SELECT COUNT(*) FROM ResaleListings WHERE AssetId = @assetId", new { assetId });
		var revenue = await _sql.TryScalarAsync<long>("economy", "SELECT ISNULL(SUM(-Amount), 0) FROM Transactions WHERE ItemId = @assetId AND Type = 'Purchase'", new { assetId });
		var favorites = await _sql.TryScalarAsync<int>("catalog", "SELECT COUNT(*) FROM Favorites WHERE TargetType = 'Asset' AND TargetId = @assetId", new { assetId });
		return Ok(new { item = r.Body, stats, resellers, revenue, favorites });
	}

	/// <summary>
	/// Creates or edits a listing. The asset must exist.
	/// </summary>
	[HttpPut("items/{assetId:long}")]
	[Perm("catalog.edit")]
	public async Task<IActionResult> SaveItem(long assetId, [FromBody] JsonElement body)
	{
		if (!(await _i.GetAsync("assetdelivery", "/i1/assets/" + assetId)).Ok) return Bad("Asset " + assetId + " does not exist, upload or import it first.");
		var before = await _i.GetAsync("catalog", "/i1/items/" + assetId);
		if (before.Ok) Audit(new { before = before.Body });
		return Pass(await _i.CallAsync("catalog", "PUT", "/i1/items/" + assetId, body));
	}

	[HttpDelete("items/{assetId:long}")]
	[Perm("catalog.edit")]
	public async Task<IActionResult> DeleteItem(long assetId)
	{
		var before = await _i.GetAsync("catalog", "/i1/items/" + assetId);
		if (before.Ok) Audit(new { before = before.Body });
		return Pass(await _i.CallAsync("catalog", "DELETE", "/i1/items/" + assetId));
	}

	// --- bundles

	[HttpGet("bundles")]
	[Perm("catalog.view")]
	public async Task<IActionResult> Bundles([FromQuery] string? keyword, [FromQuery] int page = 1)
	{
		var take = 50;
		var kw = (keyword ?? "").Trim();
		var w = kw == "" ? "" : " WHERE Name LIKE @kw OR CAST(Id AS nvarchar(20)) = @raw";
		var p = new { kw = "%" + kw + "%", raw = kw, skip = (Math.Max(1, page) - 1) * take, take };
		using var c = _sql.Open("catalog");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Bundles" + w, p);
		var rows = await c.QueryAsync("SELECT b.Id, b.Name, b.BundleType, b.PriceRobux, b.IsForSale, b.Created, (SELECT COUNT(*) FROM BundleItems i WHERE i.BundleId = b.Id) AS Items, (SELECT COUNT(*) FROM BundlePurchases x WHERE x.BundleId = b.Id) AS Sales FROM Bundles b"
			+ w.Replace("Name", "b.Name").Replace("CAST(Id", "CAST(b.Id") + " ORDER BY b.Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", p);
		return Ok(new { total, data = rows });
	}

	[HttpGet("bundles/{bundleId:long}")]
	[Perm("catalog.view")]
	public async Task<IActionResult> Bundle(long bundleId) => Pass(await _i.GetAsync("catalog", "/i1/bundles/" + bundleId));

	public class NewBundleBody
	{
		public string? name { get; set; }
		public string? description { get; set; }
		public string? bundleType { get; set; }
		public int priceRobux { get; set; }
		public bool isForSale { get; set; }
		public List<long>? assetIds { get; set; }
	}

	/// <summary>
	/// Creates a bundle from stored assets, made by the importer's creator account (Importer:CreatorId).
	/// </summary>
	[HttpPost("bundles")]
	[Perm("bundles.edit")]
	public async Task<IActionResult> CreateBundle([FromBody] NewBundleBody b, [FromServices] IConfiguration config)
	{
		var name = (b.name ?? "").Trim();
		if (name.Length == 0) return Bad("Name is required.");
		if (name.Length > 100) return Bad("Name is too long.");
		if (b.priceRobux < 0) return Bad("Price can't be negative.");
		var type = b.bundleType is "AnimationPack" ? "AnimationPack" : "BodyParts";
		var ids = (b.assetIds ?? new()).Where(x => x > 0).Distinct().ToList();
		if (ids.Count == 0) return Bad("Add at least one asset.");
		if (ids.Count > 50) return Bad("A bundle can hold at most 50 assets.");

		var items = new List<object>();
		foreach (var id in ids)
		{
			var a = await _i.GetAsync("assetdelivery", "/i1/assets/" + id);
			if (!a.Ok || a.Body is not { } ab) return Bad("Asset " + id + " does not exist, upload or import it first.");
			var typeId = ab.TryGetProperty("assetTypeId", out var tv) && tv.ValueKind == JsonValueKind.Number ? tv.GetInt32() : 0;
			var itemName = ab.TryGetProperty("name", out var nv) && nv.ValueKind == JsonValueKind.String ? nv.GetString() ?? "" : "";
			if (typeId > 62) return Bad("Asset " + id + " is type " + typeId + ", newer than 2021 clients.");
			items.Add(new { assetId = id, name = itemName, type = "Asset", assetTypeId = typeId });
		}

		var made = await _i.CallAsync("catalog", "POST", "/i1/bundles", new
		{
			name,
			description = b.description ?? "",
			bundleType = type,
			creatorId = config.GetValue("Importer:CreatorId", 1L),
			creatorType = 0,
			priceRobux = b.priceRobux,
			isForSale = b.isForSale,
			items
		});
		if (!made.Ok) return Pass(made);
		var bundleId = made.Body is { } mb && mb.TryGetProperty("bundleId", out var bv) && bv.ValueKind == JsonValueKind.Number ? bv.GetInt64() : 0;
		if (bundleId > 0) await _i.PostAsync("thumbnails", "/i1/cache/prerender", new { kind = "Bundle", id = bundleId, drop = true });
		Audit(new { bundleId, name, assetIds = ids });
		return Ok(new { bundleId });
	}

	public class BundleSaleBody { public bool isForSale { get; set; } public int? priceRobux { get; set; } }

	[HttpPatch("bundles/{bundleId:long}")]
	[Perm("bundles.edit")]
	public async Task<IActionResult> EditBundle(long bundleId, [FromBody] BundleSaleBody b)
	{
		var before = (await _sql.QueryAsync("catalog", "SELECT IsForSale, PriceRobux FROM Bundles WHERE Id = @bundleId", new { bundleId })).FirstOrDefault();
		if (before == null) return Missing("Bundle not found.");
		if (b.priceRobux is < 0) return Bad("Price can't be negative.");
		await _sql.ExecAsync("catalog", "UPDATE Bundles SET IsForSale = @s, PriceRobux = ISNULL(@price, PriceRobux), Updated = SYSUTCDATETIME() WHERE Id = @bundleId",
			new { s = b.isForSale, price = b.priceRobux, bundleId });
		Audit(new { before = new { isForSale = (bool)before.IsForSale, priceRobux = (long)before.PriceRobux } });
		return Ok(new { });
	}

	[HttpDelete("bundles/{bundleId:long}")]
	[Perm("bundles.edit")]
	public async Task<IActionResult> DeleteBundle(long bundleId) => Pass(await _i.CallAsync("catalog", "DELETE", "/i1/bundles/" + bundleId));
}
