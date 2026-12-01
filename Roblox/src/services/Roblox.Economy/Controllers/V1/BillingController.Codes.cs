using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Economy.Database.Models;

namespace Roblox.Economy.Controllers;

/// <summary>
/// Promo codes and toy codes, redeemed in the same box as Roblox Cards (/v1/gamecard/redeem).
/// Site flags: FFlagPromoCodesEnabled, FFlagToyCodesEnabled (checked here: the kind of code is only known after the lookup).
/// </summary>
public partial class BillingController
{
	public const int MaxCodeItems = 10;

	// toy codes look like card codes but hash differently, so one can never be taken for the other
	public static string ToyHash(string normalized) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("rophix-toy:" + normalized)));

	public record Reward(long AssetId, string Name);

	private Task<List<CodeItem>> ItemsAsync(string owner, long ownerId) =>
		_db.CodeItems.AsNoTracking().Where(x => x.Owner == owner && x.OwnerId == ownerId).OrderBy(x => x.Id).ToListAsync();

	private async Task<bool> OwnsAsync(long userId, long assetId)
	{
		var (st, doc) = await _calls.CallAsync("inventory", "GET", "/i1/ownerships/check?userId=" + userId + "&assetId=" + assetId);
		using (doc) return st == 200 && doc != null && doc.RootElement.TryGetProperty("owns", out var o) && o.ValueKind == JsonValueKind.True;
	}

	// nothing to give: no Robux and the user has every item already (checked before a code is used up)
	private async Task<bool> NothingToGiveAsync(long userId, long robux, List<CodeItem> items)
	{
		if (robux > 0 || items.Count == 0) return false;
		foreach (var i in items) if (!await OwnsAsync(userId, i.AssetId)) return false;
		return true;
	}

	// items go out after the code is claimed; ones the user already has are skipped (each item once per account)
	private async Task<(List<Reward> given, List<Reward> owned)> GrantItemsAsync(long userId, List<CodeItem> items, string source)
	{
		var given = new List<Reward>();
		var owned = new List<Reward>();
		foreach (var i in items)
		{
			if (await OwnsAsync(userId, i.AssetId)) { owned.Add(new(i.AssetId, i.Name)); continue; }
			var (st, doc) = await _calls.CallAsync("inventory", "POST", "/i1/ownerships", new { userId, assetId = i.AssetId, assetTypeId = i.AssetTypeId, name = i.Name, limited = false });
			doc?.Dispose();
			if (st == 200) given.Add(new(i.AssetId, i.Name));
			else HttpContext.RequestServices.GetRequiredService<ILogger<BillingController>>()
				.LogError("{Source}: could not give asset {AssetId} to user {UserId} (inventory answered {Status})", source, i.AssetId, userId, st);
		}
		return (given, owned);
	}

	private async Task AddRobuxAsync(long userId, long robux, string agent, DateTime now)
	{
		await GroupFunds.CreditUserAsync(_db, userId, robux);
		_db.Transactions.Add(new EconomyTransaction
		{
			UserId = userId, Created = now, Type = "CurrencyPurchase", Amount = robux, CurrencyType = "Robux",
			AgentType = "User", AgentId = 1, AgentName = agent, ItemName = robux + " Rophux"
		});
	}

	private static string Said(long robux, List<Reward> given)
	{
		var parts = new List<string>();
		if (robux > 0) parts.Add($"{robux:N0} Rophux");
		parts.AddRange(given.Select(g => g.Name));
		return parts.Count == 0 ? "You redeemed the code." : "You redeemed " + string.Join(", ", parts) + ".";
	}

	private async Task<IActionResult> RewardAsync(string kind, long userId, long robux, List<Reward> given, List<Reward> owned)
	{
		var balance = await CreditAsync(userId);
		return Ok(new
		{
			kind, balance = balance / 100.0, balanceText = Dollars(balance), currencyCode = "USD", creditAdded = 0.0, robuxAdded = robux,
			items = given.Select(g => new { assetId = g.AssetId, name = g.Name }),
			alreadyOwned = owned.Select(g => new { assetId = g.AssetId, name = g.Name }),
			successMsg = Said(robux, given)
		});
	}

	private async Task<IActionResult> RedeemToyAsync(long me, string hash)
	{
		if (!await _calls.FlagOnAsync("FFlagToyCodesEnabled")) return StatusCode(403, Err(5, "Toy codes are turned off right now."));
		var now = DateTime.UtcNow;
		var toy = await _db.ToyCodes.AsNoTracking().FirstAsync(x => x.CodeHash == hash);
		var batch = await _db.ToyCodeBatches.AsNoTracking().FirstAsync(x => x.Id == toy.BatchId);
		if (toy.RedeemedBy != null) return BadRequest(Err(2, "This code has already been redeemed."));
		if (toy.Disabled || batch.Expires <= now) return BadRequest(Err(3, "This code can't be redeemed anymore."));
		var items = await ItemsAsync("Toy", batch.Id);
		if (await NothingToGiveAsync(me, batch.Robux, items)) return BadRequest(Err(4, "You already own everything this code gives."));

		await using (var tx = await _db.Database.BeginTransactionAsync())
		{
			var claimed = await _db.Database.ExecuteSqlInterpolatedAsync($"""
				UPDATE ToyCodes SET RedeemedBy = {me}, Redeemed = {now} WHERE Id = {toy.Id} AND RedeemedBy IS NULL AND Disabled = 0
				""");
			if (claimed == 0) return BadRequest(Err(2, "This code has already been redeemed."));
			if (batch.Robux > 0) await AddRobuxAsync(me, batch.Robux, "Toy Code", now);
			await _db.SaveChangesAsync();
			await tx.CommitAsync();
		}
		var (given, owned) = await GrantItemsAsync(me, items, "toy code " + toy.Id);
		return await RewardAsync("ToyCode", me, batch.Robux, given, owned);
	}

	private async Task<IActionResult> RedeemPromoAsync(long me, PromoCode p)
	{
		if (!await _calls.FlagOnAsync("FFlagPromoCodesEnabled")) return StatusCode(403, Err(5, "Promo codes are turned off right now."));
		var now = DateTime.UtcNow;
		if (await _db.PromoCodeRedemptions.AnyAsync(x => x.PromoCodeId == p.Id && x.UserId == me)) return BadRequest(Err(2, "You've already redeemed this code."));
		if (p.Disabled || p.Expires <= now || p.Uses >= p.MaxUses) return BadRequest(Err(3, "This code can't be redeemed anymore."));
		var items = await ItemsAsync("Promo", p.Id);
		if (await NothingToGiveAsync(me, p.Robux, items)) return BadRequest(Err(4, "You already own everything this code gives."));

		await using (var tx = await _db.Database.BeginTransactionAsync())
		{
			_db.PromoCodeRedemptions.Add(new PromoCodeRedemption { PromoCodeId = p.Id, UserId = me, Created = now });
			try { await _db.SaveChangesAsync(); }
			catch (DbUpdateException) { return BadRequest(Err(2, "You've already redeemed this code.")); } // two at once
			// a use, if there's one left
			var used = await _db.Database.ExecuteSqlInterpolatedAsync($"""
				UPDATE PromoCodes SET Uses = Uses + 1
				WHERE Id = {p.Id} AND Disabled = 0 AND (Expires IS NULL OR Expires > {now}) AND (MaxUses IS NULL OR Uses < MaxUses)
				""");
			if (used == 0) return BadRequest(Err(3, "This code can't be redeemed anymore.")); // rolled back with the transaction
			if (p.Robux > 0) await AddRobuxAsync(me, p.Robux, "Promo Code", now);
			await _db.SaveChangesAsync();
			await tx.CommitAsync();
		}
		var (given, owned) = await GrantItemsAsync(me, items, "promo code " + p.Code);
		return await RewardAsync("PromoCode", me, p.Robux, given, owned);
	}

	// ---- the admin panel (Roblox.Admin CodesController)

	public class ItemBody { public long assetId { get; set; } public int assetTypeId { get; set; } public string? name { get; set; } }

	private static string? CheckRewards(long robux, List<ItemBody>? items)
	{
		items ??= new();
		if (robux < 0 || robux > 10_000_000) return "The Rophux amount is invalid.";
		if (items.Count > MaxCodeItems) return $"A code can give up to {MaxCodeItems} items.";
		if (items.Any(i => i.assetId <= 0 || i.assetTypeId <= 0)) return "An item is invalid.";
		if (items.Select(i => i.assetId).Distinct().Count() != items.Count) return "An item is in the list twice.";
		if (robux == 0 && items.Count == 0) return "Give some Rophux, an item, or both.";
		return null;
	}

	private void AddItems(string owner, long ownerId, List<ItemBody>? items)
	{
		foreach (var i in items ?? new())
			_db.CodeItems.Add(new CodeItem
			{
				Owner = owner, OwnerId = ownerId, AssetId = i.assetId, AssetTypeId = i.assetTypeId,
				Name = string.IsNullOrWhiteSpace(i.name) ? "Item " + i.assetId : i.name.Trim().Length > 100 ? i.name.Trim()[..100] : i.name.Trim()
			});
	}

	public class CreatePromoBody
	{
		public string? code { get; set; }
		public long robux { get; set; }
		public List<ItemBody>? items { get; set; }
		public int? maxUses { get; set; }
		public DateTime? expires { get; set; }
		public string? note { get; set; }
		public long createdBy { get; set; }
	}

	/// <summary>
	/// Makes a promo code (2 to 32 letters and digits, unique).
	/// </summary>
	[HttpPost("/i1/promo-codes")]
	public async Task<IActionResult> CreatePromo([FromBody] CreatePromoBody b)
	{
		if (!KeyOk()) return StatusCode(403, Err(0, "Invalid access key"));
		var code = Normalize(b.code);
		if (code.Length is < 2 or > 32) return BadRequest(Err(1, "A promo code is 2 to 32 letters and digits."));
		if (LooksLikeCardPin(code)) return BadRequest(Err(1, "That looks like a Rophix Card PIN. Pick another promo code."));
		if (b.maxUses is < 1) return BadRequest(Err(2, "Uses must be at least 1, or empty for no limit."));
		if (CheckRewards(b.robux, b.items) is { } bad) return BadRequest(Err(2, bad));
		if (await _db.PromoCodes.AnyAsync(x => x.Code == code)) return BadRequest(Err(3, "That promo code is taken."));
		var p = new PromoCode
		{
			Code = code, Robux = b.robux, MaxUses = b.maxUses, Expires = b.expires?.ToUniversalTime(),
			Note = string.IsNullOrWhiteSpace(b.note) ? null : b.note.Trim(), CreatedBy = b.createdBy, Created = DateTime.UtcNow
		};
		await using var tx = await _db.Database.BeginTransactionAsync();
		_db.PromoCodes.Add(p);
		try { await _db.SaveChangesAsync(); }
		catch (DbUpdateException) { return BadRequest(Err(3, "That promo code is taken.")); }
		AddItems("Promo", p.Id, b.items);
		await _db.SaveChangesAsync();
		await tx.CommitAsync();
		return Ok(new { id = p.Id, code = p.Code });
	}

	public class PromoChangeBody { public bool? disabled { get; set; } public int? maxUses { get; set; } public bool unlimited { get; set; } public DateTime? expires { get; set; } public bool noExpiry { get; set; } }

	/// <summary>
	/// Turns a promo code off or on, or changes its uses or expiry.
	/// </summary>
	[HttpPost("/i1/promo-codes/{id:long}")]
	public async Task<IActionResult> ChangePromo(long id, [FromBody] PromoChangeBody b)
	{
		if (!KeyOk()) return StatusCode(403, Err(0, "Invalid access key"));
		var p = await _db.PromoCodes.FirstOrDefaultAsync(x => x.Id == id);
		if (p == null) return NotFound(Err(1, "The promo code does not exist."));
		if (b.disabled != null) p.Disabled = b.disabled.Value;
		if (b.unlimited) p.MaxUses = null;
		else if (b.maxUses != null)
		{
			if (b.maxUses < 1) return BadRequest(Err(2, "Uses must be at least 1, or empty for no limit."));
			p.MaxUses = b.maxUses;
		}
		if (b.noExpiry) p.Expires = null;
		else if (b.expires != null) p.Expires = b.expires.Value.ToUniversalTime();
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	public class CreateToyBody
	{
		public int count { get; set; } = 1;
		public long robux { get; set; }
		public List<ItemBody>? items { get; set; }
		public DateTime? expires { get; set; }
		public string? note { get; set; }
		public long createdBy { get; set; }
	}

	/// <summary>
	/// Makes a batch of toy codes. The codes are in this answer only.
	/// </summary>
	[HttpPost("/i1/toy-codes")]
	public async Task<IActionResult> CreateToys([FromBody] CreateToyBody b)
	{
		if (!KeyOk()) return StatusCode(403, Err(0, "Invalid access key"));
		if (b.count is < 1 or > 1000) return BadRequest(Err(1, "Make between 1 and 1000 codes at a time."));
		if (CheckRewards(b.robux, b.items) is { } bad) return BadRequest(Err(2, bad));
		var now = DateTime.UtcNow;
		var batch = new ToyCodeBatch
		{
			Batch = "toy-" + now.ToString("yyyyMMdd-HHmmss") + "-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(2)).ToLowerInvariant(),
			Robux = b.robux, Count = b.count, Note = string.IsNullOrWhiteSpace(b.note) ? null : b.note.Trim(),
			Expires = b.expires?.ToUniversalTime(), CreatedBy = b.createdBy, Created = now
		};
		await using var tx = await _db.Database.BeginTransactionAsync();
		_db.ToyCodeBatches.Add(batch);
		await _db.SaveChangesAsync();
		AddItems("Toy", batch.Id, b.items);
		var codes = new List<(ToyCode row, string code)>();
		for (var i = 0; i < b.count; i++)
		{
			var code = NewCode();
			var n = Normalize(code);
			codes.Add((new ToyCode { BatchId = batch.Id, CodeHash = ToyHash(n), CodeHint = n[^4..] }, code));
		}
		_db.ToyCodes.AddRange(codes.Select(c => c.row));
		await _db.SaveChangesAsync();
		await tx.CommitAsync();
		return Ok(new { batch = batch.Batch, batchId = batch.Id, robux = batch.Robux, items = (b.items ?? new()).Select(i => new { i.assetId, i.name }), codes = codes.Select(c => new { id = c.row.Id, code = c.code }) });
	}

	/// <summary>
	/// Turns one toy code off or back on. A redeemed code stays redeemed.
	/// </summary>
	[HttpPost("/i1/toy-codes/{id:long}/disabled")]
	public async Task<IActionResult> SetToyDisabled(long id, [FromBody] DisableBody b)
	{
		if (!KeyOk()) return StatusCode(403, Err(0, "Invalid access key"));
		var n = await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ToyCodes SET Disabled = {b.disabled} WHERE Id = {id}");
		return n == 0 ? NotFound(Err(1, "The code does not exist.")) : Ok(new { });
	}

	/// <summary>
	/// Turns every unused code of a batch off.
	/// </summary>
	[HttpPost("/i1/toy-codes/batches/{batchId:long}/disable")]
	public async Task<IActionResult> DisableToyBatch(long batchId)
	{
		if (!KeyOk()) return StatusCode(403, Err(0, "Invalid access key"));
		var n = await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ToyCodes SET Disabled = 1 WHERE BatchId = {batchId} AND RedeemedBy IS NULL AND Disabled = 0");
		return Ok(new { disabled = n });
	}
}
