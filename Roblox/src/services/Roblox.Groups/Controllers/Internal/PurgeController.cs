using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Groups.Database;

namespace Roblox.Groups.Controllers.Internal;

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
		n += await _db.GroupMembers.Where(x => x.UserId == userId).ExecuteDeleteAsync();
		n += await _db.JoinRequests.Where(x => x.UserId == userId).ExecuteDeleteAsync();
		n += await _db.WallPosts.Where(x => x.UserId == userId).ExecuteDeleteAsync();
		// owned groups go ownerless like 2021
		n += await _db.Groups.Where(x => x.OwnerId == userId).ExecuteUpdateAsync(s => s.SetProperty(x => x.OwnerId, 0L));
		return Ok(new { userId, rows = n });
	}

}
