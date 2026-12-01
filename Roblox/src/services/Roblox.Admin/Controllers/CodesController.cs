using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Promo codes (custom code, many uses, each account once) and toy codes (generated, single use, made in batches like
/// gift cards). Both give Robux and/or items. Economy keeps them (BillingController.Codes.cs).
/// </summary>
public class CodesController : AdminBase
{
	private readonly Internal _i;
	private readonly Sql _sql;

	public CodesController(Internal i, Sql sql)
	{
		_i = i;
		_sql = sql;
	}

	private static string J(IEnumerable<long> ids) => JsonSerializer.Serialize(ids.Distinct());

	private async Task<Dictionary<long, string>> NamesAsync(IEnumerable<long> ids) =>
		(await _sql.TryQueryAsync("users", "SELECT Id, Username FROM Users WHERE Id IN (SELECT value FROM OPENJSON(@j))", new { j = J(ids) }))
			.ToDictionary(x => (long)x.Id, x => (string)x.Username);

	private async Task<ILookup<long, object>> ItemsAsync(System.Data.IDbConnection c, string owner, IEnumerable<long> ids) =>
		(await c.QueryAsync("SELECT OwnerId, AssetId, AssetTypeId, Name FROM CodeItems WHERE Owner = @owner AND OwnerId IN (SELECT value FROM OPENJSON(@j)) ORDER BY Id",
			new { owner, j = J(ids) }))
		.ToLookup(x => (long)x.OwnerId, x => (object)new { assetId = (long)x.AssetId, assetTypeId = (int)x.AssetTypeId, name = (string)x.Name });

	// what the admin typed (asset ids) -> what economy stores with each code (type and name, so redeeming needs no lookups)
	private async Task<(List<object>? items, string? error)> ResolveAsync(long[]? ids)
	{
		var list = new List<object>();
		foreach (var id in (ids ?? Array.Empty<long>()).Distinct())
		{
			var r = await _i.GetAsync("assetdelivery", "/i1/assets/" + id);
			if (!r.Ok || r.Body is not { } a) return (null, "Asset " + id + " does not exist.");
			list.Add(new { assetId = id, assetTypeId = a.GetProperty("assetTypeId").GetInt32(), name = a.GetProperty("name").GetString() });
		}
		return (list, null);
	}

	/// <summary>
	/// An item's name and type, for the "gives" field of the code forms.
	/// </summary>
	[HttpGet("codes/asset/{assetId:long}")]
	[Perm("promocodes.manage", "toycodes.create")]
	public async Task<IActionResult> Asset(long assetId)
	{
		var r = await _i.GetAsync("assetdelivery", "/i1/assets/" + assetId);
		if (!r.Ok || r.Body is not { } a) return Missing("Asset " + assetId + " does not exist.");
		return Ok(new { assetId, name = a.GetProperty("name").GetString(), assetTypeId = a.GetProperty("assetTypeId").GetInt32() });
	}

	// ---- promo codes

	/// <summary>
	/// Promo codes, newest first, with what they give and how often they were used.
	/// </summary>
	[HttpGet("promocodes")]
	[Perm("promocodes.view")]
	public async Task<IActionResult> Promos([FromQuery] string? search)
	{
		var s = (search ?? "").Trim();
		using var c = _sql.Open("economy");
		var rows = (await c.QueryAsync("""
			SELECT TOP 500 p.*, (SELECT MAX(r.Created) FROM PromoCodeRedemptions r WHERE r.PromoCodeId = p.Id) AS LastUsed FROM PromoCodes p
			WHERE @s = '' OR p.Code LIKE @like OR p.Note LIKE @like ORDER BY p.Id DESC
			""", new { s, like = "%" + s + "%" })).ToList();
		var items = await ItemsAsync(c, "Promo", rows.Select(r => (long)r.Id));
		var names = await NamesAsync(rows.Select(r => (long)r.CreatedBy));
		var now = DateTime.UtcNow;
		return Ok(new
		{
			data = rows.Select(r => new
			{
				id = (long)r.Id, code = (string)r.Code, robux = (long)r.Robux, items = items[(long)r.Id], maxUses = (int?)r.MaxUses, uses = (int)r.Uses,
				expires = (DateTime?)r.Expires, disabled = (bool)r.Disabled, note = (string?)r.Note, lastUsed = (DateTime?)r.LastUsed,
				createdBy = (long)r.CreatedBy, createdByName = names.GetValueOrDefault((long)r.CreatedBy), created = (DateTime)r.Created,
				status = (bool)r.Disabled ? "Disabled" : r.Expires != null && (DateTime)r.Expires <= now ? "Expired"
					: r.MaxUses != null && (int)r.Uses >= (int)r.MaxUses ? "UsedUp" : "Active"
			})
		});
	}

	/// <summary>
	/// Who redeemed a promo code.
	/// </summary>
	[HttpGet("promocodes/{id:long}/redemptions")]
	[Perm("promocodes.view")]
	public async Task<IActionResult> PromoRedemptions(long id, [FromQuery] int page = 1)
	{
		const int take = 50;
		using var c = _sql.Open("economy");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM PromoCodeRedemptions WHERE PromoCodeId = @id", new { id });
		var rows = (await c.QueryAsync<(long UserId, DateTime Created)>("SELECT UserId, Created FROM PromoCodeRedemptions WHERE PromoCodeId = @id ORDER BY Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY",
			new { id, skip = (Math.Max(1, page) - 1) * take, take })).ToList();
		var names = await NamesAsync(rows.Select(r => r.UserId));
		return Ok(new { total, data = rows.Select(r => new { userId = r.UserId, userName = names.GetValueOrDefault(r.UserId), created = r.Created }) });
	}

	public class PromoBody
	{
		public string? code { get; set; }
		public long robux { get; set; }
		public long[]? assetIds { get; set; }
		public int? maxUses { get; set; }
		public DateTime? expires { get; set; }
		public string? note { get; set; }
	}

	[HttpPost("promocodes")]
	[Perm("promocodes.manage")]
	public async Task<IActionResult> CreatePromo([FromBody] PromoBody b)
	{
		var (items, error) = await ResolveAsync(b.assetIds);
		if (error != null) return Bad(error);
		var r = await _i.PostAsync("economy", "/i1/promo-codes", new { b.code, b.robux, items, b.maxUses, b.expires, b.note, createdBy = AdminId });
		if (r.Status == 200 && r.Body is { } body)
		{
			AuditTarget("promocode", body.GetProperty("id").GetInt64());
			Audit(new { b.code, b.robux, b.assetIds, b.maxUses, b.expires, b.note });
		}
		return Pass(r);
	}

	public class PromoChangeBody { public bool? disabled { get; set; } public int? maxUses { get; set; } public bool unlimited { get; set; } public DateTime? expires { get; set; } public bool noExpiry { get; set; } }

	[HttpPost("promocodes/{id:long}")]
	[Perm("promocodes.manage")]
	public async Task<IActionResult> ChangePromo(long id, [FromBody] PromoChangeBody b)
	{
		AuditTarget("promocode", id);
		Audit(b);
		return Pass(await _i.PostAsync("economy", "/i1/promo-codes/" + id, b));
	}

	// ---- toy codes

	/// <summary>
	/// Toy code batches, newest first, with how many of each were redeemed.
	/// </summary>
	[HttpGet("toycodes/batches")]
	[Perm("toycodes.view")]
	public async Task<IActionResult> ToyBatches([FromQuery] int page = 1)
	{
		const int take = 50;
		using var c = _sql.Open("economy");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ToyCodeBatches");
		var rows = (await c.QueryAsync("""
			SELECT b.*, (SELECT COUNT(*) FROM ToyCodes t WHERE t.BatchId = b.Id AND t.RedeemedBy IS NOT NULL) AS Redeemed,
			            (SELECT COUNT(*) FROM ToyCodes t WHERE t.BatchId = b.Id AND t.RedeemedBy IS NULL AND t.Disabled = 1) AS OffCount
			FROM ToyCodeBatches b ORDER BY b.Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY
			""", new { skip = (Math.Max(1, page) - 1) * take, take })).ToList();
		var items = await ItemsAsync(c, "Toy", rows.Select(r => (long)r.Id));
		var names = await NamesAsync(rows.Select(r => (long)r.CreatedBy));
		var stats = await c.QueryFirstAsync("""
			SELECT COUNT(*) AS codes, SUM(CASE WHEN RedeemedBy IS NOT NULL THEN 1 ELSE 0 END) AS redeemed,
			       ISNULL(SUM(CASE WHEN t.RedeemedBy IS NOT NULL THEN b.Robux END), 0) AS robuxRedeemed
			FROM ToyCodes t JOIN ToyCodeBatches b ON b.Id = t.BatchId
			""");
		return Ok(new
		{
			total, stats,
			data = rows.Select(r => new
			{
				id = (long)r.Id, batch = (string)r.Batch, robux = (long)r.Robux, items = items[(long)r.Id], count = (int)r.Count, redeemed = (int)r.Redeemed, off = (int)r.OffCount,
				expires = (DateTime?)r.Expires, note = (string?)r.Note, createdBy = (long)r.CreatedBy, createdByName = names.GetValueOrDefault((long)r.CreatedBy), created = (DateTime)r.Created
			})
		});
	}

	/// <summary>
	/// The codes of one batch (last 4 only) and who redeemed them.
	/// </summary>
	[HttpGet("toycodes/batches/{batchId:long}")]
	[Perm("toycodes.view")]
	public async Task<IActionResult> ToyBatch(long batchId, [FromQuery] string? search, [FromQuery] int page = 1)
	{
		const int take = 100;
		var s = new string((search ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
		long.TryParse(s, out var sid);
		var w = "WHERE BatchId = @batchId" + (s.Length > 0 ? " AND (CodeHint = @hint" + (sid > 0 ? " OR RedeemedBy = @sid OR Id = @sid" : "") + ")" : "");
		var p = new { batchId, hint = s.Length >= 4 ? s[^4..] : s, sid, skip = (Math.Max(1, page) - 1) * take, take };
		using var c = _sql.Open("economy");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ToyCodes " + w, p);
		var rows = (await c.QueryAsync("SELECT Id, CodeHint, Disabled, RedeemedBy, Redeemed FROM ToyCodes " + w + " ORDER BY Id OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", p)).ToList();
		var names = await NamesAsync(rows.Where(r => r.RedeemedBy != null).Select(r => (long)r.RedeemedBy));
		return Ok(new
		{
			total,
			data = rows.Select(r => new
			{
				id = (long)r.Id, codeHint = (string)r.CodeHint, disabled = (bool)r.Disabled, redeemedBy = (long?)r.RedeemedBy,
				redeemedByName = r.RedeemedBy == null ? null : names.GetValueOrDefault((long)r.RedeemedBy), redeemed = (DateTime?)r.Redeemed
			})
		});
	}

	public class ToyBody
	{
		public int count { get; set; } = 1;
		public long robux { get; set; }
		public long[]? assetIds { get; set; }
		public DateTime? expires { get; set; }
		public string? note { get; set; }
	}

	/// <summary>
	/// Makes a batch of toy codes and answers with them (shown once: only their hashes are kept).
	/// </summary>
	[HttpPost("toycodes")]
	[Perm("toycodes.create")]
	public async Task<IActionResult> CreateToys([FromBody] ToyBody b)
	{
		var (items, error) = await ResolveAsync(b.assetIds);
		if (error != null) return Bad(error);
		var r = await _i.PostAsync("economy", "/i1/toy-codes", new { b.count, b.robux, items, b.expires, b.note, createdBy = AdminId });
		if (r.Status == 200 && r.Body is { } body)
		{
			AuditTarget("toycodes", body.GetProperty("batch").GetString()!);
			Audit(new { b.count, b.robux, b.assetIds, b.expires, b.note }); // never the codes
		}
		return Pass(r);
	}

	public class DisableBody { public bool disabled { get; set; } }

	[HttpPost("toycodes/{id:long}/disabled")]
	[Perm("toycodes.manage")]
	public async Task<IActionResult> DisableToy(long id, [FromBody] DisableBody b)
	{
		AuditTarget("toycode", id);
		Audit(new { b.disabled });
		return Pass(await _i.PostAsync("economy", "/i1/toy-codes/" + id + "/disabled", new { b.disabled }));
	}

	[HttpPost("toycodes/batches/{batchId:long}/disable")]
	[Perm("toycodes.manage")]
	public async Task<IActionResult> DisableToyBatch(long batchId)
	{
		AuditTarget("toycodes", batchId);
		return Pass(await _i.PostAsync("economy", "/i1/toy-codes/batches/" + batchId + "/disable", new { }));
	}
}
