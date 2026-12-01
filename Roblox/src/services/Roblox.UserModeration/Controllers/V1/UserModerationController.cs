using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Distributed;
using Roblox.Authentication.Client;
using Roblox.UserModeration.Api.Models.Response;
using Roblox.UserModeration.Client;
using Roblox.UserModeration.Database;
using Roblox.UserModeration.Database.Models;
using Roblox.UserModeration.Services;

namespace Roblox.UserModeration.Controllers.V1;

[ApiController]
[Route("/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class UserModerationController : ControllerBase
{

	private readonly AuthClient _auth;
	private readonly ModerationService _mod;
	private readonly AppDbContext _db;
	private readonly IDistributedCache _cache;

	public UserModerationController(AuthClient auth, ModerationService mod, AppDbContext db, IDistributedCache cache)
	{
		_cache = cache;
		_auth = auth;
		_mod = mod;
		_db = db;
	}

	private static IActionResult Fail(int status, int code, string message) =>
		new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private static IActionResult Denied() => Fail(401, 0, "Authorization has been denied for this request.");

	public static string Iso(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

	public static NotApprovedResponse View(Punishment p)
	{
		var bad = string.IsNullOrEmpty(p.Reason) && string.IsNullOrEmpty(p.OffensiveItem)
			? Array.Empty<BadUtterance>()
			: new[] { new BadUtterance { abuseType = p.Reason ?? "", utteranceText = p.OffensiveItem ?? "" } };
		return new NotApprovedResponse
		{
			punishedUserId = p.UserId,
			messageToUser = p.ModeratorNote ?? "",
			punishmentTypeDescription = PunishmentTypes.Get(p.Type)?.Description ?? p.Type,
			punishmentId = p.Id,
			beginDate = Iso(p.Created),
			endDate = p.EndDate == null ? null : Iso(p.EndDate.Value),
			badUtterances = bad
		};
	}

	/// <summary>
	/// Get the data for not approved for a currently authenticated but punished user.
	/// </summary>
	/// <response code="200">Returns the worst unacknowledged punishment and its corresponding bad utterances, if exists. Otherwise, returns an empty response.</response>
	/// <response code="401">User isn't authenticated.<br />0: Authorization has been denied for this request.</response>
	[HttpGet("not-approved")]
	[ProducesResponseType(typeof(NotApprovedResponse), 200)]
	public async Task<IActionResult> GetNotApproved()
	{
		// moderated sessions are dead everywhere else, this one still has to see them
		var me = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"], allowModerated: true);
		if (me == null) return Denied();
		// the site asks on every load, only touch the db for flagged users
		if (!me.Moderated && await _cache.GetStringAsync(ModerationService.FlagKey(me.UserId)) == null) return Ok(new { });
		var p = ModerationService.Governing(await _mod.ActiveAsync(me.UserId));
		if (p == null)
		{
			await _mod.SyncFlagAsync(me.UserId); // stale flag
			return Ok(new { });
		}
		return Ok(View(p));
	}

	/// <summary>
	/// Post the acceptance of terms of service of an authenticated but moderated user.
	/// </summary>
	/// <response code="200">Returns an empty response.</response>
	/// <response code="400">Invalid punishment for acknowledgment.<br />2: Invalid punishment for acknowledgment.</response>
	/// <response code="401">User isn't authenticated.<br />0: Authorization has been denied for this request.</response>
	/// <response code="403">0: Token Validation Failed</response>
	[HttpPost("not-approved/reactivate")]
	[ProducesResponseType(typeof(SetAllPunishmentAcknowledgmentResponse), 200)]
	public async Task<IActionResult> Reactivate()
	{
		var me = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"], allowModerated: true);
		if (me == null) return Denied();
		if (!string.IsNullOrEmpty(me.CsrfToken) && Request.Headers["X-CSRF-TOKEN"].ToString() != me.CsrfToken)
		{
			Response.Headers["x-csrf-token"] = me.CsrfToken;
			return Fail(403, 0, "Token Validation Failed");
		}
		var active = await _mod.ActiveAsync(me.UserId);
		// nothing to ack, or something still running (ban not over, deleted)
		if (active.Count == 0 || active.Any(p => !ModerationService.CanReactivate(p)))
			return Fail(400, 2, "Invalid punishment for acknowledgment.");
		foreach (var p in active) p.ReactivatedAt = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		await _mod.SyncFlagAsync(me.UserId);
		return Ok(new SetAllPunishmentAcknowledgmentResponse());
	}

}
