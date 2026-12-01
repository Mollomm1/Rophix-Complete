using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Roblox.Economy.Controllers;

// paying by card through Stripe Checkout. Robux packages are one payment, Premium is a stripe subscription billed monthly.
// what was paid is granted once per checkout session (Robux) or invoice (Premium), from the webhook or the thank you
// page's poll, whichever comes first (Order.ExternalRef is unique). Site flag FFlagStripeCheckoutEnabled, off unless set.
public partial class BillingController
{
	public const string StripeCurrency = "EUR";

	private static string Money(long cents, string? currency) => (currency ?? "USD").ToUpperInvariant() switch
	{
		"EUR" => "€" + (cents / 100) + "." + (cents % 100).ToString("00"),
		_ => Dollars(cents)
	};

	// what the card statement and stripe's checkout page call the products
	private static string CardName(Package p) => p.Kind == "Premium" ? $"Premium membership, {p.Robux:N0} credits monthly" : $"{p.Robux:N0} credits";
	private static string CardDescription(Package p) => p.Kind == "Premium" ? "Monthly membership with in-game currency" : "In-game currency";

	/// <summary>
	/// Starts a card payment: makes a Stripe Checkout Session for the package and answers its url to send the browser to.
	/// </summary>
	/// <response code="400">1: That package doesn't exist. 4: You already have Roblox Premium. 5: That star code doesn't exist. 6: You can't use your own star code.</response>
	/// <response code="403">7: Paying by card is unavailable right now.</response>
	/// <response code="502">8: Stripe didn't answer.</response>
	[HttpPost("/v1/checkout/stripe")]
	public async Task<IActionResult> CheckoutStripe([FromBody] CheckoutBody body, [FromServices] StripeApi stripe, [FromServices] IConfiguration config)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (!stripe.Configured || !await _calls.FlagSetAsync("FFlagStripeCheckoutEnabled")) return StatusCode(403, Err(7, "Paying by card is unavailable right now."));
		var p = Packages.FirstOrDefault(x => x.Id == body.productId);
		if (p == null) return BadRequest(Err(1, "That package doesn't exist."));
		var premium = p.Kind == "Premium";
		if (!await _calls.FlagOnAsync(premium ? "FFlagPremiumPurchasesEnabled" : "FFlagRobuxPurchasesEnabled"))
			return StatusCode(403, Err(7, premium ? "Buying Premium is disabled right now." : "Buying Rophux is disabled right now."));
		var (star, starError) = await StarForAsync(me.Value, body.starCode);
		if (starError != null) return starError;
		if (premium && await _db.Subscriptions.AnyAsync(x => x.UserId == me.Value && x.Status == "Active")) return BadRequest(Err(4, "You already have Rophix Premium."));

		var site = (config["Stripe:SiteUrl"] ?? "https://www." + (config["Site:Domain"] ?? "rophix.lol")).TrimEnd('/');
		var back = site + "/upgrades/paymentmethods?ap=" + Uri.EscapeDataString(p.Id);
		var f = new Dictionary<string, string>
		{
			["mode"] = premium ? "subscription" : "payment",
			["client_reference_id"] = me.Value.ToString(),
			["success_url"] = back + "&stripe_session={CHECKOUT_SESSION_ID}",
			["cancel_url"] = back + "&stripe_cancelled=1",
			["line_items[0][quantity]"] = "1",
			["line_items[0][price_data][currency]"] = StripeCurrency.ToLowerInvariant(),
			["line_items[0][price_data][unit_amount]"] = p.PriceCents.ToString(),
			["line_items[0][price_data][product_data][name]"] = CardName(p),
			["line_items[0][price_data][product_data][description]"] = CardDescription(p),
		};
		var taxCode = config["Stripe:TaxCode"] ?? "txcd_10201000";
		if (!string.IsNullOrWhiteSpace(taxCode)) f["line_items[0][price_data][product_data][tax_code]"] = taxCode;
		if (premium) f["line_items[0][price_data][recurring][interval]"] = "month";
		var meta = new Dictionary<string, string> { ["userId"] = me.Value.ToString(), ["productId"] = p.Id, ["starCode"] = star?.Code ?? "" };
		foreach (var (k, v) in meta)
		{
			f["metadata[" + k + "]"] = v;
			f[(premium ? "subscription_data" : "payment_intent_data") + "[metadata][" + k + "]"] = v;
		}

