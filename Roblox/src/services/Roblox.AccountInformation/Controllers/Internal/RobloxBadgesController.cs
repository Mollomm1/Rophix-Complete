using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.AccountInformation.Database;
using Roblox.AccountInformation.Services;

namespace Roblox.AccountInformation.Controllers.Internal;

// hand awarded roblox badges, the admin panel drives these
[ApiController]
[Route("/i1")]
[ApiExplorerSettings(GroupName = "i1")]
public class RobloxBadgesController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly RobloxBadges _badges;
	private readonly string _key;

	public RobloxBadgesController(AppDbContext db, RobloxBadges badges, IConfiguration config)
	{
		_db = db;
		_badges = badges;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool Open() => !string.IsNullOrEmpty(_key) && Request.Headers["X-Internal-Key"].ToString() == _key;
	private IActionResult Key() => StatusCode(403, new { errors = new[] { new { code = 0, message = "Invalid access key" } } });

	/// <summary>
	/// Every roblox badge, whether it is worked out live, and whether this user holds it (and by grant).
	/// </summary>
	[HttpGet("users/{userId}/roblox-badges")]
	public async Task<IActionResult> List(long userId)
	{
		if (!Open()) return Key();
		var held = (await _badges.ForUserAsync(userId)).Select(b => b.Id).ToHashSet();
		var granted = (await _db.RobloxBadgeGrants.Where(x => x.UserId == userId).Select(x => x.BadgeId).ToListAsync()).ToHashSet();
		return Ok(new
		{
			data = RobloxBadges.All.Select(b => new
			{
				id = b.Id,
				name = b.Name,
				automatic = RobloxBadges.Automatic.Contains(b.Id),
				held = held.Contains(b.Id),
				granted = granted.Contains(b.Id)
			})
		});
	}

	/// <summary>
	/// Awards a hand given badge.
	/// </summary>
	[HttpPost("users/{userId}/roblox-badges/{badgeId:int}")]
	public async Task<IActionResult> Grant(long userId, int badgeId)
	{
		if (!Open()) return Key();
		if (!RobloxBadges.All.Any(b => b.Id == badgeId) || RobloxBadges.Automatic.Contains(badgeId))
			return BadRequest(new { errors = new[] { new { code = 1, message = "That badge can't be granted by hand." } } });
		if (!await _db.RobloxBadgeGrants.AnyAsync(x => x.UserId == userId && x.BadgeId == badgeId))
		{
			_db.RobloxBadgeGrants.Add(new() { UserId = userId, BadgeId = badgeId, Granted = DateTime.UtcNow });
			await _db.SaveChangesAsync();
		}
		return Ok(new { });
	}

	/// <summary>
	/// Takes a hand given badge away.
	/// </summary>
	[HttpDelete("users/{userId}/roblox-badges/{badgeId:int}")]
	public async Task<IActionResult> Revoke(long userId, int badgeId)
	{
		if (!Open()) return Key();
		await _db.RobloxBadgeGrants.Where(x => x.UserId == userId && x.BadgeId == badgeId).ExecuteDeleteAsync();
		return Ok(new { });
	}
}
