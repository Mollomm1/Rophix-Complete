using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Economy.Database;

namespace Roblox.Economy.Controllers;

/// <summary>
/// billing.roblox.com (2021): Roblox Cards (gift cards), Roblox Credit and the Robux checkout. For now the only way to
/// pay is credit from a redeemed card. Site flags (gateway): FFlagPaymentsEnabled, FFlagGiftCardRedeemEnabled,
/// FFlagRobuxPurchasesEnabled.
/// </summary>
[ApiController]
public partial class BillingController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly ServiceCalls _calls;
	private readonly string _key;

	public BillingController(AppDbContext db, AuthClient auth, ServiceCalls calls, IConfiguration config)
	{
		_db = db;
		_auth = auth;
		_calls = calls;
		_key = config["Internal:AccessKey"] ?? "";
	}

	// the 2021 Robux packages and Premium tiers; the price is decided here, never by the page
	public record Package(string Id, string Kind, long Robux, long PriceCents)
	{
		public string Name => Kind == "Premium" ? "Rophix Premium " + Robux.ToString("N0") : Robux.ToString("N0") + " Rophux";
	}
	public static readonly Package[] Packages =
	{
		new("400", "Robux", 400, 499), new("800", "Robux", 800, 999), new("1700", "Robux", 1700, 1999), new("4500", "Robux", 4500, 4999), new("10000", "Robux", 10000, 9999),
		new("premium-450", "Premium", 450, 499), new("premium-1000", "Premium", 1000, 999), new("premium-2200", "Premium", 2200, 1999)
	};

	// a star code's creator gets this share of the purchase's Robux, paid on top: the buyer still gets everything
	public const double StarCodeShare = 0.05;

	private static string Dollars(long cents) => "$" + (cents / 100) + "." + (cents % 100).ToString("00");
	private static object Err(int code, string message) => new { errors = new[] { new { code, message, userFacingMessage = message } } };
	private IActionResult Denied() => Unauthorized(Err(0, "Authorization has been denied for this request."));
	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;
	private bool KeyOk() => !string.IsNullOrEmpty(_key) && string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	private async Task<long> CreditAsync(long userId) =>
		await _db.Credits.AsNoTracking().Where(x => x.UserId == userId).Select(x => (long?)x.Cents).FirstOrDefaultAsync() ?? 0;

	// ---- codes: 12 characters without lookalikes (no 0/O, 1/I/L), shown as XXXX-XXXX-XXXX; only the hash is stored

	private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

	public static string NewCode()
	{
		var c = new char[12];
		for (var i = 0; i < c.Length; i++) c[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
		var s = new string(c);
		return s[..4] + "-" + s[4..8] + "-" + s[8..];
	}

	// Roblox Card PINs, as printed: Numeric 1234567890, RB RBXXXXXXXXXXXX, RI RI-XXXX-XXXX-XXXX-XXXX
	public static readonly string[] CardFormats = { "Numeric", "RB", "RI" };

	public static string NewCardCode(string format)
	{
		string Pick(string alphabet, int n)
		{
			var c = new char[n];
			for (var i = 0; i < n; i++) c[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
			return new string(c);
		}
		switch (format)
		{
			case "Numeric": return Pick("0123456789", 10);
			case "RB": return "RB" + Pick(Alphabet, 12);
			default:
				var s = Pick(Alphabet, 16);
				return "RI-" + s[..4] + "-" + s[4..8] + "-" + s[8..12] + "-" + s[12..];
		}
	}

	// typed without the dashes (or with), any case: the same card
	public static bool LooksLikeCardPin(string normalized) =>
		(normalized.Length == 10 && normalized.All(char.IsDigit))
		|| (normalized.Length == 14 && normalized.StartsWith("RB"))
		|| (normalized.Length == 18 && normalized.StartsWith("RI"));

	public static string Normalize(string? code) => new string((code ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

	public static string Hash(string normalized) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("rophix-card:" + normalized)));

	// ---- the site

	public class RedeemBody { public string? pinCode { get; set; } }

	/// <summary>
	/// Redeems a code from the /redeem box: a Roblox Card (credit cards add to Roblox Credit, Robux cards add Robux at once),
	/// a toy code or a promo code (Robux and/or items).
	/// </summary>
	/// <response code="400">1: That code isn't valid. 2: This code has already been redeemed. 3: This code can't be redeemed anymore.
	/// 4: You already own everything this code gives.</response>
	/// <response code="403">5: That kind of code is turned off right now (site flags).</response>
	[HttpPost("/v1/gamecard/redeem")]
	public async Task<IActionResult> Redeem([FromBody] RedeemBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var code = Normalize(body.pinCode);
		if (code.Length is < 2 or > 32) return BadRequest(Err(1, "That code isn't valid."));
		var cardHash = Hash(code);
		if (await _db.GiftCards.AnyAsync(x => x.CodeHash == cardHash)) return await RedeemCardAsync(me.Value, cardHash);
		if (LooksLikeCardPin(code)) return BadRequest(Err(1, "That code isn't valid."));
		if (code.Length == 12)
		{
			var toyHash = ToyHash(code);
			if (await _db.ToyCodes.AnyAsync(x => x.CodeHash == toyHash)) return await RedeemToyAsync(me.Value, toyHash);
		}
		var promo = await _db.PromoCodes.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code);
		if (promo != null) return await RedeemPromoAsync(me.Value, promo);
		return BadRequest(Err(1, "That code isn't valid."));
	}

	private async Task<IActionResult> RedeemCardAsync(long meId, string hash)
	{
		if (!await _calls.FlagOnAsync("FFlagGiftCardRedeemEnabled")) return StatusCode(403, Err(5, "Redeeming cards is disabled right now."));
		long? me = meId;
		var now = DateTime.UtcNow;

		await using var tx = await _db.Database.BeginTransactionAsync();
		// claim it: one statement, so two redeems at once can't both have it
		var claimed = await _db.Database.ExecuteSqlInterpolatedAsync($"""
			UPDATE GiftCards SET RedeemedBy = {me.Value}, Redeemed = {now}
			WHERE CodeHash = {hash} AND RedeemedBy IS NULL AND Disabled = 0 AND (Expires IS NULL OR Expires > {now})
			""");
		var card = await _db.GiftCards.AsNoTracking().FirstOrDefaultAsync(x => x.CodeHash == hash);
		if (claimed == 0)
		{
			if (card == null) return BadRequest(Err(1, "That code isn't valid."));
			if (card.RedeemedBy != null) return BadRequest(Err(2, "This code has already been redeemed."));
			return BadRequest(Err(3, "This code can't be redeemed anymore."));
		}
		long robux = 0, cents = 0;
		if (card!.Kind == "Robux")
		{
			robux = card.Value;
			await GroupFunds.CreditUserAsync(_db, me.Value, robux);
			_db.Transactions.Add(new Database.Models.EconomyTransaction
			{
				UserId = me.Value, Created = now, Type = "CurrencyPurchase", Amount = robux, CurrencyType = "Robux",
				AgentType = "User", AgentId = 1, AgentName = "Rophix Card", ItemName = robux + " Rophux"
			});
		}
		else
		{
			cents = card.Value;
			await _db.Database.ExecuteSqlInterpolatedAsync($"""
				MERGE Credits WITH (HOLDLOCK) AS t USING (SELECT {me.Value} AS UserId) AS s ON t.UserId = s.UserId
				WHEN MATCHED THEN UPDATE SET Cents = t.Cents + {cents}
				WHEN NOT MATCHED THEN INSERT (UserId, Cents) VALUES ({me.Value}, {cents});
				""");
			_db.CreditTransactions.Add(new Database.Models.CreditTransaction
			{
				UserId = me.Value, Created = now, Type = "GiftCard", Cents = cents, Description = "Rophix Card " + card.CodeHint, GiftCardId = card.Id
			});
		}
		await _db.SaveChangesAsync();
		await tx.CommitAsync();
		var balance = await CreditAsync(me.Value);
		return Ok(new
		{
			kind = "GiftCard", balance = balance / 100.0, balanceText = Dollars(balance), currencyCode = "USD",
			creditAdded = cents / 100.0, robuxAdded = robux, items = Array.Empty<object>(), alreadyOwned = Array.Empty<object>(),
			successMsg = robux > 0 ? $"You redeemed {robux:N0} Rophux." : $"You redeemed {Dollars(cents)} of Rophix Credit."
		});
	}

	/// <summary>
	/// The signed in user's Roblox Credit.
	/// </summary>
	[HttpGet("/v1/credit")]
	public async Task<IActionResult> Credit()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var cents = await CreditAsync(me.Value);
		return Ok(new { balance = cents / 100.0, balanceText = Dollars(cents), currencyCode = "USD", robuxAmount = 0, canRedeemCreditForRobux = cents > 0 });
	}

	// cryptoAvailable: at least NowPayments:MinPriceCents, below that the coins' minimums turn the payment down
	private static object ProductRow(Package p, long cryptoMinCents) => new
	{
		id = p.Id, kind = p.Kind, name = p.Name, robux = p.Robux, price = p.PriceCents / 100.0, priceText = Dollars(p.PriceCents),
		renewsOn = p.Kind == "Premium" ? DateTime.UtcNow.AddMonths(1) : (DateTime?)null,
		cardPrice = p.PriceCents / 100.0, cardPriceText = Money(p.PriceCents, StripeCurrency), cardCurrencyCode = StripeCurrency,
		cryptoAvailable = p.PriceCents >= cryptoMinCents
	};

	/// <summary>
	/// The Robux packages and their prices.
	/// </summary>
	[HttpGet("/v1/products/robux")]
	public IActionResult Products([FromServices] NowPaymentsApi np) =>
		Ok(new { data = Packages.Where(p => p.Kind == "Robux").Select(p => ProductRow(p, np.MinPriceCents)) });

	/// <summary>
	/// Every product the checkout sells: Robux packages and Premium tiers.
	/// </summary>
	[HttpGet("/v1/products")]
	public IActionResult AllProducts([FromServices] NowPaymentsApi np) => Ok(new { data = Packages.Select(p => ProductRow(p, np.MinPriceCents)) });

	public class CheckoutBody { public string? productId { get; set; } public string? paymentMethod { get; set; } public string? starCode { get; set; } }

	/// <summary>
	/// Buys a Robux package with Roblox Credit.
	/// </summary>
	/// <response code="400">1: That package doesn't exist. 2: Pay with Roblox Credit. 3: You don't have enough Roblox Credit. 5: That star code doesn't exist.</response>
	[HttpPost("/v1/checkout/robux")]
	public Task<IActionResult> Checkout([FromBody] CheckoutBody body) => CheckoutAsync(body, "Robux");

	/// <summary>
	/// Subscribes to Roblox Premium with Roblox Credit: the month's Robux now, renewed monthly from credit.
	/// </summary>
	/// <response code="400">1: That package doesn't exist. 2: Pay with Roblox Credit. 3: You don't have enough Roblox Credit. 4: You already have Roblox Premium. 5: That star code doesn't exist.</response>
	[HttpPost("/v1/checkout/premium")]
	public Task<IActionResult> CheckoutPremium([FromBody] CheckoutBody body) => CheckoutAsync(body, "Premium");

	private async Task<IActionResult> CheckoutAsync(CheckoutBody body, string kind)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var p = Packages.FirstOrDefault(x => x.Id == body.productId && x.Kind == kind);
		if (p == null) return BadRequest(Err(1, "That package doesn't exist."));
		if (!string.Equals(body.paymentMethod, "RobloxCredit", StringComparison.OrdinalIgnoreCase)) return BadRequest(Err(2, "Pay with Rophix Credit."));
		var (star, starError) = await StarForAsync(me.Value, body.starCode);
		if (starError != null) return starError;
		var now = DateTime.UtcNow;

		await using var tx = await _db.Database.BeginTransactionAsync();
		Database.Models.Subscription? sub = null;
		if (kind == "Premium")
		{
			sub = await _db.Subscriptions.FromSqlInterpolated($"SELECT * FROM Subscriptions WITH (UPDLOCK, HOLDLOCK) WHERE UserId = {me.Value}").FirstOrDefaultAsync();
			if (sub is { Status: "Active" }) return BadRequest(Err(4, "You already have Rophix Premium."));
		}
		var paid = await _db.Database.ExecuteSqlInterpolatedAsync(
			$"UPDATE Credits SET Cents = Cents - {p.PriceCents} WHERE UserId = {me.Value} AND Cents >= {p.PriceCents}");
		if (paid == 0) return BadRequest(Err(3, "You don't have enough Rophix Credit."));
		var starCents = star == null ? 0 : Math.Max(1, (long)Math.Floor(p.PriceCents * StarCodeShare)); // 5% of the price, as Roblox Credit
		var order = new Database.Models.Order
		{
			UserId = me.Value, Created = now, ProductId = p.Id, ProductName = p.Name, PriceCents = p.PriceCents, Robux = p.Robux, PaymentMethod = "RobloxCredit",
			Kind = kind, StarCode = star?.Code, StarCodeUserId = star?.UserId, StarCodeCents = starCents
		};
		_db.Orders.Add(order);
		await _db.SaveChangesAsync(); // (the order id, for the ledgers)
		_db.CreditTransactions.Add(new Database.Models.CreditTransaction
		{
			UserId = me.Value, Created = now, Type = "Purchase", Cents = -p.PriceCents, Description = p.Name, OrderId = order.Id
		});
		await GroupFunds.CreditUserAsync(_db, me.Value, p.Robux);
		if (kind == "Premium")
		{
			Premium.Stipend(_db, me.Value, p.Robux, p.Name, now);
			if (sub == null) { sub = new Database.Models.Subscription { UserId = me.Value }; _db.Subscriptions.Add(sub); }
			sub.ProductId = p.Id; sub.Name = p.Name; sub.Robux = p.Robux; sub.PriceCents = p.PriceCents;
			sub.Started = now; sub.RenewsOn = now.AddMonths(1); sub.AutoRenew = true; sub.Status = "Active";
		}
		else
		{
			_db.Transactions.Add(new Database.Models.EconomyTransaction
			{
				UserId = me.Value, Created = now, Type = "CurrencyPurchase", Amount = p.Robux, CurrencyType = "Robux",
				AgentType = "User", AgentId = 1, AgentName = "Roblox", ItemName = p.Name
			});
		}
		if (star != null)
		{
			// the creator's 5% of the price, into their Roblox Credit: free money from the site, the buyer gave nothing up
			await _db.Database.ExecuteSqlInterpolatedAsync($"""
				MERGE Credits WITH (HOLDLOCK) AS t USING (SELECT {star.UserId} AS UserId) AS s ON t.UserId = s.UserId
				WHEN MATCHED THEN UPDATE SET Cents = t.Cents + {starCents}
				WHEN NOT MATCHED THEN INSERT (UserId, Cents) VALUES ({star.UserId}, {starCents});
				""");
			_db.CreditTransactions.Add(new Database.Models.CreditTransaction
			{
				UserId = star.UserId, Created = now, Type = "StarCodePayout", Cents = starCents,
				Description = "Star code " + star.Code + ": " + p.Name, OrderId = order.Id
			});
		}
		await _db.SaveChangesAsync();
		await tx.CommitAsync();
		if (sub != null && await _calls.SetPremiumAsync(me.Value, true)) // (the renewal job retries if this didn't reach premiumfeatures)
		{
			sub.MembershipOn = true;
			await _db.SaveChangesAsync();
		}
		return Ok(new
		{
			orderId = order.Id, kind, productName = p.Name, robux = p.Robux, price = p.PriceCents / 100.0, priceText = Dollars(p.PriceCents),
			renewsOn = sub?.RenewsOn, starCode = star?.Code,
			robuxBalance = await GroupFunds.UserRobuxAsync(_db, me.Value), credit = await CreditAsync(me.Value) / 100.0
		});
	}

	// ---- star codes

	// the one typed, else (not sent at all) the one saved on the account (star-code-affiliates); "" = none on purpose
	private async Task<(Database.Models.StarCode? star, IActionResult? error)> StarForAsync(long me, string? starCode)
	{
		if (!string.IsNullOrWhiteSpace(starCode))
		{
			var star = await FindStarCodeAsync(starCode);
			if (star == null || !await _calls.FlagOnAsync("FFlagStarCodesEnabled")) return (null, BadRequest(Err(5, "That star code doesn't exist.")));
			if (star.UserId == me) return (null, BadRequest(Err(6, "You can't use your own star code.")));
			return (star, null);
		}
		if (starCode == null && await _calls.FlagOnAsync("FFlagStarCodesEnabled"))
		{
			var star = await SavedStarCodeAsync(me);
			return (star?.UserId == me ? null : star, null);
		}
		return (null, null);
	}

	public static string NormalizeStarCode(string? code) => new string((code ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

	private async Task<Database.Models.StarCode?> FindStarCodeAsync(string? code)
	{
		var c = NormalizeStarCode(code);
		if (c.Length is < 2 or > 32) return null;
		return await _db.StarCodes.AsNoTracking().FirstOrDefaultAsync(x => x.Code == c && x.Active);
	}

	/// <summary>
	/// Looks up a star code for the checkout (who it supports).
	/// </summary>
	/// <response code="404">1: That star code doesn't exist.</response>
	[HttpGet("/v1/star-codes/{code}")]
	public async Task<IActionResult> StarCode(string code)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var s = await FindStarCodeAsync(code);
		if (s == null || !await _calls.FlagOnAsync("FFlagStarCodesEnabled")) return NotFound(Err(1, "That star code doesn't exist."));
		if (s.UserId == me.Value) return BadRequest(Err(6, "You can't use your own star code."));
		return Ok(new { code = s.Code, userId = s.UserId, share = StarCodeShare });
	}

	// ---- the signed in user's Premium subscription (account settings > billing)

	/// <summary>
	/// The signed in user's Roblox Premium subscription, null when there is none.
	/// </summary>
	[HttpGet("/v1/subscription")]
	public async Task<IActionResult> Subscription()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var s = await _db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == me.Value);
		var credit = await CreditAsync(me.Value);
		return Ok(new
		{
			credit = credit / 100.0, creditText = Dollars(credit),
			subscription = s == null ? null : new
			{
				productId = s.ProductId, name = s.Name, robux = s.Robux, price = s.PriceCents / 100.0, priceText = Dollars(s.PriceCents),
				started = DateTime.SpecifyKind(s.Started, DateTimeKind.Utc), renewsOn = DateTime.SpecifyKind(s.RenewsOn, DateTimeKind.Utc),
				autoRenew = s.AutoRenew, status = s.Status, enoughCredit = credit >= s.PriceCents,
				billedBy = s.StripeSubscriptionId != null ? "Card" : "RobloxCredit"
			}
		});
	}

	public class RenewBody { public bool autoRenew { get; set; } }

	/// <summary>
	/// Turns the subscription's renewal off (Premium stays until the renewal date) or back on.
	/// </summary>
	[HttpPost("/v1/subscription/renewal")]
	public async Task<IActionResult> SetRenewal([FromBody] RenewBody b, [FromServices] StripeApi stripe)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var stripeSub = await _db.Subscriptions.AsNoTracking().Where(x => x.UserId == me.Value && x.Status == "Active").Select(x => x.StripeSubscriptionId).FirstOrDefaultAsync();
		if (stripeSub != null)
		{
			// stripe stops (or resumes) billing at the period's end; customer.subscription.updated keeps AutoRenew in step too
			var (st, _) = await stripe.PostAsync("/v1/subscriptions/" + stripeSub, new() { ["cancel_at_period_end"] = b.autoRenew ? "false" : "true" });
			if (st != 200) return StatusCode(502, Err(2, "Couldn't change the renewal right now. Try again later."));
		}
		var n = await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Subscriptions SET AutoRenew = {b.autoRenew} WHERE UserId = {me.Value} AND Status = 'Active'");
		return n == 0 ? BadRequest(Err(1, "You don't have an active subscription.")) : Ok(new { autoRenew = b.autoRenew });
	}

	/// <summary>
	/// One of the signed in user's orders (the thank you page).
	/// </summary>
	[HttpGet("/v1/orders/{orderId:long}")]
	public async Task<IActionResult> Order(long orderId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var o = await _db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == orderId && x.UserId == me.Value);
		if (o == null) return NotFound(Err(1, "The order does not exist."));
		return Ok(new { orderId = o.Id, productName = o.ProductName, robux = o.Robux, price = o.PriceCents / 100.0, priceText = Money(o.PriceCents, o.Currency), paymentMethod = o.PaymentMethod, created = DateTime.SpecifyKind(o.Created, DateTimeKind.Utc) });
	}

	// ---- the admin panel (Roblox.Admin GiftCardsController)

	public class CreateCardsBody
	{
		public int count { get; set; } = 1;
		public string? kind { get; set; }
		public string? format { get; set; } // Numeric | RB | RI (default)
		public long value { get; set; }
		public string? note { get; set; }
		public DateTime? expires { get; set; }
		public long createdBy { get; set; }
	}

	/// <summary>
	/// Makes a batch of cards. The codes are in this answer only.
	/// </summary>
	[HttpPost("/i1/gift-cards")]
	public async Task<IActionResult> Create([FromBody] CreateCardsBody b)
	{
		if (!KeyOk()) return StatusCode(403, Err(0, "Invalid access key"));
		var kind = string.Equals(b.kind, "Robux", StringComparison.OrdinalIgnoreCase) ? "Robux" : "Credit";
		if (b.count is < 1 or > 1000) return BadRequest(Err(1, "Make between 1 and 1000 cards at a time."));
		var format = CardFormats.FirstOrDefault(f => string.Equals(f, b.format, StringComparison.OrdinalIgnoreCase)) ?? "RI";
		if (b.value <= 0 || (kind == "Credit" && b.value > 100_000_00) || (kind == "Robux" && b.value > 10_000_000)) return BadRequest(Err(2, "The value is invalid."));
		var batch = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(2)).ToLowerInvariant();
		var now = DateTime.UtcNow;
		var cards = new List<(Database.Models.GiftCard row, string code)>();
		for (var i = 0; i < b.count; i++)
		{
			var code = NewCardCode(format);
			var n = Normalize(code);
			cards.Add((new Database.Models.GiftCard
			{
				CodeHash = Hash(n), CodeHint = n[^4..], Kind = kind, Format = format, Value = b.value, Note = string.IsNullOrWhiteSpace(b.note) ? null : b.note.Trim(),
				Batch = batch, CreatedBy = b.createdBy, Created = now, Expires = b.expires?.ToUniversalTime()
			}, code));
		}
		_db.GiftCards.AddRange(cards.Select(c => c.row));
		await _db.SaveChangesAsync();
		return Ok(new { batch, kind, format, value = b.value, cards = cards.Select(c => new { id = c.row.Id, code = c.code }) });
	}

	public class DisableBody { public bool disabled { get; set; } }

	/// <summary>
	/// Turns a card off (or back on). A redeemed card stays redeemed.
	/// </summary>
	[HttpPost("/i1/gift-cards/{id:long}/disabled")]
	public async Task<IActionResult> SetDisabled(long id, [FromBody] DisableBody b)
	{
		if (!KeyOk()) return StatusCode(403, Err(0, "Invalid access key"));
		var n = await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE GiftCards SET Disabled = {b.disabled} WHERE Id = {id}");
		return n == 0 ? NotFound(Err(1, "The card does not exist.")) : Ok(new { });
	}

	public class CreateStarCodeBody { public string? code { get; set; } public long userId { get; set; } public string? note { get; set; } public long createdBy { get; set; } }

	/// <summary>
	/// Gives a creator a star code (2 to 32 letters and digits, unique).
	/// </summary>
	[HttpPost("/i1/star-codes")]
	public async Task<IActionResult> CreateStarCode([FromBody] CreateStarCodeBody b)
	{
		if (!KeyOk()) return StatusCode(403, Err(0, "Invalid access key"));
		var code = NormalizeStarCode(b.code);
		if (code.Length is < 2 or > 32) return BadRequest(Err(1, "A star code is 2 to 32 letters and digits."));
		if (b.userId <= 0) return BadRequest(Err(2, "Choose the creator."));
		if (await _db.StarCodes.AnyAsync(x => x.Code == code)) return BadRequest(Err(3, "That star code is taken."));
		var s = new Database.Models.StarCode
		{
			Code = code, UserId = b.userId, Note = string.IsNullOrWhiteSpace(b.note) ? null : b.note.Trim(), CreatedBy = b.createdBy, Created = DateTime.UtcNow
		};
		_db.StarCodes.Add(s);
		try { await _db.SaveChangesAsync(); }
		catch (DbUpdateException) { return BadRequest(Err(3, "That star code is taken.")); } // (two at once)
		return Ok(new { id = s.Id, code = s.Code });
	}

	public class ActiveBody { public bool active { get; set; } }

	/// <summary>
	/// Turns a star code off or back on.
	/// </summary>
	[HttpPost("/i1/star-codes/{id:long}/active")]
	public async Task<IActionResult> SetStarCodeActive(long id, [FromBody] ActiveBody b)
	{
		if (!KeyOk()) return StatusCode(403, Err(0, "Invalid access key"));
		var n = await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE StarCodes SET Active = {b.active} WHERE Id = {id}");
		return n == 0 ? NotFound(Err(1, "The star code does not exist.")) : Ok(new { });
	}
}
