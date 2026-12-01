using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Roblox.Economy.Controllers;

/// <summary>
/// accountinformation.roblox.com/v1/star-code-affiliates (2021): the star code saved on the account. The gateway sends
/// this path of accountinformation.&lt;domain&gt; here, next to the star codes. Checkout uses the saved code when the
/// request names none.
/// </summary>
public partial class BillingController
{
	public class StarCodeAffiliateRequest { public string? code { get; set; } }

	private async Task<Database.Models.StarCode?> SavedStarCodeAsync(long userId) =>
		await (from a in _db.StarCodeAffiliates.AsNoTracking()
			   join s in _db.StarCodes.AsNoTracking() on a.StarCodeId equals s.Id
			   where a.UserId == userId && s.Active
			   select s).FirstOrDefaultAsync();

	private async Task<object> AffiliateAsync(Database.Models.StarCode s)
	{
		string? name = null;
		var (st, doc) = await _calls.CallAsync("users", "GET", "/v1/users/" + s.UserId);
		using (doc)
			if (st == 200 && doc != null && doc.RootElement.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) name = n.GetString();
		return new { userId = s.UserId, name, code = s.Code };
	}

	/// <summary>
	/// Gets the star code affiliate of the authenticated user (empty when there is none).
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpGet("/v1/star-code-affiliates")]
	public async Task<IActionResult> GetStarCodeAffiliate()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (!await _calls.FlagOnAsync("FFlagStarCodesEnabled")) return Ok();
		var s = await SavedStarCodeAsync(me.Value);
		return s == null ? Ok() : Ok(await AffiliateAsync(s));
	}

	/// <summary>
	/// Adds (or replaces) the star code affiliate of the authenticated user.
	/// </summary>
	/// <response code="400">1: The code was invalid. 2: You can't use your own star code.</response>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpPost("/v1/star-code-affiliates")]
	public async Task<IActionResult> SetStarCodeAffiliate([FromBody] StarCodeAffiliateRequest body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var s = await FindStarCodeAsync(body?.code);
		if (s == null || !await _calls.FlagOnAsync("FFlagStarCodesEnabled")) return BadRequest(Err(1, "The code was invalid."));
		if (s.UserId == me.Value) return BadRequest(Err(2, "You can't use your own star code."));
		await _db.Database.ExecuteSqlInterpolatedAsync($"""
			MERGE StarCodeAffiliates WITH (HOLDLOCK) AS t USING (SELECT {me.Value} AS UserId) AS x ON t.UserId = x.UserId
			WHEN MATCHED THEN UPDATE SET StarCodeId = {s.Id}, Created = {DateTime.UtcNow}
			WHEN NOT MATCHED THEN INSERT (UserId, StarCodeId, Created) VALUES ({me.Value}, {s.Id}, {DateTime.UtcNow});
			""");
		return Ok(await AffiliateAsync(s));
	}

	/// <summary>
	/// Removes the star code affiliate of the authenticated user.
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpDelete("/v1/star-code-affiliates")]
	public async Task<IActionResult> DeleteStarCodeAffiliate()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		await _db.Database.ExecuteSqlInterpolatedAsync($"DELETE StarCodeAffiliates WHERE UserId = {me.Value}");
		return Ok(new { });
	}
}
