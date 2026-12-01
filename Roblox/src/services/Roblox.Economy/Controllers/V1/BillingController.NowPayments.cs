using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Roblox.Economy.Controllers;

// paying with crypto (any coin NOWPayments takes, the buyer picks) through NOWPayments. Each checkout is one NOWPayments invoice priced in
// NowPayments:PriceCurrency; its order id carries the user, package and star code under an hmac tag (NowPaymentsApi), so
// nothing is stored until it's paid. What was paid is granted once, when the signed IPN says "finished"
// (Order.ExternalRef "np_<nonce>" is unique); the return page only watches for that order. Crypto can't be charged back, so
// there are no disputes; Premium bought this way is one month that doesn't renew by itself (it can be turned on from Roblox
// Credit afterwards like any other subscription). Site flag FFlagCryptoCheckoutEnabled, off unless set.
public partial class BillingController
{
	/// <summary>
	/// Starts a crypto payment: makes a NOWPayments invoice for the package and answers its url to send the browser to.
	/// </summary>
	/// <response code="400">1: That package doesn't exist. 4: You already have Roblox Premium. 5: That star code doesn't exist. 6: You can't use your own star code. 9: Too small for crypto (NowPayments:MinPriceCents).</response>
	/// <response code="403">7: Paying with crypto is unavailable right now.</response>
	/// <response code="502">8: NOWPayments didn't answer.</response>
	[HttpPost("/v1/checkout/crypto")]
	public async Task<IActionResult> CheckoutCrypto([FromBody] CheckoutBody body, [FromServices] NowPaymentsApi np, [FromServices] IConfiguration config,
		[FromServices] ILogger<BillingController> log)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (!np.Configured || !await _calls.FlagSetAsync("FFlagCryptoCheckoutEnabled")) return StatusCode(403, Err(7, "Paying with crypto is unavailable right now."));
		var p = Packages.FirstOrDefault(x => x.Id == body.productId);
		if (p == null) return BadRequest(Err(1, "That package doesn't exist."));
		var premium = p.Kind == "Premium";
		if (!await _calls.FlagOnAsync(premium ? "FFlagPremiumPurchasesEnabled" : "FFlagRobuxPurchasesEnabled"))
			return StatusCode(403, Err(7, premium ? "Buying Premium is disabled right now." : "Buying Rophux is disabled right now."));
		if (p.PriceCents < np.MinPriceCents)
			return BadRequest(Err(9, "This package is too small to pay with crypto. Pick a bigger one, or pay another way."));
		var (star, starError) = await StarForAsync(me.Value, body.starCode);
		if (starError != null) return starError;
		if (premium && await _db.Subscriptions.AnyAsync(x => x.UserId == me.Value && x.Status == "Active")) return BadRequest(Err(4, "You already have Rophix Premium."));

