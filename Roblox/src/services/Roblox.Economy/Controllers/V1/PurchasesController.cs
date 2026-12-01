using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Economy.Database;
using Roblox.ServiceDiscovery;
using System.Text;
using System.Text.Json;

namespace Roblox.Economy.Controllers;

/// <summary>
/// Item purchases. Hidden in the public 2021 swagger, shape taken from the 2021 item page js.
/// </summary>
[ApiController]
public class PurchasesController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	// who gets what from a sale, and when: Payouts.cs (30% fee, 70% seller, or 60% + 10% to another game's owner; pending 1 day)

	public PurchasesController(AppDbContext db, AuthClient auth, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_db = db;
		_auth = auth;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private async Task<(int status, JsonDocument? doc)> CallAsync(string service, string method, string path, object? body = null)
	{
		Service? svc;
		try { svc = await _resolver.GetServiceAsync(service); }
		catch { return (0, null); }
		if (svc == null || !svc.Endpoints.Any()) return (0, null);
		var ep = svc.PickEndpoint();
		using var client = _http.CreateClient();
		client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
		client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
		using var req = new HttpRequestMessage(new HttpMethod(method), path);
		if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
		try
		{
			using var res = await client.SendAsync(req);
			var text = await res.Content.ReadAsStringAsync();
			JsonDocument? doc = null;
			try { if (text.Length > 0) doc = JsonDocument.Parse(text); } catch { }
			return ((int)res.StatusCode, doc);
		}
		catch { return (0, null); }
	}

	public class PurchaseRequest
	{
		public int expectedCurrency { get; set; }
		public long expectedPrice { get; set; }
		public long expectedSellerId { get; set; }
		public long? expectedPromoId { get; set; }
		public long? userAssetId { get; set; }
		public string? saleLocationType { get; set; } // "Game" from in game prompts
		public long? saleLocationId { get; set; } // place id
	}

	private static string TypeDisplay(int t) => t switch
	{
		2 => "T-Shirt", 8 => "Hat", 11 => "Shirt", 12 => "Pants", 17 => "Head", 18 => "Face", 19 => "Gear",
		27 => "Torso", 28 => "Right Arm", 29 => "Left Arm", 30 => "Left Leg", 31 => "Right Leg", 32 => "Package",
		41 => "Hair Accessory", 42 => "Face Accessory", 43 => "Neck Accessory", 44 => "Shoulder Accessory",
		45 => "Front Accessory", 46 => "Back Accessory", 47 => "Waist Accessory", 61 => "Emote",
		>= 48 and <= 56 => "Animation", _ => "Asset"
	};

	private static readonly HashSet<int> Wearable = new() { 2, 8, 11, 12, 17, 18, 19, 27, 28, 29, 30, 31, 32, 41, 42, 43, 44, 45, 46, 47, 48, 50, 51, 52, 53, 54, 55, 61 };

	// failures still answer 200, the 2021 page checks statusCode inside the body
	private IActionResult Fail(long productId, string reason, string title, string msg, string div, long price = 0, long shortfall = 0, long assetId = 0) => Ok(new
	{
		purchased = false,
		reason,
		productId,
		statusCode = 500,
		title,
		errorMsg = msg,
		showDivId = div,
		shortfallPrice = shortfall,
		balanceAfterSale = 0,
		expectedPrice = price,
		currency = 1,
		price,
		assetId
	});

	/// <summary>
	/// Buys a catalog item with robux.
	/// </summary>
	[HttpPost("/v1/purchases/products/{productId}")]
	public async Task<IActionResult> Purchase(long productId, [FromBody] PurchaseRequest body)
	{
		var session = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		if (session == null)
			return new UnauthorizedObjectResult(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
		return await PurchaseCoreAsync(productId, session.UserId, body);
	}

	/// <summary>
	/// Same purchase for apiproxy (legacy marketplace/purchase from game clients), user id from the caller.
	/// </summary>
	[HttpPost("/i1/purchases/products/{productId}")]
	public async Task<IActionResult> InternalPurchase(long productId, [FromQuery] long userId, [FromBody] PurchaseRequest body)
	{
		if (!KeyOk()) return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };
		return await PurchaseCoreAsync(productId, userId, body);
	}

	private async Task<IActionResult> PurchaseCoreAsync(long productId, long me, PurchaseRequest body)
	{
		if (body.userAssetId is > 0) return await ResalePurchaseAsync(productId, me, body);

		// game passes and developer products have their own product ids, games knows them
		var (gst0, gdoc) = await CallAsync("games", "GET", "/i1/products/" + productId);
		if (gst0 == 200 && gdoc != null)
		{
			using var _g = gdoc;
			var kind = gdoc.RootElement.GetProperty("kind").GetString();
			if (kind == "GamePass") return await GamePassPurchaseAsync(productId, me, body, gdoc.RootElement);
			if (kind == "GamePaidAccess") return await PaidAccessPurchaseAsync(productId, me, body, gdoc.RootElement);
			return await DevProductPurchaseAsync(productId, me, body.expectedPrice, null, body.saleLocationId ?? 0, gdoc.RootElement);
		}

		var (st, itemDoc) = await CallAsync("catalog", "GET", "/i1/items/" + productId);
		if (st != 200 || itemDoc == null)
			return await BundlePurchaseAsync(productId, me, body.expectedPrice, await AffiliateAsync(body)); // bundles (app / in game prompt), catalog owns them
		using var _d = itemDoc;
		var item = itemDoc.RootElement;
		long L(string n) => item.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
		bool B(string n) => item.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
		var name = item.TryGetProperty("name", out var nv) ? nv.GetString() ?? "" : "";
		var price = L("priceRobux");
		var typeId = (int)L("assetTypeId");
		var creatorId = L("creatorId");
		var groupMade = L("creatorType") == 2; // group store item, the cut goes to group funds
		var limited = B("isLimited") || B("isLimitedUnique");
		var stockLeft = item.TryGetProperty("stock", out var sv) && sv.ValueKind == JsonValueKind.Number ? sv.GetInt32() : (int?)null;

		if (!B("isForSale") || stockLeft <= 0 || await HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.HiddenAssets>().IsHiddenAsync(productId)) // hidden: next version of an unopened gift
			return Fail(productId, "NotForSale", "Item Unavailable", "This item is not currently for sale.", "TransactionFailureView", price, 0, productId);
		if (body.expectedPrice != price)
			return Fail(productId, "PriceChanged", "Item Price Has Changed", "The price of this item has changed. Please try again.", "PriceChangedView", price, 0, productId);
		if (body.expectedSellerId != 0 && body.expectedSellerId != creatorId)
			return Fail(productId, "SellerChanged", "Item Unavailable", "The seller of this item has changed.", "TransactionFailureView", price, 0, productId);

		var (ost, owns) = await CallAsync("inventory", "GET", "/i1/ownerships/check?userId=" + me + "&assetId=" + productId);
		if (ost == 200 && owns != null && owns.RootElement.TryGetProperty("owns", out var o) && o.ValueKind == JsonValueKind.True)
			return Fail(productId, "AlreadyOwned", "Already Owned", "You already own this item.", "TransactionFailureView", price, 0, productId);

		// atomic take, balance can not go negative under parallel buys
		if (price > 0)
		{
			var taken = await _db.Database.ExecuteSqlInterpolatedAsync(
				$"UPDATE Balances SET Robux = Robux - {price} WHERE UserId = {me} AND Robux >= {price}");
			if (taken == 0)
			{
				var have = (await _db.Balances.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == me))?.Robux ?? 0;
				return Fail(productId, "InsufficientFunds", "Insufficient Funds", "You need more Rophux to buy this item.", "InsufficientFundsView", price, price - have, productId);
			}
		}

		async Task Refund()
		{
			if (price > 0) await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Balances SET Robux = Robux + {price} WHERE UserId = {me}");
		}

		var (sold, _) = await CallAsync("catalog", "POST", "/i1/items/" + productId + "/sold");
		if (sold != 200)
		{
			await Refund();
			return Fail(productId, "NotForSale", "Item Unavailable", "This item is sold out.", "TransactionFailureView", price, 0, productId);
		}

		var (gst, grant) = await CallAsync("inventory", "POST", "/i1/ownerships",
			new { userId = me, assetId = productId, assetTypeId = typeId, name, limited, once = true });
		grant?.Dispose();
		if (gst != 200)
		{
			await Refund();
			await CallAsync("catalog", "POST", "/i1/items/" + productId + "/unsold");
			if (gst == 409) // a parallel buy of the same item got there first
				return Fail(productId, "AlreadyOwned", "Already Owned", "You already own this item.", "TransactionFailureView", price, 0, productId);
			return Fail(productId, "TransactionFailed", "Purchase Failed", "Something went wrong, you have not been charged.", "TransactionFailureView", price, 0, productId);
		}

		var now = DateTime.UtcNow;
		string sellerName = "";
		if (price > 0)
		{
			_db.Transactions.Add(new Database.Models.EconomyTransaction
			{
				UserId = me, Created = now, Type = "Purchase", Amount = -price, CurrencyType = "Robux",
				AgentType = groupMade ? "Group" : "User", AgentId = creatorId, AgentName = sellerName,
				ItemId = productId, ItemName = name, ItemType = "Asset"
			});
			// bought inside a game: that game's owner is the affiliate (10%) unless they made the item
			await Payouts.PayAsync(_db, me, new Party(creatorId, groupMade), await AffiliateAsync(body), price, productId, name, "Asset", now);
			await _db.SaveChangesAsync();
		}

		var after = (await _db.Balances.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == me))?.Robux ?? 0;
		return Ok(new
		{
			purchased = true,
			reason = "Success",
			productId,
			statusCode = 200,
			title = "Purchase Completed",
			errorMsg = "",
			showDivId = "CompletedView",
			shortfallPrice = 0,
			balanceAfterSale = after,
			expectedPrice = price,
			currency = 1,
			price,
			assetId = productId,
			assetName = name,
			assetType = TypeDisplay(typeId),
			assetTypeDisplayName = TypeDisplay(typeId),
			assetIsWearable = Wearable.Contains(typeId),
			sellerName,
			transactionVerb = "bought",
			isMultiPrivateSale = false
		});
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) && string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	// things that belong to a game (passes, developer products, paid access, private servers): its owner gets 70%, pending
	private Task PaySellerAsync(long me, long creatorId, bool groupMade, long price, long itemId, string name, string itemType) =>
		Payouts.PayAsync(_db, me, new Party(creatorId, groupMade), null, price, itemId, name, itemType, DateTime.UtcNow);

	// the owner of the game a purchase was made in (saleLocationType "Game", saleLocationId = its place), null on the site
	private async Task<Party?> AffiliateAsync(PurchaseRequest body)
	{
		if (!string.Equals(body.saleLocationType, "Game", StringComparison.OrdinalIgnoreCase) || body.saleLocationId is not > 0) return null;
		var (pst, place) = await CallAsync("games", "GET", "/i1/places/" + body.saleLocationId);
		using (place)
		{
			if (pst != 200 || place == null || !place.RootElement.TryGetProperty("universeId", out var uv) || uv.ValueKind != JsonValueKind.Number) return null;
			var (ust, uni) = await CallAsync("games", "GET", "/i1/universes/" + uv.GetInt64());
			using (uni)
			{
				if (ust != 200 || uni == null) return null;
				var u = uni.RootElement;
				return new Party(u.GetProperty("creatorId").GetInt64(), u.GetProperty("creatorType").GetString() == "Group");
			}
		}
	}

	// atomic take, balance can not go negative under parallel buys
	private async Task<bool> TakeAsync(long me, long price) => price <= 0 ||
		await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Balances SET Robux = Robux - {price} WHERE UserId = {me} AND Robux >= {price}") > 0;

	private Task RefundAsync(long me, long price) => price <= 0 ? Task.CompletedTask
		: _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Balances SET Robux = Robux + {price} WHERE UserId = {me}");

	private async Task<long> BalanceAsync(long me) => (await _db.Balances.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == me))?.Robux ?? 0;

	// catalog charges and grants the parts, this only shapes the reply like every other purchase
	private async Task<IActionResult> BundlePurchaseAsync(long bundleId, long me, long expectedPrice, Party? affiliate)
	{
		var where = affiliate == null ? "" : "&affiliateId=" + affiliate.Id + "&affiliateType=" + (affiliate.IsGroup ? "Group" : "User");
		var (st, doc) = await CallAsync("catalog", "POST", "/i1/bundles/" + bundleId + "/purchase?userId=" + me + "&expectedPrice=" + expectedPrice + where);
		if (st != 200 || doc == null)
			return Fail(bundleId, "InvalidProduct", "Item Unavailable", "This item is not available.", "TransactionFailureView");
		using var _d = doc;
		var r = doc.RootElement;
		var reason = r.GetProperty("reason").GetString() ?? "TransactionFailed";
		var price = r.GetProperty("price").GetInt64();
		var name = r.GetProperty("name").GetString() ?? "";
		return reason switch
		{
			"Success" => Ok(new
			{
				purchased = true, reason, productId = bundleId, statusCode = 200, title = "Purchase Completed", errorMsg = "", showDivId = "CompletedView",
				shortfallPrice = 0, balanceAfterSale = await BalanceAsync(me), expectedPrice = price, currency = 1, price, assetId = bundleId, assetName = name,
				assetType = "Bundle", assetTypeDisplayName = "Bundle", assetIsWearable = true, sellerName = "", transactionVerb = "bought", isMultiPrivateSale = false
			}),
			"AlreadyOwned" => Fail(bundleId, reason, "Already Owned", "You already own this item.", "TransactionFailureView", price, 0, bundleId),
			"PriceChanged" => Fail(bundleId, reason, "Item Price Has Changed", "The price of this item has changed. Please try again.", "PriceChangedView", price, 0, bundleId),
			"InsufficientFunds" => Fail(bundleId, reason, "Insufficient Funds", "You need more Rophux to buy this item.", "InsufficientFundsView", price, price - await BalanceAsync(me), bundleId),
			_ => Fail(bundleId, reason, "Item Unavailable", "This item is not currently for sale.", "TransactionFailureView", price, 0, bundleId)
		};
	}

	/// <summary>
	/// Product info with whether the caller can buy it (the app's bundle prompt asks this before buying).
	/// </summary>
	[HttpGet("/v1/products/{productId}")]
	public async Task<IActionResult> Product(long productId, [FromQuery] bool showPurchasable = false)
	{
		var session = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		if (session == null)
			return new UnauthorizedObjectResult(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
		var (st, doc) = await CallAsync("catalog", "GET", "/i1/bundles/" + productId + "/purchasable?userId=" + session.UserId);
		if (st != 200 || doc == null)
			return NotFound(new { errors = new[] { new { code = 1, message = "The product does not exist." } } });
		using var _d = doc;
		var r = doc.RootElement;
		var purchasable = r.GetProperty("purchasable").ValueKind == JsonValueKind.True;
		var price = r.GetProperty("price").GetInt64();
		var reason = r.TryGetProperty("reason", out var rv) && rv.ValueKind == JsonValueKind.String ? rv.GetString() : null;
		if (purchasable && price > await BalanceAsync(session.UserId)) { purchasable = false; reason = "InsufficientFunds"; }
		return Ok(new
		{
			productId, name = r.GetProperty("name").GetString(), price,
			purchasable = showPurchasable ? purchasable : (bool?)null, reason = showPurchasable ? reason : null
		});
	}

	// game pass: same 70% split, ownership lives in the games service
	private async Task<IActionResult> GamePassPurchaseAsync(long productId, long me, PurchaseRequest body, JsonElement g)
	{
		var passId = g.GetProperty("gamePassId").GetInt64();
		var name = g.GetProperty("name").GetString() ?? "";
		var price = g.GetProperty("price").GetInt64();
		var creatorId = g.GetProperty("creatorId").GetInt64();
		var sellerName = g.GetProperty("creatorName").GetString() ?? "";
		var groupMade = g.GetProperty("creatorType").GetInt32() == 2;
		if (g.GetProperty("isForSale").ValueKind != JsonValueKind.True)
			return Fail(productId, "NotForSale", "Item Unavailable", "This item is not currently for sale.", "TransactionFailureView", price, 0, passId);
		if (body.expectedPrice != price)
			return Fail(productId, "PriceChanged", "Item Price Has Changed", "The price of this item has changed. Please try again.", "PriceChangedView", price, 0, passId);
		if (body.expectedSellerId != 0 && body.expectedSellerId != creatorId)
			return Fail(productId, "SellerChanged", "Item Unavailable", "The seller of this item has changed.", "TransactionFailureView", price, 0, passId);
		var (ost, owns) = await CallAsync("games", "GET", "/i1/game-passes/" + passId + "/owners/" + me);
		if (ost == 200 && owns != null && owns.RootElement.TryGetProperty("owns", out var o) && o.ValueKind == JsonValueKind.True)
			return Fail(productId, "AlreadyOwned", "Already Owned", "You already own this item.", "TransactionFailureView", price, 0, passId);

		if (!await TakeAsync(me, price))
			return Fail(productId, "InsufficientFunds", "Insufficient Funds", "You need more Rophux to buy this item.", "InsufficientFundsView", price, price - await BalanceAsync(me), passId);
		var (gst, _) = await CallAsync("games", "POST", "/i1/game-passes/" + passId + "/owners", new { userId = me });
		if (gst != 200)
		{
			await RefundAsync(me, price);
			return gst == 409
				? Fail(productId, "AlreadyOwned", "Already Owned", "You already own this item.", "TransactionFailureView", price, 0, passId)
				: Fail(productId, "TransactionFailed", "Purchase Failed", "Something went wrong, you have not been charged.", "TransactionFailureView", price, 0, passId);
		}

		if (price > 0)
		{
			_db.Transactions.Add(new Database.Models.EconomyTransaction
			{
				UserId = me, Created = DateTime.UtcNow, Type = "Purchase", Amount = -price, CurrencyType = "Robux",
				AgentType = groupMade ? "Group" : "User", AgentId = creatorId, AgentName = sellerName,
				ItemId = passId, ItemName = name, ItemType = "GamePass"
			});
			await PaySellerAsync(me, creatorId, groupMade, price, passId, name, "GamePass");
			await _db.SaveChangesAsync();
		}
		return Ok(new
		{
			purchased = true, reason = "Success", productId, statusCode = 200, title = "Purchase Completed", errorMsg = "",
			showDivId = "CompletedView", shortfallPrice = 0, balanceAfterSale = await BalanceAsync(me), expectedPrice = price, currency = 1, price,
			assetId = passId, assetName = name, assetType = "Game Pass", assetTypeDisplayName = "Game Pass", assetIsWearable = false,
			sellerName, transactionVerb = "bought", isMultiPrivateSale = false
		});
	}

	// developer product: charge, pay the creator, leave a receipt for the game server's ProcessReceipt
	private async Task<IActionResult> DevProductPurchaseAsync(long productId, long me, long expectedPrice, string? requestId, long placeId, JsonElement g)
	{
		var name = g.GetProperty("name").GetString() ?? "";
		var price = g.GetProperty("price").GetInt64();
		var creatorId = g.GetProperty("creatorId").GetInt64();
		var sellerName = g.GetProperty("creatorName").GetString() ?? "";
		var groupMade = g.GetProperty("creatorType").GetInt32() == 2;
		if (expectedPrice != price)
			return Fail(productId, "PriceChanged", "Item Price Has Changed", "The price of this item has changed. Please try again.", "PriceChangedView", price, 0, productId);
		if (!await TakeAsync(me, price))
			return Fail(productId, "InsufficientFunds", "Insufficient Funds", "You need more Rophux to buy this item.", "InsufficientFundsView", price, price - await BalanceAsync(me), productId);
		var (rst, rdoc) = await CallAsync("games", "POST", "/i1/receipts", new { userId = me, productId, price, placeId, requestId });
		if (rst != 200 || rdoc == null)
		{
			await RefundAsync(me, price);
			return Fail(productId, "TransactionFailed", "Purchase Failed", "Something went wrong, you have not been charged.", "TransactionFailureView", price, 0, productId);
		}
		using var _r = rdoc;
		var receipt = rdoc.RootElement.GetProperty("receipt").GetString() ?? "";
		if (rdoc.RootElement.TryGetProperty("duplicate", out var dv) && dv.ValueKind == JsonValueKind.True)
			await RefundAsync(me, price); // retried prompt with the same requestId, the first charge stands
		else if (price > 0)
		{
			_db.Transactions.Add(new Database.Models.EconomyTransaction
			{
				UserId = me, Created = DateTime.UtcNow, Type = "Purchase", Amount = -price, CurrencyType = "Robux",
				AgentType = groupMade ? "Group" : "User", AgentId = creatorId, AgentName = sellerName,
				ItemId = productId, ItemName = name, ItemType = "DeveloperProduct"
			});
			await PaySellerAsync(me, creatorId, groupMade, price, productId, name, "DeveloperProduct");
			await _db.SaveChangesAsync();
		}
		return Ok(new
		{
			purchased = true, reason = "Success", productId, statusCode = 200, title = "Purchase Completed", errorMsg = "",
			showDivId = "CompletedView", shortfallPrice = 0, balanceAfterSale = await BalanceAsync(me), expectedPrice = price, currency = 1, price,
			assetId = 0, assetName = name, assetType = "Developer Product", assetTypeDisplayName = "Developer Product", assetIsWearable = false,
			sellerName, transactionVerb = "bought", isMultiPrivateSale = false, receipt
		});
	}

	// paid access: buy the right to play a game, ownership lives in the games service
	private async Task<IActionResult> PaidAccessPurchaseAsync(long productId, long me, PurchaseRequest body, JsonElement g)
	{
		var universeId = g.GetProperty("universeId").GetInt64();
		var placeId = g.GetProperty("rootPlaceId").GetInt64();
		var name = g.GetProperty("name").GetString() ?? "";
		var price = g.GetProperty("price").GetInt64();
		var creatorId = g.GetProperty("creatorId").GetInt64();
		var sellerName = g.GetProperty("creatorName").GetString() ?? "";
		var groupMade = g.GetProperty("creatorType").GetInt32() == 2;
		if (g.GetProperty("isForSale").ValueKind != JsonValueKind.True)
			return Fail(productId, "NotForSale", "Item Unavailable", "This item is not currently for sale.", "TransactionFailureView", price, 0, placeId);
		if (body.expectedPrice != price)
			return Fail(productId, "PriceChanged", "Item Price Has Changed", "The price of this item has changed. Please try again.", "PriceChangedView", price, 0, placeId);
		var (ost, owns) = await CallAsync("games", "GET", "/i1/universes/" + universeId + "/access/" + me);
		if (ost == 200 && owns != null && owns.RootElement.TryGetProperty("owns", out var o) && o.ValueKind == JsonValueKind.True)
			return Fail(productId, "AlreadyOwned", "Already Owned", "You already own this item.", "TransactionFailureView", price, 0, placeId);
		if (!groupMade && creatorId == me)
			return Fail(productId, "CannotBuyOwnItem", "Item Unavailable", "You can't buy your own item.", "TransactionFailureView", price, 0, placeId);

		if (!await TakeAsync(me, price))
			return Fail(productId, "InsufficientFunds", "Insufficient Funds", "You need more Rophux to buy this item.", "InsufficientFundsView", price, price - await BalanceAsync(me), placeId);
		var (gst, _) = await CallAsync("games", "POST", "/i1/universes/" + universeId + "/access", new { userId = me });
		if (gst != 200)
		{
			await RefundAsync(me, price);
			return Fail(productId, gst == 409 ? "AlreadyOwned" : "TransactionFailed", gst == 409 ? "Already Owned" : "Purchase Failed",
				gst == 409 ? "You already own this item." : "Something went wrong, you have not been charged.", "TransactionFailureView", price, 0, placeId);
		}
		_db.Transactions.Add(new Database.Models.EconomyTransaction
		{
			UserId = me, Created = DateTime.UtcNow, Type = "Purchase", Amount = -price, CurrencyType = "Robux",
			AgentType = groupMade ? "Group" : "User", AgentId = creatorId, AgentName = sellerName,
			ItemId = placeId, ItemName = name, ItemType = "Place"
		});
		await PaySellerAsync(me, creatorId, groupMade, price, placeId, name, "Place");
		await _db.SaveChangesAsync();
		return Ok(new
		{
			purchased = true, reason = "Success", productId, statusCode = 200, title = "Purchase Completed", errorMsg = "",
			showDivId = "CompletedView", shortfallPrice = 0, balanceAfterSale = await BalanceAsync(me), expectedPrice = price, currency = 1, price,
			assetId = placeId, assetName = name, assetType = "Game", assetTypeDisplayName = "Game", assetIsWearable = false,
			sellerName, transactionVerb = "bought", isMultiPrivateSale = false
		});
	}

	public class ChargeBody
	{
		public long userId { get; set; }
		public long price { get; set; }
		public long sellerId { get; set; }
		public int sellerType { get; set; } // 1 user, 2 group
		public string? sellerName { get; set; }
		public long itemId { get; set; }
		public string? itemName { get; set; }
		public string? itemType { get; set; }
		public bool sink { get; set; } // paid to Roblox (video slots), no seller cut
	}

	/// <summary>
	/// Charges a user for something another service sells (private server months), creator gets 70%.
	/// </summary>
	[HttpPost("/i1/charges")]
	public async Task<IActionResult> Charge([FromBody] ChargeBody b)
	{
		if (!KeyOk()) return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };
		if (b.price < 0) return BadRequest(new { ok = false, reason = "InvalidPrice", balance = 0L });
		if (!await TakeAsync(b.userId, b.price))
			return Ok(new { ok = false, reason = "InsufficientFunds", balance = await BalanceAsync(b.userId) });
		if (b.price > 0)
		{
			var groupMade = b.sellerType == 2;
			_db.Transactions.Add(new Database.Models.EconomyTransaction
			{
				UserId = b.userId, Created = DateTime.UtcNow, Type = "Purchase", Amount = -b.price, CurrencyType = "Robux",
				AgentType = groupMade ? "Group" : "User", AgentId = b.sink ? 1 : b.sellerId, AgentName = b.sink ? "Roblox" : b.sellerName ?? "",
				ItemId = b.itemId, ItemName = b.itemName ?? "", ItemType = b.itemType ?? ""
			});
			if (!b.sink) await PaySellerAsync(b.userId, b.sellerId, groupMade, b.price, b.itemId, b.itemName ?? "", b.itemType ?? "");
			await _db.SaveChangesAsync();
		}
		return Ok(new { ok = true, reason = "Success", balance = await BalanceAsync(b.userId) });
	}

	public class DevProductBody
	{
		public long expectedPrice { get; set; }
		public string? requestId { get; set; }
		public long? placeId { get; set; }
	}

	/// <summary>
	/// Buys a developer product in game (DFFlagNewEconomyDeveloperProductUrl path).
	/// </summary>
	[HttpPost("/v2/developer-products/{productId}/purchase")]
	public async Task<IActionResult> DevProductPurchase(long productId, [FromBody] DevProductBody body)
	{
		var session = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		if (session == null)
			return new UnauthorizedObjectResult(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
		return await DevProductCoreAsync(productId, session.UserId, body);
	}

	/// <summary>
	/// Developer product purchase for apiproxy (legacy marketplace/submitpurchase).
	/// </summary>
	[HttpPost("/i1/developer-products/{productId}/purchase")]
	public async Task<IActionResult> InternalDevProductPurchase(long productId, [FromQuery] long userId, [FromBody] DevProductBody body)
	{
		if (!KeyOk()) return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };
		return await DevProductCoreAsync(productId, userId, body);
	}

	private async Task<IActionResult> DevProductCoreAsync(long productId, long me, DevProductBody body)
	{
		var (st, doc) = await CallAsync("games", "GET", "/i1/products/" + productId);
		if (st != 200 || doc == null || doc.RootElement.GetProperty("kind").GetString() != "DeveloperProduct")
			return Fail(productId, "InvalidProduct", "Item Unavailable", "This item is not available.", "TransactionFailureView");
		using var _d = doc;
		return await DevProductPurchaseAsync(productId, me, body.expectedPrice, body.requestId, body.placeId ?? 0, doc.RootElement);
	}

	// 2021 resale: buyer pays listing price, seller gets 70%, copy moves between inventories
	private async Task<IActionResult> ResalePurchaseAsync(long assetId, long me, PurchaseRequest body)
	{
		var uaid = body.userAssetId!.Value;
		var price = body.expectedPrice;
		var listing = await _db.ResaleListings.AsNoTracking().FirstOrDefaultAsync(x => x.UserAssetId == uaid);
		if (listing == null || listing.AssetId != assetId || await HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.HiddenAssets>().IsHiddenAsync(assetId))
			return Fail(assetId, "NotForSale", "Item Unavailable", "This item is no longer for sale.", "TransactionFailureView", price, 0, assetId);
		if (listing.Price != price)
			return Fail(assetId, "PriceChanged", "Item Price Has Changed", "The price of this item has changed. Please try again.", "PriceChangedView", listing.Price, 0, assetId);
		if (body.expectedSellerId != 0 && listing.SellerId != body.expectedSellerId)
			return Fail(assetId, "SellerChanged", "Item Unavailable", "The seller of this item has changed.", "TransactionFailureView", price, 0, assetId);
		if (listing.SellerId == me)
			return Fail(assetId, "CannotBuyOwnItem", "Item Unavailable", "You can't buy your own item.", "TransactionFailureView", price, 0, assetId);

		// claim the listing first, two buyers cant both get it
		var claimed = await _db.Database.ExecuteSqlInterpolatedAsync(
			$"DELETE FROM ResaleListings WHERE UserAssetId = {uaid} AND Price = {price} AND SellerId = {listing.SellerId}");
		if (claimed == 0)
			return Fail(assetId, "NotForSale", "Item Unavailable", "This item is no longer for sale.", "TransactionFailureView", price, 0, assetId);

		async Task Relist()
		{
			_db.ResaleListings.Add(listing);
			try { await _db.SaveChangesAsync(); } catch { }
			_db.ChangeTracker.Clear();
		}

		var taken = await _db.Database.ExecuteSqlInterpolatedAsync(
			$"UPDATE Balances SET Robux = Robux - {price} WHERE UserId = {me} AND Robux >= {price}");
		if (taken == 0)
		{
			await Relist();
			var have = (await _db.Balances.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == me))?.Robux ?? 0;
			return Fail(assetId, "InsufficientFunds", "Insufficient Funds", "You need more Rophux to buy this item.", "InsufficientFundsView", price, price - have, assetId);
		}

		var (tst, moved) = await CallAsync("inventory", "POST", "/i1/transfer", new { userAssetId = uaid, fromUserId = listing.SellerId, toUserId = me });
		if (tst != 200 || moved == null)
		{
			await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Balances SET Robux = Robux + {price} WHERE UserId = {me}");
			await Relist();
			return Fail(assetId, "TransactionFailed", "Purchase Failed", "This copy is no longer available, you have not been charged.", "TransactionFailureView", price, 0, assetId);
		}
		var stillOwns = moved.RootElement.TryGetProperty("stillOwnsAnother", out var so) && so.ValueKind == JsonValueKind.True;
		moved.Dispose();

		var now = DateTime.UtcNow;
		string? itemName = null; // for the transactions page
		var (nst, nameDoc) = await CallAsync("catalog", "GET", "/i1/items/" + assetId);
		using (nameDoc) if (nst == 200 && nameDoc != null && nameDoc.RootElement.TryGetProperty("name", out var inv)) itemName = inv.GetString();
		_db.Transactions.Add(new Database.Models.EconomyTransaction
		{
			UserId = me, Created = now, Type = "Purchase", Amount = -price, CurrencyType = "Robux", AgentType = "User", AgentId = listing.SellerId,
			ItemId = assetId, ItemName = itemName, ItemType = "Asset"
		});
		// the reseller gets 70%, pending like any sale
		await Payouts.PayAsync(_db, me, new Party(listing.SellerId, false), null, price, assetId, itemName, "Asset", now);
		_db.ResaleSales.Add(new Database.Models.ResaleSale
		{
			AssetId = assetId, UserAssetId = uaid, SellerId = listing.SellerId, BuyerId = me, Price = price, Created = now
		});
		// recent average price, roblox style 90/10 blend
		var stat = await _db.AssetStats.FindAsync(assetId);
		if (stat == null) _db.AssetStats.Add(new Database.Models.AssetStat { AssetId = assetId, Sales = 1, RecentAveragePrice = price });
		else
		{
			stat.Sales += 1;
			stat.RecentAveragePrice = stat.RecentAveragePrice <= 0 ? price : (long)Math.Round(stat.RecentAveragePrice * 0.9 + price * 0.1);
		}
		await _db.SaveChangesAsync();

		if (!stillOwns)
		{
			// sold their last one, take it off them
			var (wst, _) = await CallAsync("avatar", "POST", "/i1/avatars/" + listing.SellerId + "/take-off/" + assetId);
			if (wst == 200) await CallAsync("thumbnails", "POST", "/i1/cache/invalidate", new { userId = listing.SellerId });
		}

		var (ist, itemDoc) = await CallAsync("catalog", "GET", "/i1/items/" + assetId);
		var name = "";
		var typeId = 0;
		if (ist == 200 && itemDoc != null)
		{
			using (itemDoc)
			{
				name = itemDoc.RootElement.TryGetProperty("name", out var nv) ? nv.GetString() ?? "" : "";
				typeId = itemDoc.RootElement.TryGetProperty("assetTypeId", out var tv) && tv.ValueKind == JsonValueKind.Number ? tv.GetInt32() : 0;
			}
		}
		var after = (await _db.Balances.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == me))?.Robux ?? 0;
		return Ok(new
		{
			purchased = true,
			reason = "Success",
			productId = assetId,
			statusCode = 200,
			title = "Purchase Completed",
			errorMsg = "",
			showDivId = "CompletedView",
			shortfallPrice = 0,
			balanceAfterSale = after,
			expectedPrice = price,
			currency = 1,
			price,
			assetId,
			assetName = name,
			assetType = TypeDisplay(typeId),
			assetTypeDisplayName = TypeDisplay(typeId),
			assetIsWearable = Wearable.Contains(typeId),
			sellerName = "",
			transactionVerb = "bought",
			isMultiPrivateSale = false
		});
	}
}
