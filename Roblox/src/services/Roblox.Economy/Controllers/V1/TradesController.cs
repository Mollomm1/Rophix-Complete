using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Economy.Database;
using Roblox.Economy.Database.Models;
using Roblox.ServiceDiscovery;
using System.Text;
using System.Text.Json;

namespace Roblox.Economy.Controllers;

/// <summary>
/// trades.roblox.com v1 (2021 swagger, gt.zegs32.com/zegs32/roblox docs/trades.roblox.com-v1.json).
/// Served by economy since robux, rap and copy transfers already live here, gateway maps trades.rophix.lol.
/// </summary>
[ApiController]
public class TradesController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	// TradeMetadata, 2021 values
	private const int MaxItemsPerSide = 4;
	private const double MinValueRatio = 0.5;
	private const double MaxRobuxPercent = 0.5;
	private const double RobuxFee = 0.3;
	private static readonly TimeSpan Lifetime = TimeSpan.FromDays(4);

	private static readonly string[] Types = { "Inbound", "Outbound", "Completed", "Inactive" };
	private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, DateTime> _lastSend = new();

	private readonly Roblox.AccountSettings.Client.PrivacyClient _privacy;

	public TradesController(AppDbContext db, AuthClient auth, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, Roblox.AccountSettings.Client.PrivacyClient privacy)
	{
		_privacy = privacy;
		_db = db;
		_auth = auth;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static IActionResult Err(int status, int code, string message, string? field = null) => new ObjectResult(
		new { errors = new[] { new { code, message, field } } }) { StatusCode = status };

	private static IActionResult Denied() => Err(401, 0, "Authorization has been denied for this request.");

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

	// SkinnyUserResponse
	private readonly Dictionary<long, object?> _users = new();
	private async Task<object?> UserAsync(long id)
	{
		if (_users.TryGetValue(id, out var u)) return u;
		var (st, doc) = await CallAsync("users", "GET", "/v1/users/" + id);
		object? r = null;
		if (st == 200 && doc != null)
			using (doc)
				r = new
				{
					id,
					name = doc.RootElement.GetProperty("name").GetString(),
					displayName = doc.RootElement.TryGetProperty("displayName", out var dn) ? dn.GetString() : null
				};
		_users[id] = r;
		return r;
	}

	public record Copy(long UserAssetId, long UserId, long AssetId, string Name, long Serial, bool IsLimited);

	private async Task<Dictionary<long, Copy>> CopiesAsync(IEnumerable<long> ids)
	{
		var list = ids.Distinct().ToList();
		var map = new Dictionary<long, Copy>();
		if (list.Count == 0) return map;
		var (st, doc) = await CallAsync("inventory", "GET", "/i1/user-assets?ids=" + string.Join(",", list));
		if (st != 200 || doc == null) return map;
		using var _ = doc;
		foreach (var c in doc.RootElement.GetProperty("data").EnumerateArray())
		{
			var copy = new Copy(c.GetProperty("userAssetId").GetInt64(), c.GetProperty("userId").GetInt64(), c.GetProperty("assetId").GetInt64(),
				c.GetProperty("name").GetString() ?? "", c.GetProperty("serialNumber").GetInt64(), c.GetProperty("isLimited").GetBoolean());
			map[copy.UserAssetId] = copy;
		}
		return map;
	}

	// limited u shows serials, plain limiteds dont
	private readonly Dictionary<long, (bool unique, long stock, long price)> _items = new();
	private async Task<(bool unique, long stock, long price)> ItemAsync(long assetId)
	{
		if (_items.TryGetValue(assetId, out var v)) return v;
		var (st, doc) = await CallAsync("catalog", "GET", "/i1/items/" + assetId);
		var r = (false, 0L, 0L);
		if (st == 200 && doc != null)
			using (doc)
			{
				var e = doc.RootElement;
				var unique = e.TryGetProperty("isLimitedUnique", out var u) && u.ValueKind == JsonValueKind.True;
				var stock = e.TryGetProperty("stock", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt64() : 0;
				var sales = e.TryGetProperty("sales", out var sa) && sa.ValueKind == JsonValueKind.Number ? sa.GetInt64() : 0;
				var price = e.TryGetProperty("priceRobux", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt64() : 0;
				r = (unique, unique ? stock + sales : 0, price);
			}
		_items[assetId] = r;
		return r;
	}

	private async Task<long> RapAsync(long assetId) =>
		(await _db.AssetStats.AsNoTracking().FirstOrDefaultAsync(x => x.AssetId == assetId))?.RecentAveragePrice ?? 0;

	// open trades past their expiration flip to Expired whenever someone looks
	private async Task ExpireAsync(long userId)
	{
		var now = DateTime.UtcNow;
		await _db.Database.ExecuteSqlInterpolatedAsync(
			$"UPDATE Trades SET Status = 'Expired', Updated = {now} WHERE Status = 'Open' AND Expiration < {now} AND (SenderId = {userId} OR ReceiverId = {userId})");
	}

	private static bool Active(Trade t) => t.Status == "Open";

	// stored as utc, sql hands it back unspecified
	private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);

	private async Task<object> RowAsync(Trade t, long me) => new
	{
		id = t.Id,
		user = await UserAsync(t.SenderId == me ? t.ReceiverId : t.SenderId),
		created = Utc(t.Created),
		expiration = Utc(t.Expiration),
		isActive = Active(t),
		status = t.Status
	};

	private IQueryable<Trade> OfType(string type, long me) => type switch
	{
		"Inbound" => _db.Trades.Where(x => x.ReceiverId == me && x.Status == "Open"),
		"Outbound" => _db.Trades.Where(x => x.SenderId == me && x.Status == "Open"),
		"Completed" => _db.Trades.Where(x => (x.SenderId == me || x.ReceiverId == me) && x.Status == "Completed"),
		_ => _db.Trades.Where(x => (x.SenderId == me || x.ReceiverId == me) && x.Status != "Open" && x.Status != "Completed")
	};

	private static string? NormType(string t) => Types.FirstOrDefault(x => string.Equals(x, t, StringComparison.OrdinalIgnoreCase));

	/// <summary>
	/// Gets metadata about the trade system.
	/// </summary>
	[HttpGet("/v1/trades/metadata")]
	public async Task<IActionResult> Metadata()
	{
		if (await MeAsync() == null) return Denied();
		return Ok(new { maxItemsPerSide = MaxItemsPerSide, minValueRatio = MinValueRatio, tradeSystemMaxRobuxPercent = MaxRobuxPercent, tradeSystemRobuxFee = RobuxFee });
	}

	/// <summary>
	/// Fetches a list of the authenticated user's trades.
	/// </summary>
	[HttpGet("/v1/trades/{tradeStatusType}")]
	public async Task<IActionResult> List(string tradeStatusType, [FromQuery] string? sortOrder, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var type = NormType(tradeStatusType);
		if (type == null)
		{
			// /v1/trades/{tradeId} shares the route shape
			if (long.TryParse(tradeStatusType, out var id)) return await Detail(id, me.Value);
			return Err(400, 1, "Invalid trade status type.");
		}
		await ExpireAsync(me.Value);
		var take = limit is 10 or 25 or 50 or 100 ? limit.Value : 10;
		var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
		var q = OfType(type, me.Value);
		q = string.Equals(sortOrder, "Asc", StringComparison.OrdinalIgnoreCase) ? q.OrderBy(x => x.Created) : q.OrderByDescending(x => x.Created);
		var rows = await q.Skip(skip).Take(take + 1).ToListAsync();
		var data = new List<object>();
		foreach (var t in rows.Take(take)) data.Add(await RowAsync(t, me.Value));
		return Ok(new
		{
			previousPageCursor = skip > 0 ? Math.Max(0, skip - take).ToString() : null,
			nextPageCursor = rows.Count > take ? (skip + take).ToString() : null,
			data
		});
	}

	/// <summary>
	/// Gets the total number of trades of a type (the nav badge reads Inbound).
	/// </summary>
	[HttpGet("/v1/trades/{tradeStatusType}/count")]
	public async Task<IActionResult> Count(string tradeStatusType)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var type = NormType(tradeStatusType);
		if (type == null) return Err(400, 1, "Invalid trade status type.");
		await ExpireAsync(me.Value);
		return Ok(new { count = await OfType(type, me.Value).CountAsync() });
	}

	// TradeDetailResponse, offers[0] is always the viewer
	private async Task<IActionResult> Detail(long tradeId, long me)
	{
		await ExpireAsync(me);
		var t = await _db.Trades.AsNoTracking().FirstOrDefaultAsync(x => x.Id == tradeId);
		if (t == null || (t.SenderId != me && t.ReceiverId != me)) return Err(400, 2, "The trade cannot be found or you are not authorized to view it.");
		var items = await _db.TradeItems.AsNoTracking().Where(x => x.TradeId == tradeId).ToListAsync();
		var copies = await CopiesAsync(items.Select(x => x.UserAssetId));
		var other = t.SenderId == me ? t.ReceiverId : t.SenderId;
		async Task<object> Offer(long uid, long robux)
		{
			var assets = new List<object>();
			foreach (var i in items.Where(x => x.OwnerId == uid))
			{
				var info = await ItemAsync(i.AssetId);
				copies.TryGetValue(i.UserAssetId, out var c);
				assets.Add(new
				{
					id = i.UserAssetId,
					serialNumber = info.unique && c != null ? (long?)c.Serial : null,
					assetId = i.AssetId,
					name = c?.Name ?? "",
					recentAveragePrice = await RapAsync(i.AssetId),
					originalPrice = info.price > 0 ? (long?)info.price : null,
					assetStock = info.unique ? (long?)info.stock : null,
					membershipType = "None"
				});
			}
			return new { user = await UserAsync(uid), userAssets = assets, robux };
		}
		return Ok(new
		{
			offers = new[]
			{
				await Offer(me, t.SenderId == me ? t.SenderRobux : t.ReceiverRobux),
				await Offer(other, t.SenderId == other ? t.SenderRobux : t.ReceiverRobux)
			},
			id = t.Id,
			user = await UserAsync(other),
			created = Utc(t.Created),
			expiration = Utc(t.Expiration),
			isActive = Active(t),
			status = t.Status
		});
	}

	/// <summary>
	/// Returns whether you can trade with another user.
	/// </summary>
	[HttpGet("/v1/users/{userId}/can-trade-with")]
	public async Task<IActionResult> CanTradeWith(long userId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (userId == me) return Ok(new { canTrade = false, status = "CannotTradeWithSelf" });
		if (await UserAsync(userId) == null) return Err(400, 10, "Invalid trade partner.", "receiver");
		// receiver's "who can trade with me" + blocks
		var (ok, why) = await _privacy.CheckAsync("trade", me.Value, userId);
		if (!ok) return Ok(new { canTrade = false, status = why == "Blocked" ? "UserBlocked" : "ReceiverCannotTrade" });
		return Ok(new { canTrade = true, status = "CanTrade" });
	}

	public class OfferRequest
	{
		public long userId { get; set; }
		public List<long>? userAssetIds { get; set; }
		public long robux { get; set; }
	}

	public class TradeRequest
	{
		public List<OfferRequest>? offers { get; set; }
	}

	// shared send/counter checks, returns the error or the parsed sides
	private async Task<(IActionResult? err, OfferRequest mine, OfferRequest theirs)> ValidateAsync(long me, TradeRequest? body)
	{
		var none = new OfferRequest();
		if (body?.offers == null || body.offers.Count == 0) return (Err(400, 8, "The trade request should include offers."), none, none);
		if (body.offers.Count != 2) return (Err(400, 9, "Invalid number of trade offers."), none, none);
		var mine = body.offers.FirstOrDefault(o => o.userId == me);
		var theirs = body.offers.FirstOrDefault(o => o.userId != me);
		if (mine == null) return (Err(400, 10, "Invalid trade partner.", "sender"), none, none);
		if (theirs == null) return (Err(400, 21, "Cannot trade with yourself."), none, none);
		if (await UserAsync(theirs.userId) == null) return (Err(400, 10, "Invalid trade partner.", "receiver"), none, none);
		if (!(await _privacy.CheckAsync("trade", me, theirs.userId)).allowed) return (Err(400, 22, "This user's privacy settings do not allow trading with you.", "receiver"), none, none);
		mine.userAssetIds ??= new();
		theirs.userAssetIds ??= new();
		if (mine.robux < 0 || theirs.robux < 0) return (Err(400, 11, "Cannot add negative Rophux amounts to a trade."), none, none);
		foreach (var side in new[] { mine, theirs })
			if (side.userAssetIds!.Count < 1 || side.userAssetIds.Count > MaxItemsPerSide || side.userAssetIds.Distinct().Count() != side.userAssetIds.Count)
				return (Err(400, 13, "Invalid number of userAssets in one side of the trade."), none, none);

		var copies = await CopiesAsync(mine.userAssetIds!.Concat(theirs.userAssetIds!));
		foreach (var side in new[] { mine, theirs })
			foreach (var id in side.userAssetIds!)
				if (!copies.TryGetValue(id, out var c) || c.UserId != side.userId || !c.IsLimited)
					return (Err(400, 12, "One or more userAssets are invalid."), none, none);

		long Value(OfferRequest o) => o.userAssetIds!.Sum(id => _rapCache.TryGetValue(copies[id].AssetId, out var r) ? r : 0);
		foreach (var id in copies.Values.Select(c => c.AssetId).Distinct()) _rapCache[id] = await RapAsync(id);
		var myItems = Value(mine);
		var theirItems = Value(theirs);
		if (mine.robux > Math.Floor(myItems * MaxRobuxPercent)) return (Err(400, 18, "Too many Rophux in one side of the offer.", "sender"), none, none);
		if (theirs.robux > Math.Floor(theirItems * MaxRobuxPercent)) return (Err(400, 18, "Too many Rophux in one side of the offer.", "receiver"), none, none);
		// what you give has to be worth at least half of what you ask for
		var give = myItems + mine.robux;
		var get = theirItems + theirs.robux;
		if (get > 0 && give < get * MinValueRatio) return (Err(400, 16, "Trade value ratio is not sufficient."), none, none);
		var bal = (await _db.Balances.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == me))?.Robux ?? 0;
		if (mine.robux > bal) return (Err(400, 17, "You have insufficient Rophux to make this offer."), none, none);
		return (null, mine, theirs);
	}

	private readonly Dictionary<long, long> _rapCache = new();

	private async Task<long> CreateAsync(long me, OfferRequest mine, OfferRequest theirs)
	{
		var now = DateTime.UtcNow;
		var t = new Trade
		{
			SenderId = me, ReceiverId = theirs.userId, Status = "Open", SenderRobux = mine.robux, ReceiverRobux = theirs.robux,
			Created = now, Updated = now, Expiration = now + Lifetime
		};
		_db.Trades.Add(t);
		await _db.SaveChangesAsync();
		var copies = await CopiesAsync(mine.userAssetIds!.Concat(theirs.userAssetIds!));
		foreach (var id in mine.userAssetIds!) _db.TradeItems.Add(new TradeItem { TradeId = t.Id, OwnerId = me, UserAssetId = id, AssetId = copies[id].AssetId });
		foreach (var id in theirs.userAssetIds!) _db.TradeItems.Add(new TradeItem { TradeId = t.Id, OwnerId = theirs.userId, UserAssetId = id, AssetId = copies[id].AssetId });
		await _db.SaveChangesAsync();
		return t.Id;
	}

	private static bool Flood(long me)
	{
		var now = DateTime.UtcNow;
		if (_lastSend.TryGetValue(me, out var last) && now - last < TimeSpan.FromSeconds(5)) return true;
		_lastSend[me] = now;
		return false;
	}

	/// <summary>
	/// Sends a trade.
	/// </summary>
	[HttpPost("/v1/trades/send")]
	public async Task<IActionResult> Send([FromBody] TradeRequest? body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var (err, mine, theirs) = await ValidateAsync(me.Value, body);
		if (err != null) return err;
		if (Flood(me.Value)) return Err(429, 14, "You are sending too many trade requests. Please slow down and try again later.");
		return Ok(new { id = await CreateAsync(me.Value, mine, theirs) });
	}

	/// <summary>
	/// Counters a trade: closes it as Countered and sends the new offer back.
	/// </summary>
	[HttpPost("/v1/trades/{tradeId}/counter")]
	public async Task<IActionResult> Counter(long tradeId, [FromBody] TradeRequest? body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		await ExpireAsync(me.Value);
		var t = await _db.Trades.FirstOrDefaultAsync(x => x.Id == tradeId);
		if (t == null || (t.SenderId != me && t.ReceiverId != me)) return Err(400, 2, "The trade cannot be found or you are not authorized to view it.");
		if (t.ReceiverId != me || !Active(t)) return Err(400, 4, "You are not authorized to modify this trade.");
		var (err, mine, theirs) = await ValidateAsync(me.Value, body);
		if (err != null) return err;
		if (theirs.userId != t.SenderId) return Err(400, 10, "Invalid trade partner.", "receiver");
		if (Flood(me.Value)) return Err(429, 14, "You are sending too many trade requests. Please slow down and try again later.");
		var now = DateTime.UtcNow;
		var closed = await _db.Database.ExecuteSqlInterpolatedAsync(
			$"UPDATE Trades SET Status = 'Countered', Updated = {now} WHERE Id = {tradeId} AND Status = 'Open'");
		if (closed == 0) return Err(400, 3, "The trade is inactive.");
		return Ok(new { id = await CreateAsync(me.Value, mine, theirs) });
	}

	/// <summary>
	/// Declines a trade (the sender declining is a cancel).
	/// </summary>
	[HttpPost("/v1/trades/{tradeId}/decline")]
	public async Task<IActionResult> Decline(long tradeId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		await ExpireAsync(me.Value);
		var t = await _db.Trades.AsNoTracking().FirstOrDefaultAsync(x => x.Id == tradeId);
		if (t == null || (t.SenderId != me && t.ReceiverId != me)) return Err(400, 2, "The trade cannot be found or you are not authorized to view it.");
		var now = DateTime.UtcNow;
		var n = await _db.Database.ExecuteSqlInterpolatedAsync(
			$"UPDATE Trades SET Status = 'Declined', Updated = {now} WHERE Id = {tradeId} AND Status = 'Open'");
		if (n == 0) return Err(400, 3, "The trade is inactive.");
		return Ok(new { });
	}

	/// <summary>
	/// Accepts a trade: robux and copies swap, each side gets the other's robux minus 30%.
	/// </summary>
	[HttpPost("/v1/trades/{tradeId}/accept")]
	public async Task<IActionResult> Accept(long tradeId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		await ExpireAsync(me.Value);
		var t = await _db.Trades.AsNoTracking().FirstOrDefaultAsync(x => x.Id == tradeId);
		if (t == null || (t.SenderId != me && t.ReceiverId != me)) return Err(400, 2, "The trade cannot be found or you are not authorized to view it.");
		if (!Active(t)) return Err(400, 3, "The trade is inactive.");
		if (t.ReceiverId != me) return Err(400, 6, "Trade needs to be confirmed by the other party.");

		var now = DateTime.UtcNow;
		// lock it, a double click cant run the swap twice
		var locked = await _db.Database.ExecuteSqlInterpolatedAsync(
			$"UPDATE Trades SET Status = 'Processing', Updated = {now} WHERE Id = {tradeId} AND Status = 'Open'");
		if (locked == 0) return Err(400, 3, "The trade is inactive.");

		async Task<IActionResult> Fail(string status, int code, string msg)
		{
			await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Trades SET Status = {status}, Updated = {DateTime.UtcNow} WHERE Id = {tradeId}");
			return Err(400, code, msg);
		}

		var items = await _db.TradeItems.AsNoTracking().Where(x => x.TradeId == tradeId).ToListAsync();
		var copies = await CopiesAsync(items.Select(x => x.UserAssetId));
		if (items.Any(i => !copies.TryGetValue(i.UserAssetId, out var c) || c.UserId != i.OwnerId))
			return await Fail("RejectedDueToError", 12, "One or more userAssets are invalid.");

		// take robux from both sides first
		var takenSender = t.SenderRobux == 0 || await _db.Database.ExecuteSqlInterpolatedAsync(
			$"UPDATE Balances SET Robux = Robux - {t.SenderRobux} WHERE UserId = {t.SenderId} AND Robux >= {t.SenderRobux}") == 1;
		if (!takenSender) return await Fail("Open", 17, "The other user no longer has enough Rophux for this trade.");
		var takenReceiver = t.ReceiverRobux == 0 || await _db.Database.ExecuteSqlInterpolatedAsync(
			$"UPDATE Balances SET Robux = Robux - {t.ReceiverRobux} WHERE UserId = {t.ReceiverId} AND Robux >= {t.ReceiverRobux}") == 1;
		if (!takenReceiver)
		{
			if (t.SenderRobux > 0) await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Balances SET Robux = Robux + {t.SenderRobux} WHERE UserId = {t.SenderId}");
			return await Fail("Open", 17, "You have insufficient Rophux to accept this trade.");
		}

		// swap copies, undo whatever moved if one fails
		var moved = new List<TradeItem>();
		foreach (var i in items)
		{
			var to = i.OwnerId == t.SenderId ? t.ReceiverId : t.SenderId;
			var (st, doc) = await CallAsync("inventory", "POST", "/i1/transfer", new { userAssetId = i.UserAssetId, fromUserId = i.OwnerId, toUserId = to });
			doc?.Dispose();
			if (st != 200)
			{
				foreach (var m in moved)
				{
					var back = m.OwnerId == t.SenderId ? t.ReceiverId : t.SenderId;
					(await CallAsync("inventory", "POST", "/i1/transfer", new { userAssetId = m.UserAssetId, fromUserId = back, toUserId = m.OwnerId })).doc?.Dispose();
				}
				if (t.SenderRobux > 0) await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Balances SET Robux = Robux + {t.SenderRobux} WHERE UserId = {t.SenderId}");
				if (t.ReceiverRobux > 0) await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Balances SET Robux = Robux + {t.ReceiverRobux} WHERE UserId = {t.ReceiverId}");
				return await Fail("RejectedDueToError", 19, "Unknown error while processing the trade.");
			}
			moved.Add(i);
		}

		// robux lands minus the 30% fee
		async Task Credit(long userId, long amount)
		{
			if (amount <= 0) return;
			await GroupFunds.CreditUserAsync(_db, userId, amount);
		}
		var toReceiver = (long)Math.Floor(t.SenderRobux * (1 - RobuxFee));
		var toSender = (long)Math.Floor(t.ReceiverRobux * (1 - RobuxFee));
		await Credit(t.ReceiverId, toReceiver);
		await Credit(t.SenderId, toSender);
		now = DateTime.UtcNow;
		if (t.SenderRobux > 0)
		{
			_db.Transactions.Add(new EconomyTransaction { UserId = t.SenderId, Created = now, Type = "Trade", Amount = -t.SenderRobux, AgentType = "User", AgentId = t.ReceiverId });
			_db.Transactions.Add(new EconomyTransaction { UserId = t.ReceiverId, Created = now, Type = "Trade", Amount = toReceiver, AgentType = "User", AgentId = t.SenderId });
		}
		if (t.ReceiverRobux > 0)
		{
			_db.Transactions.Add(new EconomyTransaction { UserId = t.ReceiverId, Created = now, Type = "Trade", Amount = -t.ReceiverRobux, AgentType = "User", AgentId = t.SenderId });
			_db.Transactions.Add(new EconomyTransaction { UserId = t.SenderId, Created = now, Type = "Trade", Amount = toSender, AgentType = "User", AgentId = t.ReceiverId });
		}

		// traded copies come off resale, other open trades holding them die
		var ids = items.Select(x => x.UserAssetId).ToList();
		_db.ResaleListings.RemoveRange(await _db.ResaleListings.Where(x => ids.Contains(x.UserAssetId)).ToListAsync());
		await _db.SaveChangesAsync();
		var others = await _db.TradeItems.Where(x => ids.Contains(x.UserAssetId) && x.TradeId != tradeId).Select(x => x.TradeId).Distinct().ToListAsync();
		if (others.Count > 0)
			await _db.Trades.Where(x => others.Contains(x.Id) && x.Status == "Open")
				.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "RejectedDueToError").SetProperty(x => x.Updated, now));
		await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Trades SET Status = 'Completed', Updated = {now} WHERE Id = {tradeId}");

		// whoever lost their last copy stops wearing it
		foreach (var i in items)
		{
			var (st, doc) = await CallAsync("inventory", "GET", "/i1/ownerships/check?userId=" + i.OwnerId + "&assetId=" + i.AssetId);
			var still = st == 200 && doc != null && doc.RootElement.TryGetProperty("owns", out var o) && o.ValueKind == JsonValueKind.True;
			doc?.Dispose();
			if (!still)
			{
				var (wst, wdoc) = await CallAsync("avatar", "POST", "/i1/avatars/" + i.OwnerId + "/take-off/" + i.AssetId);
				wdoc?.Dispose();
				if (wst == 200) (await CallAsync("thumbnails", "POST", "/i1/cache/invalidate", new { userId = i.OwnerId })).doc?.Dispose();
			}
		}
		return Ok(new { });
	}
}
