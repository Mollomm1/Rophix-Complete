using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Economy.Database;
using Roblox.ServiceDiscovery;
using System.Text;
using System.Text.Json;

namespace Roblox.Economy.Controllers;

/// <summary>
/// Limited resale, shapes from the 2021 resellers bundle (economy.roblox.com/v1/assets/...).
/// Copies live in inventory, listings + sale history here.
/// </summary>
[ApiController]
public class ResaleController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public ResaleController(AppDbContext db, AuthClient auth, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_db = db;
		_auth = auth;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	private static IActionResult Err(int status, int code, string message) => new ObjectResult(
		new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private async Task<long?> MeAsync() =>
		(await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;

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

	public record Item(long Id, string Name, long Price, bool ForSale, bool Limited, bool Unique, long? Stock, long Sales);

	private async Task<Item?> ItemAsync(long assetId)
	{
		if (await HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.HiddenAssets>().IsHiddenAsync(assetId)) return null; // next version of an unopened gift
		var (st, doc) = await CallAsync("catalog", "GET", "/i1/items/" + assetId);
		if (st != 200 || doc == null) return null;
		using var _ = doc;
		var r = doc.RootElement;
		long L(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
		bool B(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
		long? stock = r.TryGetProperty("stock", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt64() : null;
		return new Item(assetId, r.TryGetProperty("name", out var nv) ? nv.GetString() ?? "" : "", L("priceRobux"), B("isForSale"),
			B("isLimited"), B("isLimitedUnique"), stock, L("sales"));
	}

	// 2021: limiteds resell once the creator stopped selling them (limited u: sold out)
	public static bool Resellable(Item i) => (i.Limited || i.Unique) && !(i.ForSale && (i.Stock == null || i.Stock > 0));

	private static readonly Dictionary<long, (string name, DateTime at)> _names = new();

	private async Task<string> NameAsync(long userId)
	{
		lock (_names) if (_names.TryGetValue(userId, out var c) && DateTime.UtcNow - c.at < TimeSpan.FromMinutes(5)) return c.name;
		var (st, doc) = await CallAsync("users", "GET", "/v1/users/" + userId);
		var name = "";
		if (st == 200 && doc != null) using (doc) name = doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
		lock (_names) _names[userId] = (name, DateTime.UtcNow);
		return name;
	}

	private async Task<List<(long userAssetId, long serial)>> CopiesAsync(long userId, long assetId)
	{
		var (st, doc) = await CallAsync("inventory", "GET", "/i1/users/" + userId + "/assets/" + assetId + "/copies");
		var list = new List<(long, long)>();
		if (st != 200 || doc == null) return list;
		using var _ = doc;
		foreach (var c in doc.RootElement.GetProperty("data").EnumerateArray())
			list.Add((c.GetProperty("userAssetId").GetInt64(), c.GetProperty("serialNumber").GetInt64()));
		return list;
	}

	/// <summary>
	/// Gets asset resale data: price/volume points per day, recent average price, stock.
	/// </summary>
	/// <response code="400">
	/// 5: The asset id is invalid.
	/// </response>
	[HttpGet("/v1/assets/{assetId}/resale-data")]
	public async Task<IActionResult> ResaleData(long assetId)
	{
		var item = assetId > 0 ? await ItemAsync(assetId) : null;
		if (item == null || !(item.Limited || item.Unique)) return Err(400, 5, "The asset id is invalid.");
		var stat = await _db.AssetStats.AsNoTracking().FirstOrDefaultAsync(x => x.AssetId == assetId);
		var since = DateTime.UtcNow.Date.AddDays(-180);
		var days = (await _db.ResaleSales.AsNoTracking().Where(x => x.AssetId == assetId && x.Created >= since)
				.Select(x => new { x.Price, x.Created }).ToListAsync())
			.GroupBy(x => x.Created.Date).OrderByDescending(g => g.Key).ToList();
		var resales = await _db.ResaleSales.CountAsync(x => x.AssetId == assetId);
		return Ok(new
		{
			assetStock = item.Unique ? (long?)(item.Sales + (item.Stock ?? 0)) : null,
			sales = item.Sales + resales,
			numberRemaining = item.Unique ? item.Stock : null,
			recentAveragePrice = stat?.RecentAveragePrice ?? 0,
			originalPrice = item.Price > 0 ? (long?)item.Price : null,
			priceDataPoints = days.Select(g => new { value = (long)Math.Round(g.Average(x => x.Price)), date = g.Key.ToString("yyyy-MM-ddT00:00:00Z") }),
			volumeDataPoints = days.Select(g => new { value = g.Count(), date = g.Key.ToString("yyyy-MM-ddT00:00:00Z") })
		});
	}

	/// <summary>
	/// Gets copies of an asset on sale, cheapest first.
	/// </summary>
	[HttpGet("/v1/assets/{assetId}/resellers")]
	public async Task<IActionResult> Resellers(long assetId, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		var take = limit is 10 or 25 or 50 or 100 ? limit.Value : 10;
		var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
		var rows = await _db.ResaleListings.AsNoTracking().Where(x => x.AssetId == assetId)
			.OrderBy(x => x.Price).ThenBy(x => x.UserAssetId).Skip(skip).Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var data = new List<object>();
		foreach (var x in page)
			data.Add(new
			{
				userAssetId = x.UserAssetId,
				seller = new { id = x.SellerId, type = "User", name = await NameAsync(x.SellerId) },
				price = x.Price,
				serialNumber = x.SerialNumber > 0 ? (long?)x.SerialNumber : null
			});
		return Ok(new
		{
			previousPageCursor = skip > 0 ? Math.Max(0, skip - take).ToString() : null,
			nextPageCursor = rows.Count > take ? (skip + take).ToString() : null,
			data
		});
	}

	/// <summary>
	/// The authenticated user's copies of an asset, price null when not on sale.
	/// </summary>
	[HttpGet("/v1/assets/{assetId}/users/{userId}/resellable-copies")]
	[HttpGet("/v1/assets/{assetId}/users/{userId}/resale-copies")]
	public async Task<IActionResult> ResellableCopies(long assetId, long userId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (me != userId) return Err(403, 3, "Insufficient permissions.");
		var item = await ItemAsync(assetId);
		if (item == null) return Err(400, 5, "The asset id is invalid.");
		var copies = await CopiesAsync(userId, assetId);
		var listed = await _db.ResaleListings.AsNoTracking().Where(x => x.SellerId == userId && x.AssetId == assetId)
			.ToDictionaryAsync(x => x.UserAssetId, x => x.Price);
		var name = await NameAsync(userId);
		return Ok(new
		{
			resellable = Resellable(item),
			data = copies.Select(x => new
			{
				userAssetId = x.userAssetId,
				seller = new { id = userId, type = "User", name },
				price = listed.TryGetValue(x.userAssetId, out var p) ? (long?)p : null,
				serialNumber = item.Unique ? (long?)x.serial : null
			})
		});
	}

	public class ResalePatchRequest
	{
		public long? price { get; set; }
	}

	/// <summary>
	/// Puts a copy on sale (price) or takes it off (price null/0).
	/// </summary>
	/// <response code="403">
	/// 6: The price is too low, 7: too high, 8: You don't own this copy, 9: This item can't be resold yet
	/// </response>
	[HttpPatch("/v1/assets/{assetId}/resellable-copies/{userAssetId}")]
	public async Task<IActionResult> SetPrice(long assetId, long userAssetId, [FromBody] ResalePatchRequest request)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var item = await ItemAsync(assetId);
		if (item == null) return Err(400, 5, "The asset id is invalid.");
		var copy = (await CopiesAsync(me.Value, assetId)).FirstOrDefault(x => x.userAssetId == userAssetId);
		if (copy.userAssetId == 0) return Err(403, 8, "You don't own this copy.");

		var row = await _db.ResaleListings.FindAsync(userAssetId);
		var price = request.price ?? 0;
		if (price <= 0)
		{
			if (row != null) { _db.ResaleListings.Remove(row); await _db.SaveChangesAsync(); }
			return Ok(new { });
		}
		if (!Resellable(item)) return Err(403, 9, "This item can't be resold yet.");
		if (price < 1) return Err(403, 6, "The price is too low.");
		if (price > 1_000_000_000) return Err(403, 7, "The price is too high.");
		if (row == null)
			_db.ResaleListings.Add(new Database.Models.ResaleListing
			{
				UserAssetId = userAssetId, AssetId = assetId, SellerId = me.Value, Price = price, SerialNumber = item.Unique ? copy.serial : 0
			});
		else
		{
			row.Price = price;
			row.SellerId = me.Value;
		}
		await _db.SaveChangesAsync();
		return Ok(new { });
	}
}
