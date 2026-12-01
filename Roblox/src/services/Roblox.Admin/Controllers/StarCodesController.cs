using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Star codes (a creator gets 5% of the Robux of purchases made with their code, paid by the site) and the Premium
/// subscriptions bought at checkout. Economy keeps both (BillingController, Premium.cs).
/// </summary>
public class StarCodesController : AdminBase
{
	private readonly Internal _i;
	private readonly Sql _sql;

	public StarCodesController(Internal i, Sql sql)
	{
		_i = i;
		_sql = sql;
	}

	private async Task<Dictionary<long, string>> NamesAsync(IEnumerable<long> ids) =>
		(await _sql.TryQueryAsync("users", "SELECT Id, Username FROM Users WHERE Id IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(ids.Distinct()) }))
			.ToDictionary(x => (long)x.Id, x => (string)x.Username);

	/// <summary>
	/// Star codes with how often they were used and what their creators got.
	/// </summary>
	[HttpGet("starcodes")]
	[Perm("starcodes.view")]
	public async Task<IActionResult> List([FromQuery] string? search)
	{
		var s = (search ?? "").Trim();
		long.TryParse(s, out var sid);
		using var c = _sql.Open("economy");
		var rows = (await c.QueryAsync("""
			SELECT s.Id, s.Code, s.UserId, s.Active, s.Note, s.CreatedBy, s.Created,
			       (SELECT COUNT(*) FROM Orders o WHERE o.StarCode = s.Code) AS Uses,
			       (SELECT ISNULL(SUM(o.StarCodeCents), 0) FROM Orders o WHERE o.StarCode = s.Code) AS Cents,
			       (SELECT MAX(o.Created) FROM Orders o WHERE o.StarCode = s.Code) AS LastUsed
			FROM StarCodes s
			WHERE @s = '' OR s.Code LIKE @like OR s.UserId = @sid OR s.Note LIKE @like
			ORDER BY s.Id DESC
			""", new { s, sid, like = "%" + s + "%" })).ToList();
		var names = await NamesAsync(rows.SelectMany(r => new[] { (long)r.UserId, (long)r.CreatedBy }));
		return Ok(new
		{
			data = rows.Select(r => new
			{
				id = (long)r.Id, code = (string)r.Code, userId = (long)r.UserId, userName = names.GetValueOrDefault((long)r.UserId), active = (bool)r.Active,
				note = (string?)r.Note, createdBy = (long)r.CreatedBy, createdByName = names.GetValueOrDefault((long)r.CreatedBy), created = (DateTime)r.Created,
				uses = (int)r.Uses, cents = (long)r.Cents, lastUsed = (DateTime?)r.LastUsed
			})
		});
	}

	public class CreateBody { public string? code { get; set; } public long userId { get; set; } public string? note { get; set; } }

	/// <summary>
	/// Gives a creator a star code.
	/// </summary>
	[HttpPost("starcodes")]
	[Perm("starcodes.manage")]
	public async Task<IActionResult> Create([FromBody] CreateBody b)
	{
		var exists = await _sql.TryScalarAsync<long>("users", "SELECT Id FROM Users WHERE Id = @id", new { id = b.userId });
		if (exists == null) return Bad("That user doesn't exist.");
		var r = await _i.PostAsync("economy", "/i1/star-codes", new { b.code, b.userId, b.note, createdBy = AdminId });
		if (r.Status == 200 && r.Body is { } body) AuditTarget("starcode", body.GetProperty("code").GetString()!);
		Audit(new { b.code, b.userId, b.note });
		return Pass(r);
	}

	public class ActiveBody { public bool active { get; set; } }

	/// <summary>
	/// Turns a star code off or back on.
	/// </summary>
	[HttpPost("starcodes/{id:long}/active")]
	[Perm("starcodes.manage")]
	public async Task<IActionResult> Active(long id, [FromBody] ActiveBody b)
	{
		AuditTarget("starcode", id);
		Audit(new { b.active });
		return Pass(await _i.PostAsync("economy", "/i1/star-codes/" + id + "/active", new { b.active }));
	}

	/// <summary>
	/// Premium subscriptions bought at checkout, the soonest renewal first.
	/// </summary>
	[HttpGet("subscriptions")]
	[Perm("economy.view")]
	public async Task<IActionResult> Subscriptions([FromQuery] string? status)
	{
		using var c = _sql.Open("economy");
		var rows = (await c.QueryAsync("""
			SELECT s.UserId, s.ProductId, s.Name, s.Robux, s.PriceCents, s.Started, s.RenewsOn, s.AutoRenew, s.Status, s.MembershipOn,
			       ISNULL((SELECT Cents FROM Credits WHERE UserId = s.UserId), 0) AS CreditCents
			FROM Subscriptions s
			WHERE @status = '' OR s.Status = @status
			ORDER BY CASE WHEN s.Status = 'Active' THEN 0 ELSE 1 END, s.RenewsOn
			""", new { status = status ?? "" })).ToList();
		var names = await NamesAsync(rows.Select(r => (long)r.UserId));
		var counts = await c.QueryAsync("SELECT Status, COUNT(*) AS N FROM Subscriptions GROUP BY Status");
		return Ok(new
		{
			counts = counts.ToDictionary(x => (string)x.Status, x => (int)x.N),
			data = rows.Select(r => new
			{
				userId = (long)r.UserId, userName = names.GetValueOrDefault((long)r.UserId), name = (string)r.Name, robux = (long)r.Robux, price = (long)r.PriceCents,
				started = (DateTime)r.Started, renewsOn = (DateTime)r.RenewsOn, autoRenew = (bool)r.AutoRenew, status = (string)r.Status,
				membershipOn = (bool)r.MembershipOn, credit = (long)r.CreditCents
			})
		});
	}
}
