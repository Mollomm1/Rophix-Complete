using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Roblox Cards (gift cards): make batches, look them up, turn them off. Economy keeps them (BillingController);
/// a card's code is only ever in the answer to its creation, the list shows its last 4.
/// </summary>
public class GiftCardsController : AdminBase
{
	private readonly Internal _i;
	private readonly Sql _sql;

	public GiftCardsController(Internal i, Sql sql)
	{
		_i = i;
		_sql = sql;
	}

	private async Task<Dictionary<long, string>> NamesAsync(IEnumerable<long> ids) =>
		(await _sql.TryQueryAsync("users", "SELECT Id, Username FROM Users WHERE Id IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(ids.Distinct()) }))
			.ToDictionary(x => (long)x.Id, x => (string)x.Username);

	/// <summary>
	/// Cards, newest first. status: unused / redeemed / disabled / expired; search: last 4 of the code, a note, a batch or a user id.
	/// </summary>
	[HttpGet("giftcards")]
	[Perm("giftcards.view")]
	public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] string? search, [FromQuery] string? batch, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
	{
		pageSize = Math.Clamp(pageSize, 10, 200);
		var now = DateTime.UtcNow;
		var where = new List<string> { "1 = 1" };
		if (status == "unused") where.Add("RedeemedBy IS NULL AND Disabled = 0 AND (Expires IS NULL OR Expires > @now)");
		else if (status == "redeemed") where.Add("RedeemedBy IS NOT NULL");
		else if (status == "disabled") where.Add("Disabled = 1 AND RedeemedBy IS NULL");
		else if (status == "expired") where.Add("RedeemedBy IS NULL AND Expires <= @now");
		if (!string.IsNullOrWhiteSpace(batch)) where.Add("Batch = @batch");
		var s = (search ?? "").Trim();
		long.TryParse(s, out var sid);
		var hint = new string(s.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
		if (s.Length > 0)
			where.Add("(CodeHint = @hint OR Note LIKE @like OR Batch = @s" + (sid > 0 ? " OR RedeemedBy = @sid OR Id = @sid" : "") + ")");
		var w = " WHERE " + string.Join(" AND ", where);
		var p = new { now, batch, s, sid, hint = hint.Length >= 4 ? hint[^4..] : hint, like = "%" + s + "%", skip = (Math.Max(1, page) - 1) * pageSize, take = pageSize };
		using var c = _sql.Open("economy");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM GiftCards" + w, p);
		var rows = (await c.QueryAsync("SELECT Id, CodeHint, Kind, Format, Value, Note, Batch, CreatedBy, Created, Expires, Disabled, RedeemedBy, Redeemed FROM GiftCards"
			+ w + " ORDER BY Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", p)).ToList();
		var stats = await c.QueryFirstAsync("""
			SELECT COUNT(*) AS cards,
			       SUM(CASE WHEN RedeemedBy IS NOT NULL THEN 1 ELSE 0 END) AS redeemed,
			       ISNULL(SUM(CASE WHEN Kind = 'Credit' THEN Value END), 0) AS creditIssued,
			       ISNULL(SUM(CASE WHEN Kind = 'Credit' AND RedeemedBy IS NOT NULL THEN Value END), 0) AS creditRedeemed,
			       ISNULL(SUM(CASE WHEN Kind = 'Robux' THEN Value END), 0) AS robuxIssued,
			       ISNULL(SUM(CASE WHEN Kind = 'Robux' AND RedeemedBy IS NOT NULL THEN Value END), 0) AS robuxRedeemed
			FROM GiftCards
			""");
		var names = await NamesAsync(rows.SelectMany(r => new[] { (long)r.CreatedBy, r.RedeemedBy == null ? 0L : (long)r.RedeemedBy }).Where(x => x > 0));
		return Ok(new
		{
			total, stats,
			data = rows.Select(r => new
			{
				id = (long)r.Id, codeHint = (string)r.CodeHint, kind = (string)r.Kind, format = (string)r.Format, value = (long)r.Value, note = (string?)r.Note, batch = (string?)r.Batch,
				createdBy = (long)r.CreatedBy, createdByName = names.GetValueOrDefault((long)r.CreatedBy), created = (DateTime)r.Created, expires = (DateTime?)r.Expires,
				disabled = (bool)r.Disabled, redeemedBy = (long?)r.RedeemedBy, redeemedByName = r.RedeemedBy == null ? null : names.GetValueOrDefault((long)r.RedeemedBy),
				redeemed = (DateTime?)r.Redeemed,
				status = r.RedeemedBy != null ? "Redeemed" : (bool)r.Disabled ? "Disabled" : r.Expires != null && (DateTime)r.Expires <= now ? "Expired" : "Unused"
			})
		});
	}

	public class CreateBody
	{
		public int count { get; set; } = 1;
		public string? kind { get; set; }   // Credit (value in cents) or Robux
		public string? format { get; set; } // PIN: Numeric | RB | RI
		public long value { get; set; }
		public string? note { get; set; }
		public DateTime? expires { get; set; }
	}

	/// <summary>
	/// Makes a batch of cards and answers with their codes (shown once: they aren't kept anywhere).
	/// </summary>
	[HttpPost("giftcards")]
	[Perm("giftcards.create")]
	public async Task<IActionResult> Create([FromBody] CreateBody b)
	{
		var r = await _i.PostAsync("economy", "/i1/gift-cards", new { b.count, b.kind, b.format, b.value, b.note, b.expires, createdBy = AdminId });
		if (r.Status == 200 && r.Body is { } body && body.TryGetProperty("batch", out var batch))
		{
			AuditTarget("giftcards", batch.GetString()!);
			Audit(new { b.count, b.kind, b.format, b.value, b.note, b.expires }); // never the codes
		}
		return Pass(r);
	}

	public class DisableBody { public bool disabled { get; set; } }

	/// <summary>
	/// Turns a card off or back on.
	/// </summary>
	[HttpPost("giftcards/{id:long}/disabled")]
	[Perm("giftcards.manage")]
	public async Task<IActionResult> Disable(long id, [FromBody] DisableBody b)
	{
		AuditTarget("giftcard", id);
		Audit(new { b.disabled });
		return Pass(await _i.PostAsync("economy", "/i1/gift-cards/" + id + "/disabled", new { b.disabled }));
	}

	/// <summary>
	/// Turns every unused card of a batch off.
	/// </summary>
	[HttpPost("giftcards/batches/{batch}/disable")]
	[Perm("giftcards.manage")]
	public async Task<IActionResult> DisableBatch(string batch)
	{
		using var c = _sql.Open("economy");
		var ids = (await c.QueryAsync<long>("SELECT Id FROM GiftCards WHERE Batch = @batch AND RedeemedBy IS NULL AND Disabled = 0", new { batch })).ToList();
		foreach (var id in ids) await _i.PostAsync("economy", "/i1/gift-cards/" + id + "/disabled", new { disabled = true });
		AuditTarget("giftcards", batch);
		Audit(new { disabled = ids.Count });
		return Ok(new { disabled = ids.Count });
	}
}
