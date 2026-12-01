using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.UserModeration.Controllers.V1;
using Roblox.UserModeration.Database;
using Roblox.UserModeration.Database.Models;
using Roblox.UserModeration.Services;

namespace Roblox.UserModeration.Controllers.Internal;

// admin panel side, internal key only
[ApiController]
[Route("/i1")]
[ApiExplorerSettings(GroupName = "i1")]
public class PunishmentsController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly ModerationService _mod;
	private readonly PurgeWorker _purge;
	private readonly string _key;

	public PunishmentsController(AppDbContext db, ModerationService mod, PurgeWorker purge, IConfiguration config)
	{
		_db = db;
		_mod = mod;
		_purge = purge;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) && Request.Headers["X-Internal-Key"].ToString() == _key;

	private static IActionResult Fail(int status, int code, string message) =>
		new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private object Row(Punishment p) => new
	{
		id = p.Id,
		userId = p.UserId,
		type = p.Type,
		description = PunishmentTypes.Get(p.Type)?.Description ?? p.Type,
		reason = p.Reason,
		offensiveItem = p.OffensiveItem,
		moderatorNote = p.ModeratorNote,
		moderatorId = p.ModeratorId,
		created = UserModerationController.Iso(p.Created),
		endDate = p.EndDate == null ? null : UserModerationController.Iso(p.EndDate.Value),
		reactivatedAt = p.ReactivatedAt == null ? null : UserModerationController.Iso(p.ReactivatedAt.Value),
		pardonedAt = p.PardonedAt == null ? null : UserModerationController.Iso(p.PardonedAt.Value),
		pardonedBy = p.PardonedBy,
		purgeAfter = ModerationService.IsDelete(p) && p.PardonedAt == null ? UserModerationController.Iso(_purge.PurgeAfter(p.Created)) : null,
		purgedAt = p.PurgedAt == null ? null : UserModerationController.Iso(p.PurgedAt.Value),
		active = ModerationService.IsActive(p)
	};

	/// <summary>
	/// Punishment types the tools can hand out.
	/// </summary>
	[HttpGet("punishment-types")]
	public IActionResult Types()
	{
		if (!KeyOk()) return Fail(403, 0, "Invalid access key");
		return Ok(new { data = PunishmentTypes.All.Select(t => new { name = t.Name, description = t.Description, days = t.Days }) });
	}

	public class PunishRequest
	{
		public long userId { get; set; }
		public string? type { get; set; }
		public string? reason { get; set; }
		public string? offensiveItem { get; set; }
		public string? moderatorNote { get; set; }
		public long moderatorId { get; set; }
	}

	/// <summary>
	/// Punishes a user. Live sessions stop working right away and land on not-approved.
	/// </summary>
	[HttpPost("punishments")]
	public async Task<IActionResult> Create([FromBody] PunishRequest r)
	{
		if (!KeyOk()) return Fail(403, 0, "Invalid access key");
		var t = PunishmentTypes.Get(r.type);
		if (t == null) return Fail(400, 1, "Unknown punishment type.");
		if (r.userId <= 0) return Fail(400, 2, "Invalid user.");
		var now = DateTime.UtcNow;
		var p = new Punishment
		{
			UserId = r.userId,
			Type = t.Name,
			Reason = string.IsNullOrWhiteSpace(r.reason) ? null : r.reason.Trim(),
			OffensiveItem = string.IsNullOrWhiteSpace(r.offensiveItem) ? null : r.offensiveItem.Trim(),
			ModeratorNote = string.IsNullOrWhiteSpace(r.moderatorNote) ? null : r.moderatorNote.Trim(),
			ModeratorId = r.moderatorId,
			Created = now,
			EndDate = t.Ban ? now.AddDays(t.Days) : null
		};
		_db.Punishments.Add(p);
		await _db.SaveChangesAsync();
		await _mod.SyncFlagAsync(r.userId);
		if (t.Name != "Reminder") // 2021: the game session dies with the duplicate login message
		{
			var resolver = HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.IServiceResolver>();
			var http = HttpContext.RequestServices.GetRequiredService<IHttpClientFactory>();
			_ = KickFromGamesAsync(resolver, http, r.userId);
		}
		return Ok(Row(p));
	}

	private async Task KickFromGamesAsync(Roblox.ServiceDiscovery.IServiceResolver resolver, IHttpClientFactory http, long userId)
	{
		try
		{
			var svc = await resolver.GetServiceAsync("games");
			var ep = svc.PickEndpoint();
			using var client = http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(30);
			client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
			using var _ = await client.PostAsync("http://" + ep.Host + ":" + ep.Port + "/i1/users/" + userId + "/kick",
				new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
		}
		catch { } // not in a game or games down, the session is dead anyway
	}

	/// <summary>
	/// Every punishment a user got, newest first.
	/// </summary>
	[HttpGet("users/{userId}/punishments")]
	public async Task<IActionResult> History(long userId)
	{
		if (!KeyOk()) return Fail(403, 0, "Invalid access key");
		var rows = await _db.Punishments.Where(x => x.UserId == userId).OrderByDescending(x => x.Created).ToListAsync();
		var gov = ModerationService.Governing(rows.Where(ModerationService.IsActive).ToList());
		return Ok(new { current = gov == null ? null : Row(gov), data = rows.Select(Row) });
	}

	public class PardonRequest
	{
		public long moderatorId { get; set; }
	}

	/// <summary>
	/// Lifts a punishment without the user acknowledging it.
	/// </summary>
	[HttpPost("punishments/{id}/pardon")]
	public async Task<IActionResult> Pardon(long id, [FromBody] PardonRequest r)
	{
		if (!KeyOk()) return Fail(403, 0, "Invalid access key");
		var p = await _db.Punishments.FindAsync(id);
		if (p == null) return Fail(404, 3, "Punishment not found.");
		// data is gone, nothing left to give back
		if (p.PurgedAt != null) return Fail(400, 4, "This account was fully deleted and can not be pardoned.");
		if (p.PardonedAt == null)
		{
			p.PardonedAt = DateTime.UtcNow;
			p.PardonedBy = r.moderatorId;
			await _db.SaveChangesAsync();
		}
		await _mod.SyncFlagAsync(p.UserId);
		return Ok(Row(p));
	}

	/// <summary>
	/// Current punishment for many users at once, users without one are left out.
	/// </summary>
	[HttpPost("users/moderation-status")]
	public async Task<IActionResult> Status([FromBody] List<long> userIds)
	{
		if (!KeyOk()) return Fail(403, 0, "Invalid access key");
		var active = await _db.Punishments.Where(x => userIds.Contains(x.UserId) && x.ReactivatedAt == null && x.PardonedAt == null).ToListAsync();
		var data = active.GroupBy(x => x.UserId)
			.Select(g => ModerationService.Governing(g.OrderByDescending(x => x.Created).ToList())!)
			.Select(Row).ToList();
		return Ok(new { data });
	}

}
