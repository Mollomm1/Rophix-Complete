using Dapper;
using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;
using System.Text.Json;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Site-wide transactions, trades and resale listings.
/// </summary>
public class EconomyController : AdminBase
{
	private readonly Sql _sql;

	public EconomyController(Sql sql) => _sql = sql;

	private async Task<Dictionary<long, string>> NamesAsync(IEnumerable<long> ids) =>
		(await _sql.TryQueryAsync("users", "SELECT Id, Username FROM Users WHERE Id IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(ids.Distinct()) }))
			.ToDictionary(x => (long)x.Id, x => (string)x.Username);

	[HttpGet("economy/transactions")]
	[Perm("economy.view")]
	public async Task<IActionResult> Transactions([FromQuery] string? type, [FromQuery] long? userId, [FromQuery] long? itemId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
	{
		pageSize = Math.Clamp(pageSize, 10, 200);
		var where = new List<string> { "1 = 1" };
		if (!string.IsNullOrEmpty(type)) where.Add("Type = @type");
		if (userId != null) where.Add("UserId = @userId");
		if (itemId != null) where.Add("ItemId = @itemId");
		var w = " WHERE " + string.Join(" AND ", where);
		var p = new { type, userId, itemId, skip = (Math.Max(1, page) - 1) * pageSize, take = pageSize };
		using var c = _sql.Open("economy");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Transactions" + w, p);
		var rows = (await c.QueryAsync("SELECT Id, UserId, Created, IsPending, Type, Amount, CurrencyType, AgentType, AgentId, AgentName, ItemId, ItemName, ItemType FROM Transactions"
			+ w + " ORDER BY Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", p)).ToList();
		var types = await c.QueryAsync<string>("SELECT DISTINCT Type FROM Transactions ORDER BY Type");
		var names = await NamesAsync(rows.Select(r => (long)r.UserId));
		return Ok(new { total, types, data = rows.Select(r => new { tx = r, userName = names.GetValueOrDefault((long)r.UserId) }) });
	}

	[HttpGet("economy/trades")]
	[Perm("economy.view")]
	public async Task<IActionResult> Trades([FromQuery] string? status, [FromQuery] long? userId, [FromQuery] int page = 1)
	{
		var take = 50;
		var where = new List<string> { "1 = 1" };
		if (!string.IsNullOrEmpty(status)) where.Add("Status = @status");
		if (userId != null) where.Add("(SenderId = @userId OR ReceiverId = @userId)");
		var w = " WHERE " + string.Join(" AND ", where);
		var p = new { status, userId, skip = (Math.Max(1, page) - 1) * take, take };
		using var c = _sql.Open("economy");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Trades" + w, p);
		var rows = (await c.QueryAsync("SELECT * FROM Trades" + w + " ORDER BY Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", p)).ToList();
		var ids = rows.Select(r => (long)r.Id).ToList();
		var items = (await c.QueryAsync("SELECT TradeId, OwnerId, UserAssetId, AssetId FROM TradeItems WHERE TradeId IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(ids) })).ToList();
		var statuses = await c.QueryAsync<string>("SELECT DISTINCT Status FROM Trades ORDER BY Status");
		var names = await NamesAsync(rows.SelectMany(r => new[] { (long)r.SenderId, (long)r.ReceiverId }));
		return Ok(new
		{
			total, statuses,
			data = rows.Select(r => new
			{
				trade = r, senderName = names.GetValueOrDefault((long)r.SenderId), receiverName = names.GetValueOrDefault((long)r.ReceiverId),
				items = items.Where(i => (long)i.TradeId == (long)r.Id)
			})
		});
	}

	[HttpGet("economy/resale")]
	[Perm("economy.view")]
	public async Task<IActionResult> Resale([FromQuery] int page = 1)
	{
		var take = 50;
		using var c = _sql.Open("economy");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ResaleSales");
		var sales = (await c.QueryAsync("SELECT * FROM ResaleSales ORDER BY Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", new { skip = (Math.Max(1, page) - 1) * take, take })).ToList();
		var listings = (await c.QueryAsync("SELECT TOP 200 * FROM ResaleListings ORDER BY Price")).ToList();
		var names = await NamesAsync(sales.SelectMany(s => new[] { (long)s.SellerId, (long)s.BuyerId }).Concat(listings.Select(l => (long)l.SellerId)));
		return Ok(new { total, sales, listings, users = names.ToDictionary(k => k.Key.ToString(), v => v.Value) });
	}
}
