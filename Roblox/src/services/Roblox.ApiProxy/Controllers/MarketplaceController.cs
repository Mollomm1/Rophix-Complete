using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Roblox.Authentication.Client;
using Roblox.ServiceDiscovery;

namespace Roblox.ApiProxy.Controllers;

/// <summary>
/// What the 2021 client/RCC call for MarketplaceService: game pass + developer product info, ownership,
/// legacy purchase paths, and the game server's receipt loop (ProcessReceipt).
/// </summary>
[ApiController]
public class MarketplaceController : ControllerBase
{
	private readonly AuthClient _auth;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public MarketplaceController(AuthClient auth, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_auth = auth;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static IActionResult Missing(string what = "The item is invalid.") => new ObjectResult(
		new { errors = new[] { new { code = 0, message = what } } }) { StatusCode = 404 };

	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;

	private async Task<(int status, JsonDocument? doc)> CallAsync(string service, string method, string path, object? body = null)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			if (svc == null || !svc.Endpoints.Any()) return (503, null);
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
			client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
			using var req = new HttpRequestMessage(new HttpMethod(method), path);
			if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
			using var res = await client.SendAsync(req);
			var text = await res.Content.ReadAsStringAsync();
			return ((int)res.StatusCode, string.IsNullOrEmpty(text) ? null : JsonDocument.Parse(text));
		}
		catch { return (503, null); }
	}

	// form or query, old clients post urlencoded bodies
	private string? P(string name)
	{
		if (Request.HasFormContentType && Request.Form.TryGetValue(name, out var f)) return f.ToString();
		foreach (var kv in Request.Query)
			if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) return kv.Value.ToString();
		if (Request.HasFormContentType)
			foreach (var kv in Request.Form)
				if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) return kv.Value.ToString();
		return null;
	}

	private long PL(string name) => long.TryParse(P(name), out var v) ? v : 0;

	/// <summary>
	/// Game pass product info (GetProductInfo with InfoType.GamePass, purchase prompt).
	/// </summary>
	[HttpGet("/marketplace/game-pass-product-info")]
	public async Task<IActionResult> GamePassInfo([FromQuery] long? gamePassId)
	{
		if (gamePassId == null) return Missing("The asset is invalid.");
		var (st, doc) = await CallAsync("games", "GET", "/i1/game-passes/" + gamePassId.Value + "/product-info");
		if (st != 200 || doc == null) return Missing("The asset is invalid.");
		using var _d = doc;
		return Content(doc.RootElement.GetRawText(), "application/json");
	}

	/// <summary>
	/// Developer product info (GetProductInfo with InfoType.Product, PromptProductPurchase).
	/// </summary>
	[HttpGet("/marketplace/productDetails")]
	public async Task<IActionResult> ProductDetails([FromQuery] long? productId)
	{
		if (productId == null) return Missing("The product is invalid.");
		var (st, doc) = await CallAsync("games", "GET", "/i1/products/" + productId.Value);
		if (st != 200 || doc == null) return Missing("The product is invalid.");
		using var _d = doc;
		var g = doc.RootElement;
		var kind = g.GetProperty("kind").GetString();
		var pass = kind == "GamePass";
		return new JsonResult(new
		{
			TargetId = kind switch
			{
				"GamePass" => g.GetProperty("gamePassId").GetInt64(),
				"GamePaidAccess" => g.GetProperty("rootPlaceId").GetInt64(),
				_ => g.GetProperty("developerProductId").GetInt64()
			},
			ProductType = kind switch { "GamePass" => "Game Pass", "GamePaidAccess" => "Game Product", _ => "Developer Product" },
			AssetId = 0,
			ProductId = productId.Value,
			Name = g.GetProperty("name").GetString(),
			Description = g.GetProperty("description").GetString(),
			AssetTypeId = 0,
			Creator = new { Id = g.GetProperty("creatorId").GetInt64(), Name = g.GetProperty("creatorName").GetString() },
			IconImageAssetId = g.GetProperty("iconImageAssetId").GetInt64(),
			Created = g.GetProperty("created").GetString(),
			Updated = g.GetProperty("updated").GetString(),
			PriceInRobux = g.GetProperty("price").GetInt64(),
			PriceInTickets = (long?)null,
			Sales = 0,
			IsNew = false,
			IsForSale = g.GetProperty("isForSale").ValueKind == JsonValueKind.True,
			IsPublicDomain = false,
			IsLimited = false,
			IsLimitedUnique = false,
			Remaining = (long?)null,
			MinimumMembershipLevel = 0
		}, new JsonSerializerOptions());
	}

	/// <summary>
	/// Legacy pass check (old place scripts).
	/// </summary>
	[HttpGet("/Game/GamePass/GamePassHandler.ashx")]
	public async Task<IActionResult> GamePassHandler()
	{
		var userId = PL("UserID");
		var passId = PL("PassID");
		var owns = false;
		if (string.Equals(P("Action"), "HasPass", StringComparison.OrdinalIgnoreCase) && userId > 0 && passId > 0)
		{
			var (st, doc) = await CallAsync("games", "GET", "/i1/game-passes/" + passId + "/owners/" + userId);
			using var _d = doc;
			owns = st == 200 && doc != null && doc.RootElement.GetProperty("owns").ValueKind == JsonValueKind.True;
		}
		return Content("<Value Type=\"boolean\">" + (owns ? "true" : "false") + "</Value>", "text/xml");
	}

	// legacy purchase replies: success + status, the prompt reads those
	private static object Legacy(JsonElement r)
	{
		var ok = r.TryGetProperty("purchased", out var p) && p.ValueKind == JsonValueKind.True;
		var reason = r.TryGetProperty("reason", out var rs) ? rs.GetString() : "TransactionFailed";
		return new
		{
			success = ok,
			status = ok ? "Bought" : reason,
			receipt = r.TryGetProperty("receipt", out var rc) ? rc.GetString() : null,
			productId = r.TryGetProperty("productId", out var pi) ? pi.GetInt64() : 0,
			price = r.TryGetProperty("price", out var pr) ? pr.GetInt64() : 0,
			balanceAfterSale = r.TryGetProperty("balanceAfterSale", out var b) ? b.GetInt64() : 0,
			title = r.TryGetProperty("title", out var t) ? t.GetString() : "",
			errorMsg = r.TryGetProperty("errorMsg", out var e) ? e.GetString() : ""
		};
	}

	/// <summary>
	/// Legacy in game asset / game pass purchase (productId, currencyTypeId, purchasePrice, locationType, locationId).
	/// </summary>
	[HttpPost("/marketplace/purchase")]
	public async Task<IActionResult> Purchase()
	{
		var me = await MeAsync();
		if (me == null) return Unauthorized(new { success = false, status = "NotAuthorized" });
		var productId = PL("productId");
		var (st, doc) = await CallAsync("economy", "POST", "/i1/purchases/products/" + productId + "?userId=" + me.Value, new
		{
			expectedCurrency = 1, expectedPrice = PL("purchasePrice"), expectedSellerId = 0,
			saleLocationType = P("locationType") ?? "Game", saleLocationId = PL("locationId")
		});
		if (doc == null) return StatusCode(503, new { success = false, status = "TransactionFailed" });
		using var _d = doc;
		return Ok(Legacy(doc.RootElement));
	}

	/// <summary>
	/// Legacy in game developer product purchase (productId, currencyTypeId, expectedUnitPrice, placeId, requestId).
	/// </summary>
	[HttpPost("/marketplace/submitpurchase")]
	public async Task<IActionResult> SubmitPurchase()
	{
		var me = await MeAsync();
		if (me == null) return Unauthorized(new { success = false, status = "NotAuthorized" });
		var productId = PL("productId");
		var (st, doc) = await CallAsync("economy", "POST", "/i1/developer-products/" + productId + "/purchase?userId=" + me.Value, new
		{
			expectedPrice = PL("expectedUnitPrice"), requestId = P("requestId"), placeId = PL("placeId")
		});
		if (doc == null) return StatusCode(503, new { success = false, status = "TransactionFailed" });
		using var _d = doc;
		return Ok(Legacy(doc.RootElement));
	}

	/// <summary>
	/// Receipts the game server still has to run ProcessReceipt for.
	/// </summary>
	[HttpGet("/gametransactions/getpendingtransactions")]
	[RccOnly]
	public async Task<IActionResult> Pending()
	{
		var placeId = PL("PlaceId");
		var playerId = PL("PlayerId");
		var (st, doc) = await CallAsync("games", "GET", "/i1/receipts/pending?placeId=" + placeId + "&userId=" + playerId);
		var list = new List<object>();
		if (st == 200 && doc != null)
		{
			using var _d = doc;
			foreach (var r in doc.RootElement.GetProperty("data").EnumerateArray())
			{
				list.Add(new
				{
					playerId = r.GetProperty("userId").GetInt64(),
					placeId = r.GetProperty("placeId").GetInt64(),
					receipt = r.GetProperty("receipt").GetString(),
					actionArgs = new[]
					{
						new { Key = "productId", Value = r.GetProperty("productId").GetInt64().ToString() },
						new { Key = "currencyTypeId", Value = "1" },
						new { Key = "unitPrice", Value = r.GetProperty("price").GetInt64().ToString() }
					}
				});
			}
		}
		return new JsonResult(list, new JsonSerializerOptions());
	}

	/// <summary>
	/// ProcessReceipt said PurchaseGranted.
	/// </summary>
	[HttpPost("/gametransactions/settransactionstatuscomplete")]
	[RccOnly]
	public async Task<IActionResult> Complete()
	{
		var receipt = P("receipt");
		if (string.IsNullOrEmpty(receipt)) return BadRequest();
		var (st, doc) = await CallAsync("games", "POST", "/i1/receipts/" + Uri.EscapeDataString(receipt) + "/complete");
		doc?.Dispose();
		return st == 200 ? Ok() : StatusCode(st);
	}

	/// <summary>
	/// Game server double checks a receipt.
	/// </summary>
	[HttpGet("/marketplace/validatepurchase")]
	[RccOnly]
	public async Task<IActionResult> Validate([FromQuery] string? receipt)
	{
		if (string.IsNullOrEmpty(receipt)) return new JsonResult(new { isValid = false, errorReason = "Missing receipt" }, new JsonSerializerOptions());
		var (st, doc) = await CallAsync("games", "GET", "/i1/receipts/" + Uri.EscapeDataString(receipt));
		if (st != 200 || doc == null) return new JsonResult(new { isValid = false, errorReason = "Unknown receipt" }, new JsonSerializerOptions());
		using var _d = doc;
		var r = doc.RootElement;
		return new JsonResult(new
		{
			playerId = r.GetProperty("userId").GetInt64(), placeId = r.GetProperty("placeId").GetInt64(),
			isValid = true, productId = r.GetProperty("productId").GetInt64()
		}, new JsonSerializerOptions());
	}

	/// <summary>
	/// Developer products of a place's game (MarketplaceService:GetDeveloperProductsAsync).
	/// </summary>
	[HttpGet("/developerproducts/list")]
	public async Task<IActionResult> ProductList()
	{
		// the 2021 client asks by universeId, older ones by placeid
		var placeId = PL("placeid");
		var universeId = PL("universeId");
		var page = Math.Max(1, (int)PL("page"));
		var (st, doc) = await CallAsync("games", "GET", universeId > 0
			? "/i1/universes/" + universeId + "/developer-products"
			: "/i1/places/" + placeId + "/developer-products");
		var rows = new List<object>();
		if (st == 200 && doc != null)
		{
			using var _d = doc;
			foreach (var d in doc.RootElement.GetProperty("data").EnumerateArray())
			{
				var icon = d.TryGetProperty("iconImageAssetId", out var iv) && iv.ValueKind == JsonValueKind.Number ? iv.GetInt64() : (long?)null;
				rows.Add(new
				{
					ProductId = d.GetProperty("productId").GetInt64(), DeveloperProductId = d.GetProperty("id").GetInt64(),
					Name = d.GetProperty("name").GetString(), Description = d.GetProperty("description").GetString(),
					IconImageAssetId = icon, displayName = d.GetProperty("name").GetString(), displayDescription = d.GetProperty("description").GetString(),
					displayIcon = icon, PriceInRobux = d.GetProperty("priceInRobux").GetInt64()
				});
			}
		}
		const int size = 50;
		var shown = rows.Skip((page - 1) * size).Take(size).ToList();
		return new JsonResult(new { DeveloperProducts = shown, FinalPage = rows.Count <= page * size, PageSize = size }, new JsonSerializerOptions());
	}
}
