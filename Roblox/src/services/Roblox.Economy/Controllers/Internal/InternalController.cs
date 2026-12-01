using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Economy.Database;

namespace Roblox.Economy.Controllers;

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

	private bool Open()
	{
		if (string.IsNullOrEmpty(_key)) return false;
		return string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);
	}

	private IActionResult Key() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

	/// <summary>
	/// Cheapest resale listing per asset, catalog cards show it as the limited price.
	/// </summary>
	[HttpGet("/i1/lowest-prices")]
	public async Task<IActionResult> LowestPrices([FromQuery] string? assetIds)
	{
		if (!Open()) return Key();
		var ids = (assetIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
			.Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(200).ToList();
		var rows = await _db.ResaleListings.AsNoTracking().Where(x => ids.Contains(x.AssetId))
			.GroupBy(x => x.AssetId).Select(g => new { assetId = g.Key, price = g.Min(x => x.Price) }).ToListAsync();
		return Ok(new { data = rows });
	}

	/// <summary>
	/// Every asset with at least one resale listing, search counts those limiteds as available.
	/// </summary>
	[HttpGet("/i1/listed-assets")]
	public async Task<IActionResult> ListedAssets()
	{
		if (!Open()) return Key();
		return Ok(new { data = await _db.ResaleListings.AsNoTracking().Select(x => x.AssetId).Distinct().ToListAsync() });
	}

	/// <summary>
	/// Gets a balance.
	/// </summary>
	[HttpGet("/i1/balances/{userId}")]
	public async Task<IActionResult> Balance(long userId)
	{
		if (!Open()) return Key();
		var b = await _db.Balances.FindAsync(userId);
		return Ok(new { robux = b?.Robux ?? 0 });
	}

	public class AmountBody
	{
		public long amount { get; set; }
		// optional, what was bought (bundles), shown on the transactions page
		public long? itemId { get; set; }
		public string? itemName { get; set; }
		public string? itemType { get; set; }
		// who sold it, the transactions page source. user sellers get the creator cut like assets
		public long? sellerId { get; set; }
		public string? sellerType { get; set; }
		// bought inside someone's game: its owner (economy's purchase worked it out), gets the 10% affiliate share
		public long? affiliateId { get; set; }
		public string? affiliateType { get; set; }
	}

	/// <summary>
	/// Deducts robux. 400 when short.
	/// </summary>
	[HttpPost("/i1/balances/{userId}/deduct")]
	public async Task<IActionResult> Deduct(long userId, [FromBody] AmountBody body)
	{
		if (!Open()) return Key();
		if (body.amount <= 0) return new BadRequestObjectResult(new { errors = new[] { new { code = 0, message = "Invalid amount." } } });
		await using var tx = await _db.Database.BeginTransactionAsync();
		if (!await GroupFunds.DebitUserAsync(_db, userId, body.amount)) // atomic: never spends the same robux twice
			return new BadRequestObjectResult(new { errors = new[] { new { code = 0, message = "Insufficient funds." } } });
		var now = DateTime.UtcNow;
		var seller = body.sellerId > 0 ? body.sellerId : null;
		var sellerType = seller == null ? null : body.sellerType == "Group" ? "Group" : "User";
		_db.Transactions.Add(new Database.Models.EconomyTransaction
		{
			UserId = userId, Created = now, Type = "Purchase",
			Amount = -body.amount, CurrencyType = "Robux",
			AgentType = sellerType, AgentId = seller,
			ItemId = body.itemId, ItemName = body.itemName, ItemType = body.itemType
		});
		if (seller != null)
		{
			var affiliate = body.affiliateId > 0 ? new Party(body.affiliateId.Value, body.affiliateType == "Group") : null;
			await Payouts.PayAsync(_db, userId, new Party(seller.Value, sellerType == "Group"), affiliate, body.amount, body.itemId, body.itemName, body.itemType, now);
		}
		await _db.SaveChangesAsync();
		await tx.CommitAsync();
		return Ok(new { robux = await GroupFunds.UserRobuxAsync(_db, userId) });
	}

	public class CreditBody
	{
		public long amount { get; set; }
		public string? reason { get; set; }
		public string? type { get; set; } // transaction type, admin grants when empty (AdRefund for sponsored ad escrow)
	}

	/// <summary>
	/// Adds or removes robux (negative amount), admin grants. Never goes below zero.
	/// </summary>
	[HttpPost("/i1/balances/{userId}/credit")]
	public async Task<IActionResult> Credit(long userId, [FromBody] CreditBody body)
	{
		if (!Open()) return Key();
		await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
		var have = await _db.Balances.FromSqlInterpolated($"SELECT * FROM Balances WITH (UPDLOCK, HOLDLOCK) WHERE UserId = {userId}")
			.AsNoTracking().Select(x => (long?)x.Robux).FirstOrDefaultAsync() ?? 0;
		long delta;
		try { delta = Math.Max(-have, body.amount); checked { _ = have + delta; } }
		catch (OverflowException) { return new BadRequestObjectResult(new { errors = new[] { new { code = 0, message = "Invalid amount." } } }); }
		if (delta != 0) await GroupFunds.CreditUserAsync(_db, userId, delta);
		if (delta != 0)
			_db.Transactions.Add(new Database.Models.EconomyTransaction
			{
				UserId = userId, Created = DateTime.UtcNow, Type = !string.IsNullOrEmpty(body.type) ? body.type : delta > 0 ? "AdminCredit" : "AdminDebit",
				Amount = delta, CurrencyType = "Robux", AgentName = body.reason
			});
		await _db.SaveChangesAsync();
		await tx.CommitAsync();
		return Ok(new { robux = have + delta });
	}

	/// <summary>
	/// Gets asset stats.
	/// </summary>
	[HttpGet("/i1/asset-stats/{assetId}")]
	public async Task<IActionResult> AssetStats(long assetId)
	{
		if (!Open()) return Key();
		var s = await _db.AssetStats.FindAsync(assetId);
		if (s == null) return Ok(new { sales = 0, recentAveragePrice = 0, originalPrice = 0, assetStock = 0 });
		return Ok(new
		{
			sales = s.Sales,
			recentAveragePrice = s.RecentAveragePrice,
			originalPrice = s.OriginalPrice,
			assetStock = s.AssetStock
		});
	}
}
