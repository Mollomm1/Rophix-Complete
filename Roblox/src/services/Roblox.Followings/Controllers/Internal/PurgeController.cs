using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Followings.Database;

namespace Roblox.Followings.Controllers.Internal;

// account deletion purge, usermoderation calls this once the hold period is over
[ApiController]
[Route("/i1")]
[ApiExplorerSettings(GroupName = "i1")]
public class PurgeController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly string _key;

	public PurgeController(AppDbContext db, IConfiguration config)
	{
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	/// <summary>
	/// Deletes a terminated user's data, keeps what login needs.
	/// </summary>
	[HttpPost("users/{userId}/purge")]
	public async Task<IActionResult> Purge(long userId)
	{
		if (string.IsNullOrEmpty(_key) || Request.Headers["X-Internal-Key"].ToString() != _key)
			return StatusCode(403, new { errors = new[] { new { code = 0, message = "Invalid access key" } } });
		var n = 0;
		n += await _db.UniverseFollows.Where(x => x.UserId == userId).ExecuteDeleteAsync();
		return Ok(new { userId, rows = n });
	}

	/// <summary>
	/// Everyone following a universe (games fans game update notifications out to them).
	/// </summary>
	[HttpGet("universes/{universeId}/followers")]
	public async Task<IActionResult> Followers(long universeId)
	{
		if (string.IsNullOrEmpty(_key) || Request.Headers["X-Internal-Key"].ToString() != _key)
			return StatusCode(403, new { errors = new[] { new { code = 0, message = "Invalid access key" } } });
		var ids = await _db.UniverseFollows.AsNoTracking().Where(x => x.UniverseId == universeId).Select(x => x.UserId).Distinct().ToListAsync();
		return Ok(new { universeId, userIds = ids });
	}

}
