using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.AccountSettings.Database;
using Roblox.AccountSettings.Services;

namespace Roblox.AccountSettings.Controllers.Internal;

// other services ask here before letting one user reach another
[ApiController]
[Route("/i1")]
[ApiExplorerSettings(GroupName = "i1")]
public class PrivacyController : ControllerBase
{

	private readonly Privacy _privacy;
	private readonly AppDbContext _db;
	private readonly string _key;

	public PrivacyController(Privacy privacy, AppDbContext db, IConfiguration config)
	{
		_privacy = privacy;
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) && Request.Headers["X-Internal-Key"].ToString() == _key;

	/// <summary>
	/// Can actor do setting (privateMessage, appChat, gameChat, inventory, trade) to target.
	/// </summary>
	[HttpGet("privacy/check")]
	public async Task<IActionResult> Check([FromQuery] string setting, [FromQuery] long actorUserId, [FromQuery] long targetUserId)
	{
		if (!KeyOk()) return StatusCode(403);
		var (allowed, reason) = await _privacy.CheckAsync(setting, actorUserId, targetUserId);
		return Ok(new { allowed, reason });
	}

	/// <summary>
	/// Same check for a privacy level another service stores (PrivacyLevel names).
	/// </summary>
	[HttpGet("privacy/check-level")]
	public async Task<IActionResult> CheckLevel([FromQuery] string level, [FromQuery] long actorUserId, [FromQuery] long targetUserId)
	{
		if (!KeyOk()) return StatusCode(403);
		var (allowed, reason) = await _privacy.CheckLevelAsync(level ?? "NoOne", actorUserId, targetUserId);
		return Ok(new { allowed, reason });
	}

	[HttpGet("blocks/between")]
	public async Task<IActionResult> Between([FromQuery] long userId, [FromQuery] long otherUserId)
	{
		if (!KeyOk()) return StatusCode(403);
		return Ok(new { blocked = await _privacy.BlockedEitherWayAsync(userId, otherUserId) });
	}

	// presence pushes go to friends only, so the level alone says whether they may see the server
	[HttpGet("users/{userId}/follow-me-privacy")]
	public async Task<IActionResult> FollowMe(long userId)
	{
		if (!KeyOk()) return StatusCode(403);
		return Ok(new { followMePrivacy = (await _privacy.GetAsync(userId)).FollowMePrivacy });
	}

	[HttpGet("users/{userId}/theme")]
	public async Task<IActionResult> Theme(long userId)
	{
		if (!KeyOk()) return StatusCode(403);
		return Ok(new { themeType = (await _privacy.GetAsync(userId)).Theme });
	}

	// join script RobloxLocale/GameLocale, null = never picked
	[HttpGet("users/{userId}/locale")]
	public async Task<IActionResult> Locale(long userId)
	{
		if (!KeyOk()) return StatusCode(403);
		return Ok(new { locale = (await _privacy.GetAsync(userId)).Locale });
	}

}
