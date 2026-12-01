using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Economy.Database;

namespace Roblox.Economy.Controllers;
[ApiController]
public class EconomyController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;

	public EconomyController(AppDbContext db, AuthClient auth)
	{
		_db = db;
		_auth = auth;
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	private async Task<long?> MeAsync()
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]); // check session
		return check?.UserId;
	}

	private static DateTime Cutoff(string timeFrame) => timeFrame switch
	{
		"Day" => DateTime.UtcNow.AddDays(-1),
		"Week" => DateTime.UtcNow.AddDays(-7),
		"Month" => DateTime.UtcNow.AddMonths(-1),
		"Year" => DateTime.UtcNow.AddYears(-1),
		_ => DateTime.MinValue
	};

	private static bool ValidFrame(string timeFrame) =>
		timeFrame == "Day" || timeFrame == "Week" || timeFrame == "Month" || timeFrame == "Year";

	// 2021 api type names -> ledger types, admin grants/removals are roblox adjustments
	private static string[] LedgerTypes(string transactionType) => transactionType switch
	{
		"TradeRobux" => new[] { "Trade" },
		"CSAdjustment" => new[] { "AdminCredit", "AdminDebit" },
		_ => new[] { transactionType }
	};

	private static string ApiType(string type) => type switch
	{
		"Trade" => "TradeRobux",
		"AdminCredit" or "AdminDebit" => "CSAdjustment",
		_ => type
	};

	private static object TxRow(Database.Models.EconomyTransaction t) => new
	{
		id = t.Id,
		transactionType = ApiType(t.Type),
		created = DateTime.SpecifyKind(t.Created, DateTimeKind.Utc), // stored utc, without Z the browser reads it as local
		isPending = t.IsPending,
		agent = t.AgentId == null ? null : new { id = t.AgentId, type = t.AgentType, name = t.AgentName },
		details = t.ItemId == null ? null : new { id = t.ItemId, name = t.ItemName, type = t.ItemType },
		currency = new { amount = t.Amount, type = t.CurrencyType }
	};

	private static int TakeLimit(int? limit) => limit switch { 10 or 25 or 50 or 100 => limit.Value, _ => 10 };

	/// <summary>
	/// Gets currency for the specified user.
	/// </summary>
	/// <response code="403">
	/// 1: The user is invalid.
	/// </response>
	/// <summary>
	/// The signed in user's Robux (older clients ask without an id).
	/// </summary>
	[HttpGet("/v1/user/currency")]
	public async Task<IActionResult> GetMyCurrency()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var balance = await _db.Balances.FindAsync(me.Value);
		return Ok(new { robux = balance?.Robux ?? 0 });
	}

	[HttpGet("/v1/users/{userId}/currency")]
	public async Task<IActionResult> GetCurrency(long userId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (me != userId)
			return new ObjectResult(new { errors = new[] { new { code = 1, message = "The user is invalid." } } }) { StatusCode = 403 }; // own only

		var balance = await _db.Balances.FindAsync(userId);
		return Ok(new { robux = balance?.Robux ?? 0 });
	}

	/// <summary>
	/// Fetches the transaction history for the authenticated user.
	/// </summary>
	[HttpGet("/v1/users/{userId}/transactions")]
	public async Task<IActionResult> GetTransactions(long userId, [FromQuery] string transactionType, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (me != userId)
			return new ObjectResult(new { errors = new[] { new { code = 1, message = "The user is invalid." } } }) { StatusCode = 403 };

		var take = TakeLimit(limit);
		long after = 0;
		long.TryParse(cursor, out after);

		var q = _db.Transactions.Where(x => x.UserId == userId);
		if (string.Equals(transactionType, "PendingRobux", StringComparison.OrdinalIgnoreCase))
			q = q.Where(x => x.IsPending); // earned, not released yet (Payouts.cs)
		else if (!string.IsNullOrEmpty(transactionType) && transactionType != "All")
		{
			var types = LedgerTypes(transactionType);
			q = q.Where(x => types.Contains(x.Type));
		}

		var rows = await q.Where(x => after == 0 || x.Id < after).OrderByDescending(x => x.Id).Take(take + 1).ToListAsync(); // newest first like 2021
		var page = rows.Take(take).ToList();

		return Ok(new
		{
			previousPageCursor = after > 0 ? after.ToString() : null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data = page.Select(TxRow).ToList()
		});
	}

	/// <summary>
	/// Fetches the transaction history for the authenticated user.
	/// </summary>
	[HttpGet("/v2/users/transactions")]
	public async Task<IActionResult> GetTransactionsV2([FromQuery] string transactionType, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		var take = TakeLimit(limit);
		long after = 0;
		long.TryParse(cursor, out after);

		var q = _db.Transactions.Where(x => x.UserId == me.Value);
		if (string.Equals(transactionType, "PendingRobux", StringComparison.OrdinalIgnoreCase))
			q = q.Where(x => x.IsPending); // earned, not released yet (Payouts.cs)
		else if (!string.IsNullOrEmpty(transactionType) && transactionType != "All")
		{
			var types = LedgerTypes(transactionType);
			q = q.Where(x => types.Contains(x.Type));
		}

		var rows = await q.Where(x => after == 0 || x.Id < after).OrderByDescending(x => x.Id).Take(take + 1).ToListAsync(); // newest first like 2021
		var page = rows.Take(take).ToList();

		return Ok(new
		{
			previousPageCursor = after > 0 ? after.ToString() : null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data = page.Select(TxRow).ToList()
		});
	}

	/// <summary>
	/// Which transaction types the user has, drives the transactions page type picker and summary rows.
	/// </summary>
	[HttpGet("/v2/users/{userId}/transaction-types")]
	public async Task<IActionResult> GetTransactionTypes(long userId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (me != userId)
			return new ObjectResult(new { errors = new[] { new { code = 1, message = "The user is invalid." } } }) { StatusCode = 403 };

		var has = (await _db.Transactions.Where(x => x.UserId == userId).Select(x => x.Type).Distinct().ToListAsync()).ToHashSet();
		var pending = await _db.Transactions.AnyAsync(x => x.UserId == userId && x.IsPending);
		// dictionary so the keys stay PascalCase like roblox, anon objects get camelCased
		return Ok(new Dictionary<string, bool>
		{
			["HasPurchase"] = has.Contains("Purchase"),
			["HasSale"] = has.Contains("Sale"),
			["HasAffiliateSale"] = has.Contains("AffiliateSale"),
			["HasGroupPayout"] = has.Contains("GroupPayout"),
			["HasCurrencyPurchase"] = has.Contains("CurrencyPurchase"),
			["HasTradeRobux"] = has.Contains("Trade"),
			["HasPremiumStipend"] = has.Contains("PremiumStipend"),
			["HasEngagementPayout"] = false,
			["HasGroupEngagementPayout"] = false,
			["HasAdSpend"] = false,
			["HasDevEx"] = false,
			["HasPendingRobux"] = pending,
			["HasIndividualToGroup"] = false,
			["HasCSAdjustment"] = has.Contains("AdminCredit") || has.Contains("AdminDebit")
		});
	}

	/// <summary>
	/// Gets recent transaction total summaries for the Authenticated User.
	/// </summary>
	/// <response code="400">
	/// 4: The time frame is not supported or is invalid.
	/// </response>
	[HttpGet("/v2/users/transaction-totals")]
	public async Task<IActionResult> GetTotals([FromQuery] string timeFrame, [FromQuery] int batchCount, [FromQuery] string transactionType)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (!ValidFrame(timeFrame))
			return BadRequest(new { errors = new[] { new { code = 4, message = "The time frame is not supported or is invalid." } } });

		var from = Cutoff(timeFrame);
		var q = _db.Transactions.Where(x => x.UserId == me.Value && x.Created >= from);
		if (string.Equals(transactionType, "summary", StringComparison.OrdinalIgnoreCase))
		{
			// 2021 summary shape, the transactions page's Summary table
			var byType = await q.GroupBy(x => x.Type).Select(g => new { g.Key, total = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Key, x => x.total);
			long T(params string[] types) => types.Sum(t => byType.GetValueOrDefault(t));
			var trades = await q.Where(x => x.Type == "Trade").ToListAsync();
			return Ok(new
			{
				salesTotal = T("Sale"),
				purchasesTotal = T("Purchase"), // outgoing totals are negative like roblox
				affiliateSalesTotal = T("AffiliateSale"),
				groupPayoutsTotal = T("GroupPayout"),
				currencyPurchasesTotal = T("CurrencyPurchase"), // robux bought at checkout and robux cards
				csAdjustmentTotal = T("AdminCredit", "AdminDebit"),
				premiumStipendsTotal = T("PremiumStipend"),
				tradeSystemEarningsTotal = trades.Where(x => x.Amount > 0).Sum(x => x.Amount),
				tradeSystemCostsTotal = trades.Where(x => x.Amount < 0).Sum(x => x.Amount),
				premiumPayoutsTotal = 0L,
				groupPremiumPayoutsTotal = 0L,
				adSpendTotal = 0L,
				developerExchangeTotal = 0L,
				pendingRobuxTotal = await q.Where(x => x.IsPending).SumAsync(x => (long?)x.Amount) ?? 0, // earned in this time frame, still pending
				incomingRobuxTotal = await q.Where(x => x.Amount > 0).SumAsync(x => (long?)x.Amount) ?? 0,
				outgoingRobuxTotal = await q.Where(x => x.Amount < 0).SumAsync(x => (long?)x.Amount) ?? 0
			});
		}
		if (string.Equals(transactionType, "PendingRobux", StringComparison.OrdinalIgnoreCase))
			q = q.Where(x => x.IsPending);
		else if (!string.IsNullOrEmpty(transactionType) && transactionType != "All")
		{
			var types = LedgerTypes(transactionType);
			q = q.Where(x => types.Contains(x.Type));
		}

		var total = await q.SumAsync(x => (long?)x.Amount) ?? 0;
		var count = await q.LongCountAsync();

		return Ok(new
		{
			transactionType = transactionType,
			timeFrame = timeFrame,
			totalAmount = total,
			count = count
		});
	}

	/// <summary>
	/// Gets recent Robux revenue summary for a user.
	/// </summary>
	/// <response code="400">
	/// 4: The time frame is not supported or is invalid.
	/// </response>
	[HttpGet("/v1/users/{userId}/revenue/summary/{timeFrame}")]
	public async Task<IActionResult> GetRevenueSummary(long userId, string timeFrame)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (me != userId)
			return new ObjectResult(new { errors = new[] { new { code = 1, message = "The user is invalid." } } }) { StatusCode = 403 };
		if (!ValidFrame(timeFrame))
			return BadRequest(new { errors = new[] { new { code = 4, message = "The time frame is not supported or is invalid." } } });

		var from = Cutoff(timeFrame);
		var rows = await _db.Transactions.Where(x => x.UserId == userId && x.Created >= from).ToListAsync();

		long Sum(string type) => rows.Where(x => x.Type == type).Sum(x => x.Amount);

		return Ok(new
		{
			recurringRobuxStipend = Sum("PremiumStipend"),
			itemSaleRobux = Sum("Sale") + Sum("AffiliateSale"),
			purchasedRobux = Sum("CurrencyPurchase"),
			tradeSystemRobux = Sum("TradeRobux"),
			pendingRobux = rows.Where(x => x.IsPending).Sum(x => x.Amount), // not released yet (a day after the sale)
			groupPayoutRobux = Sum("GroupPayout")
		});
	}

	/// <summary>
	/// Gets asset resale related metadata.
	/// </summary>
	[HttpGet("/v1/resale-tax-rate")]
	public async Task<IActionResult> GetTaxRate()
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		return Ok(new { taxRate = 0.3f, minimumFee = (long)1 }); // marketplace fee
	}

	/// <summary>
	/// Gets information regarding whether user can cash out.
	/// </summary>
	[HttpGet("/v1/developer-exchange/cashoutAbility")]
	public async Task<IActionResult> CashoutAbility()
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		var balance = await _db.Balances.FindAsync(me.Value);

		return Ok(new
		{
			canCashOut = false,
			meetsPremiumRequirement = false,
			hasVerifiedEmail = false,
			isUserBlackListed = false,
			meetsMinimumCashOutBalance = (balance?.Robux ?? 0) >= 100000,
			hasCashedOutThisMonth = false,
			lastImbursementStatusIsValid = true
		});
	}

	/// <summary>
	/// Retrieves information needed to display in the cash out widget or page
	/// </summary>
	[HttpGet("/v1/developer-exchange/info")]
	public async Task<IActionResult> CashoutInfo([FromQuery] bool? fromDevExPage)
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		var balance = await _db.Balances.FindAsync(me.Value);
		var robux = balance?.Robux ?? 0;

		return Ok(new
		{
			hasCurrencyOperationError = false,
			currencyOperationErrorMessage = "",
			showOnlyExchangeRates = false,
			meetsMembershipRequirements = false,
			emailIsVerified = false,
			isImbursementBlacklistUser = false,
			canProceedToCashout = false,
			showProgressBar = true,
			percentRobux = (int)Math.Min(100, robux * 100L / 100000L),
			minRobuxToCashOut = (long)100000,
			maxRobuxCanCashOut = 2000000000,
			lastImbursementStatus = "",
			lastImbursementSubmissionDate = (string?)null,
			conversionPercent = 0.0038
		});
	}

	[HttpGet("/v1/developer-exchange/help")]
	public async Task<IActionResult> CashoutHelp()
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		return Ok(new { });
	}

	/// <summary>
	/// Submits a request to cash out.
	/// </summary>
	[HttpPost("/v1/developer-exchange/submit")]
	public async Task<IActionResult> CashoutSubmit([FromBody] CashoutSubmitRequest request)
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		return Ok(new
		{
			submitted = false,
			cashOutAbility = (object?)null,
			errors = new Dictionary<string, string> { ["robux"] = "Developer Exchange is not available." }
		});
	}

	public class CashoutSubmitRequest
	{
		public string? password { get; set; }
		public string? paypalEmail { get; set; }
		public string? firstName { get; set; }
		public string? lastName { get; set; }
		public string? country { get; set; }
		public int robux { get; set; }
	}
}