		var domain = config["Site:Domain"] ?? "rophix.lol";
		var site = (config["NowPayments:SiteUrl"] ?? config["Stripe:SiteUrl"] ?? "https://www." + domain).TrimEnd('/');
		var orderId = np.NewOrderId(me.Value, p.Id, star?.Code);
		var back = site + "/upgrades/paymentmethods?ap=" + Uri.EscapeDataString(p.Id);
		var invoice = new Dictionary<string, object>
		{
			["price_amount"] = p.PriceCents / 100m,
			["price_currency"] = np.PriceCurrency.ToLowerInvariant(),
			["order_id"] = orderId,
			["order_description"] = premium ? $"Rophix Premium, one month, {p.Robux:N0} credits" : $"{p.Robux:N0} Rophux",
			["ipn_callback_url"] = (config["NowPayments:IpnUrl"] ?? "https://billing." + domain + "/v1/nowpayments/ipn"),
			["success_url"] = back + "&np_order=" + Uri.EscapeDataString(orderId),
			["cancel_url"] = back + "&np_cancelled=1",
			["is_fixed_rate"] = np.FixedRate,
			["is_fee_paid_by_user"] = np.FeePaidByUser
		};
		if (np.PayCurrency.Length > 0) invoice["pay_currency"] = np.PayCurrency; // otherwise the buyer picks the coin
		var (st, doc) = await np.CreateInvoiceAsync(invoice);
		using (doc)
		{
			var url = doc == null ? null : NowPaymentsApi.Text(doc.RootElement, "invoice_url");
			if (st is < 200 or > 299 || url == null)
			{
				log.LogWarning("nowpayments invoice for {Product} failed ({Status}): {Body}", p.Id, st, doc?.RootElement.GetRawText());
				return StatusCode(502, Err(8, "Couldn't start the crypto payment. Try again later."));
			}
			return Ok(new { url, orderId });
		}
	}

	/// <summary>
	/// Where a crypto payment stands, for the page NOWPayments sends the browser back to: pending until the IPN has granted it.
	/// </summary>
	[HttpGet("/v1/checkout/crypto/orders/{orderId}")]
	public async Task<IActionResult> CryptoOrder(string orderId, [FromServices] NowPaymentsApi np)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var o = np.ReadOrderId(orderId);
		if (o == null || o.UserId != me.Value) return NotFound(Err(1, "The order does not exist."));
		var order = await _db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.ExternalRef == "np_" + o.Nonce && x.UserId == me.Value);
		if (order == null) return Ok(new { status = "pending" });
		var sub = order.Kind.StartsWith("Premium") ? await _db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == me.Value) : null;
		return Ok(new
		{
			status = "complete", orderId = order.Id, kind = order.Kind.StartsWith("Premium") ? "Premium" : "Robux", productName = order.ProductName, robux = order.Robux,
			price = order.PriceCents / 100.0, priceText = Money(order.PriceCents, order.Currency), renewsOn = sub?.RenewsOn, starCode = order.StarCode,
			robuxBalance = await GroupFunds.UserRobuxAsync(_db, me.Value)
		});
	}

	/// <summary>
	/// NOWPayments' IPN (x-nowpayments-sig, signed with NowPayments:IpnSecret). "finished" grants the order; "refunded" after a
	/// grant is logged for a person to sort out. Anything that fails answers 500 so NOWPayments sends it again.
	/// </summary>
	[HttpPost("/v1/nowpayments/ipn")]
	public async Task<IActionResult> NowPaymentsIpn([FromServices] NowPaymentsApi np, [FromServices] ILogger<BillingController> log)
	{
		using var ms = new MemoryStream();
		await Request.Body.CopyToAsync(ms);
		JsonDocument doc;
		try { doc = JsonDocument.Parse(ms.ToArray()); }
		catch (JsonException) { return BadRequest(Err(0, "Invalid body.")); }
		using (doc)
		{
			var ev = doc.RootElement;
			if (!np.SignatureOk(ev, Request.Headers["x-nowpayments-sig"].ToString())) return BadRequest(Err(0, "Invalid signature."));
			var status = NowPaymentsApi.Text(ev, "payment_status");
			var paymentId = NowPaymentsApi.Text(ev, "payment_id");
			var o = np.ReadOrderId(NowPaymentsApi.Text(ev, "order_id"));
			if (o == null)
			{
				log.LogWarning("nowpayments payment {Payment}: not one of the checkout's order ids, ignored", paymentId);
				return Ok(new { ignored = true });
			}
			if (status == "finished") await GrantNowPaymentsAsync(ev, o, paymentId, np, log);
			else if (status == "refunded" && await _db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.ExternalRef == "np_" + o.Nonce) is { } granted)
				log.LogWarning("nowpayments payment {Payment} was refunded after order {Order} was granted; take it back by hand", paymentId, granted.Id);
			else log.LogInformation("nowpayments payment {Payment} for user {User}: {Status}", paymentId, o.UserId, status);
			return Ok(new { received = true });
		}
	}

	// a finished payment of ours -> its order. it has to pay at least the package's price in our currency
	private async Task<Database.Models.Order?> GrantNowPaymentsAsync(JsonElement ev, NowPaymentsApi.OrderRef o, string? paymentId, NowPaymentsApi np, ILogger log)
	{
		var p = Packages.FirstOrDefault(x => x.Id == o.ProductId);
		var cents = NowPaymentsApi.Cents(ev, "price_amount");
		var currency = NowPaymentsApi.Text(ev, "price_currency")?.ToUpperInvariant();
		if (p == null || currency != np.PriceCurrency || cents == null || cents < p.PriceCents)
		{
			log.LogWarning("nowpayments payment {Payment}: {Amount} {Currency} doesn't pay for {Product}, nothing granted", paymentId, cents, currency, o.ProductId);
			return null;
		}
		var externalRef = "np_" + o.Nonce;
		if (await _db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.ExternalRef == externalRef) is { } done) return done;
		if (p.Kind != "Premium")
			return await GrantStripeAsync(o.UserId, p, o.StarCode, externalRef, currency, cents.Value, null, null, true, paymentId, "Crypto", false);

		// premium: a month from now, or on top of a membership bought meanwhile (one billed by stripe keeps its stripe billing)
		var active = await _db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == o.UserId && x.Status == "Active");
		if (active == null)
			return await GrantStripeAsync(o.UserId, p, o.StarCode, externalRef, currency, cents.Value, null, DateTime.UtcNow.AddMonths(1), true, paymentId, "Crypto", false);
		log.LogInformation("nowpayments payment {Payment}: user {User} already has premium, adding the month on top", paymentId, o.UserId);
		return await GrantStripeAsync(o.UserId, p, null, externalRef, currency, cents.Value, active.StripeSubscriptionId,
			active.StripeSubscriptionId != null ? active.RenewsOn : active.RenewsOn.AddMonths(1), false, paymentId, "Crypto", false);
	}
}