		// always ask the bank for 3d secure: on an authenticated payment the issuer carries a fraud chargeback, not us
		f["payment_method_options[card][request_three_d_secure]"] = config["Stripe:ThreeDSecure"] ?? "any";
		// eu buyers keep a 14 day right to withdraw from digital purchases unless they agree to immediate delivery first.
		// needs the same terms url in the stripe dashboard (public details)
		if (stripe.TermsUrl.Length > 0)
		{
			f["consent_collection[terms_of_service]"] = "required";
			f["custom_text[terms_of_service_acceptance][message]"] =
				$"I agree to the [Terms of Service]({stripe.TermsUrl}) and want my purchase delivered right away. I understand that I lose my 14-day right of withdrawal once it is delivered.";
		}

		var (st, doc) = await stripe.PostAsync("/v1/checkout/sessions", f);
		using (doc)
		{
			var url = doc == null ? null : StripeApi.Str(doc.RootElement, "url");
			if (st != 200 || url == null) return StatusCode(502, Err(8, "Couldn't start the card payment. Try again later."));
			return Ok(new { url, sessionId = StripeApi.Str(doc!.RootElement, "id") });
		}
	}

	/// <summary>
	/// Where a card payment stands, for the thank you page after Stripe sends the browser back: pending, or the order.
	/// </summary>
	[HttpGet("/v1/checkout/stripe/sessions/{sessionId}")]
	public async Task<IActionResult> StripeSession(string sessionId, [FromServices] StripeApi stripe, [FromServices] ILogger<BillingController> log)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (!Regex.IsMatch(sessionId, "^cs_[A-Za-z0-9_]{1,200}$") || !stripe.Configured) return NotFound(Err(1, "The order does not exist."));
		var (st, doc) = await stripe.GetAsync("/v1/checkout/sessions/" + sessionId);
		using (doc)
		{
			if (st != 200 || doc == null) return NotFound(Err(1, "The order does not exist."));
			var s = doc.RootElement;
			if (StripeApi.Str(StripeApi.Obj(s, "metadata"), "userId") != me.Value.ToString()) return NotFound(Err(1, "The order does not exist."));
			Database.Models.Order? order = null;
			if (StripeApi.Str(s, "mode") == "payment")
			{
				if (StripeApi.Str(s, "payment_status") == "paid") order = await FulfilStripeSessionAsync(s, log);
			}
			else if (StripeApi.IdOf(s, "invoice") is { } invoiceId)
			{
				var (ist, idoc) = await stripe.GetAsync("/v1/invoices/" + invoiceId);
				using (idoc)
					if (ist == 200 && idoc != null && StripeApi.Str(idoc.RootElement, "status") == "paid") order = await FulfilStripeInvoiceAsync(idoc.RootElement, stripe, log);
			}
			if (order == null) return Ok(new { status = StripeApi.Str(s, "status") == "expired" ? "expired" : "pending" });
			var sub = order.Kind.StartsWith("Premium") ? await _db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == me.Value) : null;
			return Ok(new
			{
				status = "complete", orderId = order.Id, kind = order.Kind.StartsWith("Premium") ? "Premium" : "Robux", productName = order.ProductName, robux = order.Robux,
				price = order.PriceCents / 100.0, priceText = Money(order.PriceCents, order.Currency), renewsOn = sub?.RenewsOn, starCode = order.StarCode,
				robuxBalance = await GroupFunds.UserRobuxAsync(_db, me.Value)
			});
		}
	}

	/// <summary>
	/// Stripe's webhook (signed with Stripe:WebhookSecret): checkout.session.completed and async_payment_succeeded,
	/// invoice.paid, customer.subscription.updated and deleted, charge.refunded, charge.dispute.*. Anything that fails
	/// answers 500 so stripe sends it again.
	/// </summary>
	[HttpPost("/v1/stripe/webhook")]
	public async Task<IActionResult> StripeWebhook([FromServices] StripeApi stripe, [FromServices] ILogger<BillingController> log)
	{
		using var ms = new MemoryStream();
		await Request.Body.CopyToAsync(ms);
		var raw = ms.ToArray();
		if (!stripe.SignatureOk(raw, Request.Headers["Stripe-Signature"].ToString())) return BadRequest(Err(0, "Invalid signature."));
		using var doc = JsonDocument.Parse(raw);
		var ev = doc.RootElement;
		if (ev.TryGetProperty("livemode", out var live) && live.ValueKind == JsonValueKind.True && !stripe.LiveAllowed) return Ok(new { ignored = "livemode" });
		var type = StripeApi.Str(ev, "type");
		var obj = StripeApi.Obj(StripeApi.Obj(ev, "data"), "object");
		switch (type)
		{
			case "checkout.session.completed":
			case "checkout.session.async_payment_succeeded":
				if (StripeApi.Str(obj, "mode") == "payment" && StripeApi.Str(obj, "payment_status") == "paid") await FulfilStripeSessionAsync(obj, log);
				break;
			case "invoice.paid":
				await FulfilStripeInvoiceAsync(obj, stripe, log);
				break;
			case "customer.subscription.updated":
			case "customer.subscription.deleted":
				await SyncStripeSubscriptionAsync(obj, type == "customer.subscription.deleted");
				break;
			case "charge.refunded":
				await ReverseStripePaymentAsync(stripe, log, StripeApi.IdOf(obj, "payment_intent"), StripeApi.IdOf(obj, "invoice"), StripeApi.Num(obj, "amount_refunded"), null);
				break;
			case "charge.dispute.created":
			case "charge.dispute.updated":
			case "charge.dispute.closed":
			case "charge.dispute.funds_withdrawn":
			case "charge.dispute.funds_reinstated":
				await ReverseStripePaymentAsync(stripe, log, StripeApi.IdOf(obj, "payment_intent"), null, null, StripeApi.Str(obj, "status"));
				break;
		}
		return Ok(new { received = true });
	}

	private async Task<Database.Models.Order?> FulfilStripeSessionAsync(JsonElement session, ILogger log)
	{
		var meta = StripeApi.Obj(session, "metadata");
		var id = StripeApi.Str(session, "id");
		var p = Packages.FirstOrDefault(x => x.Id == StripeApi.Str(meta, "productId") && x.Kind == "Robux");
		if (id == null || p == null || !long.TryParse(StripeApi.Str(meta, "userId"), out var userId))
		{
			log.LogWarning("stripe session {Id}: no package or user in its metadata, nothing granted", id);
			return null;
		}
		return await GrantStripeAsync(userId, p, StripeApi.Str(meta, "starCode"), id, StripeApi.Str(session, "currency"),
			StripeApi.Num(session, "amount_total") ?? p.PriceCents, null, null, true, StripeApi.IdOf(session, "payment_intent"));
	}

	private async Task<Database.Models.Order?> FulfilStripeInvoiceAsync(JsonElement invoice, StripeApi stripe, ILogger log)
	{
		var id = StripeApi.Str(invoice, "id");
		// older api versions: invoice.subscription, newer: invoice.parent.subscription_details.subscription
		var subId = StripeApi.IdOf(invoice, "subscription") ?? StripeApi.IdOf(StripeApi.Obj(StripeApi.Obj(invoice, "parent"), "subscription_details"), "subscription");
		if (id == null || subId == null) return null; // not one of ours
		var (st, doc) = await stripe.GetAsync("/v1/subscriptions/" + subId);
		using (doc)
		{
			if (st != 200 || doc == null) throw new InvalidOperationException("stripe subscription " + subId + " couldn't be read (" + st + ")");
			var sub = doc.RootElement;
			var meta = StripeApi.Obj(sub, "metadata");
			var p = Packages.FirstOrDefault(x => x.Id == StripeApi.Str(meta, "productId") && x.Kind == "Premium");
			if (p == null || !long.TryParse(StripeApi.Str(meta, "userId"), out var userId))
			{
				log.LogWarning("stripe invoice {Id}: subscription {Sub} has no package or user in its metadata, nothing granted", id, subId);
				return null;
			}
			var end = StripeApi.Num(sub, "current_period_end");
			if (end == null && StripeApi.Obj(sub, "items").TryGetProperty("data", out var items) && items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0)
				end = StripeApi.Num(items[0], "current_period_end");
			var periodEnd = end == null ? (DateTime?)null : DateTimeOffset.FromUnixTimeSeconds(end.Value).UtcDateTime;
			var first = StripeApi.Str(invoice, "billing_reason") == "subscription_create";
			return await GrantStripeAsync(userId, p, first ? StripeApi.Str(meta, "starCode") : null, id, StripeApi.Str(invoice, "currency"),
				StripeApi.Num(invoice, "amount_paid") ?? p.PriceCents, subId, periodEnd, first, StripeApi.IdOf(invoice, "payment_intent"));
		}
	}

	// one grant per checkout session / invoice: the order row claims it, a second caller finds it and answers it
	private async Task<Database.Models.Order?> GrantStripeAsync(long userId, Package p, string? starCode, string externalRef, string? currency, long cents,
		string? subId, DateTime? periodEnd, bool first, string? paymentRef, string paymentMethod = "Card", bool autoRenew = true)
	{
		var done = await _db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.ExternalRef == externalRef);
		if (done != null) return done;
		Database.Models.StarCode? star = null;
		if (first && !string.IsNullOrEmpty(starCode))
		{
			star = await FindStarCodeAsync(starCode);
			if (star?.UserId == userId) star = null;
		}
		var premium = p.Kind == "Premium";
		var now = DateTime.UtcNow;
		var starCents = star == null ? 0 : Math.Max(1, (long)Math.Floor(cents * StarCodeShare));

		await using var tx = await _db.Database.BeginTransactionAsync();
		var order = new Database.Models.Order
		{
			UserId = userId, Created = now, ProductId = p.Id, ProductName = p.Name, PriceCents = cents, Robux = p.Robux, PaymentMethod = paymentMethod,
			Kind = premium ? (first ? "Premium" : "PremiumRenewal") : "Robux", Currency = (currency ?? StripeCurrency).ToUpperInvariant(), ExternalRef = externalRef,
			PaymentRef = paymentRef,
			StarCode = star?.Code, StarCodeUserId = star?.UserId, StarCodeCents = starCents
		};
		_db.Orders.Add(order);
		try { await _db.SaveChangesAsync(); }
		catch (DbUpdateException)
		{
			// the other caller got there first
			await tx.RollbackAsync();
			_db.ChangeTracker.Clear();
			return await _db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.ExternalRef == externalRef);
		}
		await GroupFunds.CreditUserAsync(_db, userId, p.Robux);
		Database.Models.Subscription? sub = null;
		if (premium)
		{
			Premium.Stipend(_db, userId, p.Robux, p.Name, now);
			sub = await _db.Subscriptions.FromSqlInterpolated($"SELECT * FROM Subscriptions WITH (UPDLOCK, HOLDLOCK) WHERE UserId = {userId}").FirstOrDefaultAsync();
			if (sub == null) { sub = new Database.Models.Subscription { UserId = userId, Started = now }; _db.Subscriptions.Add(sub); }
			if (first) { sub.Started = now; sub.AutoRenew = autoRenew; }
			sub.ProductId = p.Id; sub.Name = p.Name; sub.Robux = p.Robux; sub.PriceCents = cents;
			sub.RenewsOn = periodEnd ?? now.AddMonths(1); sub.Status = "Active"; sub.StripeSubscriptionId = subId;
		}
		else
		{
			_db.Transactions.Add(new Database.Models.EconomyTransaction
			{
				UserId = userId, Created = now, Type = "CurrencyPurchase", Amount = p.Robux, CurrencyType = "Robux",
				AgentType = "User", AgentId = 1, AgentName = "Roblox", ItemName = p.Name
			});
		}
		if (star != null)
		{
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
		if (sub != null && !sub.MembershipOn && await _calls.SetPremiumAsync(userId, true)) // (the membership sync retries otherwise)
		{
			sub.MembershipOn = true;
			await _db.SaveChangesAsync();
		}
		return order;
	}

	// ---- refunds and disputes

	// the order a payment intent paid for: remembered at grant time; older orders are found through stripe once
	private async Task<Database.Models.Order?> FindStripeOrderAsync(StripeApi stripe, string? paymentIntent, string? invoiceId)
	{
		if (paymentIntent != null && await _db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.PaymentRef == paymentIntent) is { } known) return known;
		var reference = invoiceId;
		if (reference == null && paymentIntent != null)
		{
			var (st, doc) = await stripe.GetAsync("/v1/checkout/sessions?limit=1&payment_intent=" + Uri.EscapeDataString(paymentIntent));
			using (doc)
			{
				var s = StripeApi.First(doc);
				if (st == 200 && s.ValueKind == JsonValueKind.Object) reference = StripeApi.Str(s, "mode") == "payment" ? StripeApi.Str(s, "id") : StripeApi.IdOf(s, "invoice");
			}
		}
		if (reference == null && paymentIntent != null)
		{
			// newer api versions dropped charge.invoice: invoice payments list the payment intent instead
			var (st, doc) = await stripe.GetAsync("/v1/invoice_payments?limit=1&payment%5Btype%5D=payment_intent&payment%5Bpayment_intent%5D=" + Uri.EscapeDataString(paymentIntent));
			using (doc)
			{
				var ip = StripeApi.First(doc);
				if (st == 200 && ip.ValueKind == JsonValueKind.Object) reference = StripeApi.IdOf(ip, "invoice");
			}
		}
		if (reference == null) return null;
		var order = await _db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.ExternalRef == reference);
		if (order != null && paymentIntent != null && order.PaymentRef == null)
			await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Orders SET PaymentRef = {paymentIntent} WHERE Id = {order.Id} AND PaymentRef IS NULL");
		return order;
	}

	// brings an order in line with stripe: refundedCents is stripe's running total, dispute its dispute status.
	// an open or lost dispute, or a full refund, takes back everything the order gave (robux and the star code payout);
	// a partial refund takes back the same share; a won dispute gives it back. what was already taken is on the order,
	// so stripe sending the same event twice changes nothing. robux already spent leave the balance negative.
	private async Task ReverseStripePaymentAsync(StripeApi stripe, ILogger log, string? paymentIntent, string? invoiceId, long? refundedCents, string? disputeStatus)
	{
		var found = await FindStripeOrderAsync(stripe, paymentIntent, invoiceId);
		if (found == null)
		{
			log.LogWarning("stripe refund/dispute for {PaymentIntent}: no order found, nothing reversed", paymentIntent);
			return;
		}
		var now = DateTime.UtcNow;
		string? cancelSub = null;

		await using var tx = await _db.Database.BeginTransactionAsync();
		var o = await _db.Orders.FromSqlInterpolated($"SELECT * FROM Orders WITH (UPDLOCK, HOLDLOCK) WHERE Id = {found.Id}").FirstAsync();
		if (refundedCents is { } r && r > o.RefundedCents) o.RefundedCents = Math.Min(r, o.PriceCents);
		if (disputeStatus != null)
			o.Dispute = disputeStatus switch { "won" or "warning_closed" => "won", "lost" => "lost", _ => "open" };
		var all = o.Dispute is "open" or "lost" || (o.PriceCents > 0 && o.RefundedCents >= o.PriceCents);
		long Share(long whole) => all ? whole : o.PriceCents <= 0 ? 0 : (long)Math.Floor((double)whole * o.RefundedCents / o.PriceCents);
		var robux = Share(o.Robux) - o.ReversedRobux;
		var star = o.StarCodeUserId == null ? 0 : Share(o.StarCodeCents) - o.ReversedStarCents;
		var premium = o.Kind.StartsWith("Premium");

		if (robux != 0)
		{
			await GroupFunds.CreditUserAsync(_db, o.UserId, -robux);
			_db.Transactions.Add(new Database.Models.EconomyTransaction
			{
				UserId = o.UserId, Created = now, Type = premium ? "PremiumStipend" : "CurrencyPurchase", Amount = -robux, CurrencyType = "Robux",
				AgentType = "User", AgentId = 1, AgentName = "Roblox", ItemName = o.ProductName + (robux > 0 ? " (refunded)" : " (dispute won)")
			});
			o.ReversedRobux += robux;
		}
		if (star != 0 && o.StarCodeUserId is { } creator)
		{
			await _db.Database.ExecuteSqlInterpolatedAsync($"""
				MERGE Credits WITH (HOLDLOCK) AS t USING (SELECT {creator} AS UserId) AS s ON t.UserId = s.UserId
				WHEN MATCHED THEN UPDATE SET Cents = t.Cents - {star}
				WHEN NOT MATCHED THEN INSERT (UserId, Cents) VALUES ({creator}, {-star});
				""");
			_db.CreditTransactions.Add(new Database.Models.CreditTransaction
			{
				UserId = creator, Created = now, Type = "StarCodeReversal", Cents = -star,
				Description = "Star code " + o.StarCode + ": " + o.ProductName + (star > 0 ? " (refunded)" : " (dispute won)"), OrderId = o.Id
			});
			o.ReversedStarCents += star;
		}
		o.Status = o.Dispute == "open" ? "Disputed" : o.Dispute == "lost" ? "DisputeLost"
			: o.RefundedCents >= o.PriceCents && o.PriceCents > 0 ? "Refunded" : o.RefundedCents > 0 ? "PartRefunded" : "Completed";

		// premium ends on a dispute, or when the month being refunded is the current one
		if (premium && all && o.Dispute != "won")
		{
			var latest = await _db.Orders.AsNoTracking().Where(x => x.UserId == o.UserId && x.Kind.StartsWith("Premium")).MaxAsync(x => (long?)x.Id);
			var sub = await _db.Subscriptions.FromSqlInterpolated($"SELECT * FROM Subscriptions WITH (UPDLOCK, HOLDLOCK) WHERE UserId = {o.UserId}").FirstOrDefaultAsync();
			if (sub is { Status: "Active" } && (o.Dispute != null || latest == o.Id))
			{
				sub.Status = "Ended"; // the membership sync turns premiumfeatures off
				sub.AutoRenew = false;
				cancelSub = sub.StripeSubscriptionId;
			}
		}
		await _db.SaveChangesAsync();
		await tx.CommitAsync();
		log.LogInformation("stripe order {Order}: {Status}, robux taken back {Robux}, star cents taken back {Star}", o.Id, o.Status, robux, star);

		if (cancelSub != null)
		{
			var (st, doc) = await stripe.DeleteAsync("/v1/subscriptions/" + cancelSub);
			doc?.Dispose();
			if (st != 200 && st != 404) log.LogWarning("stripe subscription {Sub} couldn't be cancelled after a refund/dispute ({Status}), cancel it in the dashboard", cancelSub, st);
		}
	}

	// cancelled in stripe (or by us at the period's end), or stripe gave up on the card
	private async Task SyncStripeSubscriptionAsync(JsonElement s, bool deleted)
	{
		var id = StripeApi.Str(s, "id");
		if (id == null) return;
		var row = await _db.Subscriptions.FirstOrDefaultAsync(x => x.StripeSubscriptionId == id);
		if (row == null) return; // invoice.paid makes the row
		var status = StripeApi.Str(s, "status");
		var cancelling = (s.TryGetProperty("cancel_at_period_end", out var c) && c.ValueKind == JsonValueKind.True) || StripeApi.Num(s, "cancel_at") != null;
		row.AutoRenew = !cancelling;
		if (deleted || status == "canceled") row.Status = "Ended";
		else if (status is "unpaid" or "incomplete_expired") row.Status = "Lapsed";
		await _db.SaveChangesAsync();
	}
}
