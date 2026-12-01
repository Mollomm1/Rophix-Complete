using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Economy.Database;
using Roblox.ServiceDiscovery;

namespace Roblox.Economy.Controllers;

/// <summary>
/// economy.roblox.com group funds (2021): currency, revenue summary, v2 transactions.
/// Internal side moves funds for groups.roblox.com payouts.
/// </summary>
[ApiController]
public class GroupFundsController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public GroupFundsController(AppDbContext db, AuthClient auth, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_db = db;
		_auth = auth;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static IActionResult Err(int status, int code, string message) => new ObjectResult(
		new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;

	private bool Open() => !string.IsNullOrEmpty(_key) && string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	private static string Stamp(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

	private static DateTime? Cutoff(string timeFrame) => timeFrame switch
	{
		"Day" => DateTime.UtcNow.AddDays(-1),
		"Week" => DateTime.UtcNow.AddDays(-7),
		"Month" => DateTime.UtcNow.AddMonths(-1),
		"Year" => DateTime.UtcNow.AddYears(-1),
		_ => null
	};

	// groups /i1/groups/{id}?userId= -> exists, funds visible, the user's permissions
	private async Task<(bool exists, bool visible, Dictionary<string, bool> perms)> GroupAsync(long groupId, long userId)
	{
		var none = new Dictionary<string, bool>();
		try
		{
			var svc = await _resolver.GetServiceAsync("groups");
			if (svc == null || !svc.Endpoints.Any()) return (false, false, none);
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(10);
			using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + "/i1/groups/" + groupId + "?userId=" + userId);
			req.Headers.Add("X-Internal-Key", _key);
			using var res = await client.SendAsync(req);
			if (!res.IsSuccessStatusCode) return (false, false, none);
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			var r = doc.RootElement;
			var perms = new Dictionary<string, bool>();
			if (r.TryGetProperty("permissions", out var p) && p.ValueKind == JsonValueKind.Object)
				foreach (var x in p.EnumerateObject()) perms[x.Name] = x.Value.ValueKind == JsonValueKind.True;
			return (true, r.GetProperty("areGroupFundsVisible").GetBoolean(), perms);
		}
		catch { return (false, false, none); }
	}

	private static bool Has(Dictionary<string, bool> p, string k) => p.TryGetValue(k, out var v) && v;

	/// <summary>
	/// Gets currency for the specified group. Spend permission, or anyone when the group shows its funds.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/currency")]
	public async Task<IActionResult> Currency(long groupId)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		var (exists, visible, perms) = await GroupAsync(groupId, me.Value);
		if (!exists) return Err(400, 1, "The group is invalid or does not exist.");
		if (!visible && !Has(perms, "SpendGroupFunds")) return Err(403, 3, "Insufficient permissions to complete the request.");
		return Ok(new { robux = (await _db.GroupBalances.FindAsync(groupId))?.Robux ?? 0 });
	}

	/// <summary>
	/// Gets recent Robux revenue summary for a group. SpendGroupFunds.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/revenue/summary/{timeFrame}")]
	public async Task<IActionResult> Revenue(long groupId, string timeFrame)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		var from = Cutoff(timeFrame);
		if (from == null) return Err(400, 4, "The time frame is not supported or is invalid.");
		var (exists, _, perms) = await GroupAsync(groupId, me.Value);
		if (!exists) return Err(400, 1, "The group is invalid or does not exist.");
		if (!Has(perms, "SpendGroupFunds")) return Err(403, 3, "Insufficient permissions to complete the request.");
		var byType = await _db.GroupTransactions.Where(x => x.GroupId == groupId && x.Created >= from)
			.GroupBy(x => x.Type).Select(g => new { g.Key, total = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Key, x => x.total);
		long T(params string[] k) => k.Sum(t => byType.GetValueOrDefault(t));
		return Ok(new
		{
			recurringRobuxStipend = 0L,
			itemSaleRobux = T("Sale", "AffiliateSale"),
			purchasedRobux = 0L,
			tradeSystemRobux = 0L,
			// the group's share still pending (sales minus their recurring payouts), a day after each sale
			pendingRobux = await _db.GroupTransactions.Where(x => x.GroupId == groupId && x.Created >= from && x.IsPending).SumAsync(x => (long?)x.Amount) ?? 0,
			groupPayoutRobux = T("GroupPayout", "RecurringPayout")
		});
	}

	/// <summary>
	/// Group transactions (Sale, Purchase), newest first. SpendGroupFunds.
	/// </summary>
	[HttpGet("/v2/groups/{groupId}/transactions")]
	[HttpGet("/v1/groups/{groupId}/transactions")]
	public async Task<IActionResult> Transactions(long groupId, [FromQuery] string? transactionType, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		var (exists, _, perms) = await GroupAsync(groupId, me.Value);
		if (!exists) return Err(400, 1, "The group is invalid or does not exist.");
		if (!Has(perms, "SpendGroupFunds")) return Err(403, 3, "Insufficient permissions to complete the request.");
		var take = limit is 10 or 25 or 50 or 100 ? limit.Value : 10;
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var type = string.IsNullOrEmpty(transactionType) ? "Sale" : transactionType;
		var rows = await _db.GroupTransactions
			.Where(x => x.GroupId == groupId && x.Type == type && (after == 0 || x.Id < after))
			.OrderByDescending(x => x.Id).Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		return Ok(new
		{
			previousPageCursor = after > 0 ? after.ToString() : null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data = page.Select(t => new
			{
				id = t.Id,
				transactionType = t.Type,
				created = Stamp(t.Created),
				isPending = t.IsPending,
				agent = t.AgentId == null ? null : new { id = t.AgentId, type = t.AgentType, name = (string?)null },
				details = t.ItemId == null ? null : new { id = t.ItemId, name = t.ItemName, type = t.ItemType },
				currency = new { amount = t.Amount, type = "Robux" }
			})
		});
	}

	public class RecipientBody { public long userId { get; set; } public long amount { get; set; } }
	public class PayoutBody { public long actorId { get; set; } public string? payoutType { get; set; } public RecipientBody[]? recipients { get; set; } }

	/// <summary>
	/// One time payout from group funds (groups service checked permission and membership).
	/// FixedAmount amounts are robux, Percentage amounts are % of current funds.
	/// </summary>
	[HttpPost("/i1/groups/{groupId}/payouts")]
	public async Task<IActionResult> Payout(long groupId, [FromBody] PayoutBody body)
	{
		if (!Open()) return Err(403, 0, "Invalid access key");
		var list = (body.recipients ?? Array.Empty<RecipientBody>()).Where(r => r.amount > 0).ToList();
		if (list.Count == 0) return Err(400, 2, "The recipients are invalid.");
		var pct = string.Equals(body.payoutType, "Percentage", StringComparison.OrdinalIgnoreCase);
		if (pct && list.Sum(r => r.amount) > 100) return Err(400, 4, "The amounts are invalid.");
		if (list.Any(r => r.userId <= 0) || list.Select(r => r.userId).Distinct().Count() != list.Count) return Err(400, 2, "The recipients are invalid.");
		await using var tx = await _db.Database.BeginTransactionAsync();
		var funds = await GroupFunds.LockGroupAsync(_db, groupId); // held until commit
		var amounts = list.Select(r => (r.userId, amt: pct ? (long)Math.Floor(funds * (r.amount / 100.0)) : r.amount)).Where(x => x.amt > 0).ToList();
		long total;
		try { total = checked(amounts.Aggregate(0L, (a, x) => a + x.amt)); } // a wrapped sum must not look affordable
		catch (OverflowException) { return Err(400, 4, "The amounts are invalid."); }
		if (total <= 0 || total > funds || !await GroupFunds.DebitGroupAsync(_db, groupId, total)) return Err(400, 5, "Insufficient Rophux funds.");
		var now = DateTime.UtcNow;
		foreach (var (userId, amt) in amounts)
		{
			await GroupFunds.CreditUserAsync(_db, userId, amt);
			GroupFunds.PayoutRow(_db, groupId, userId, amt, "GroupPayout", now);
		}
		await _db.SaveChangesAsync();
		await tx.CommitAsync();
		return Ok(new { paid = total, robux = funds - total });
	}

	/// <summary>
	/// The group's recurring payout recipients.
	/// </summary>
	[HttpGet("/i1/groups/{groupId}/payouts/recurring")]
	public async Task<IActionResult> Recurring(long groupId)
	{
		if (!Open()) return Err(403, 0, "Invalid access key");
		var rows = await _db.GroupRecurringPayouts.Where(x => x.GroupId == groupId).OrderBy(x => x.Id).ToListAsync();
		return Ok(new { data = rows.Select(r => new { userId = r.UserId, percentage = r.Percentage }) });
	}

	/// <summary>
	/// Replaces the recurring payout recipients (percentages, total at most 100).
	/// </summary>
	[HttpPut("/i1/groups/{groupId}/payouts/recurring")]
	public async Task<IActionResult> SetRecurring(long groupId, [FromBody] PayoutBody body)
	{
		if (!Open()) return Err(403, 0, "Invalid access key");
		var list = (body.recipients ?? Array.Empty<RecipientBody>()).Where(r => r.amount > 0).GroupBy(r => r.userId).Select(g => g.First()).ToList();
		if (list.Any(r => r.amount > 100) || list.Sum(r => r.amount) > 100) return Err(400, 4, "The amounts are invalid.");
		_db.GroupRecurringPayouts.RemoveRange(_db.GroupRecurringPayouts.Where(x => x.GroupId == groupId));
		foreach (var r in list)
			_db.GroupRecurringPayouts.Add(new Database.Models.GroupRecurringPayout { GroupId = groupId, UserId = r.userId, Percentage = (int)r.amount });
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Group balance (internal, for the configure revenue page's funds line and admin).
	/// </summary>
	[HttpGet("/i1/groups/{groupId}/balance")]
	public async Task<IActionResult> Balance(long groupId)
	{
		if (!Open()) return Err(403, 0, "Invalid access key");
		return Ok(new { robux = (await _db.GroupBalances.FindAsync(groupId))?.Robux ?? 0 });
	}
}
