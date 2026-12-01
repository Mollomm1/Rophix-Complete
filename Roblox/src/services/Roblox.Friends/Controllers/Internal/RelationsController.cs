using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Friends.Database;

namespace Roblox.Friends.Controllers.Internal;

// accountsettings asks this to resolve Friends / Following / Followers privacy levels
[ApiController]
[Route("/i1")]
[ApiExplorerSettings(GroupName = "i1")]
public class RelationsController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly string _key;

	public RelationsController(AppDbContext db, IConfiguration config)
	{
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	/// <summary>
	/// Friendship and follows between two users.
	/// </summary>
	[HttpGet("relations")]
	public async Task<IActionResult> Relations([FromQuery] long userId, [FromQuery] long otherUserId)
	{
		if (string.IsNullOrEmpty(_key) || Request.Headers["X-Internal-Key"].ToString() != _key) return StatusCode(403);
		return Ok(new
		{
			friends = await _db.Friendships.AnyAsync(x => x.UserId == userId && x.FriendId == otherUserId),
			userFollowsOther = await _db.Follows.AnyAsync(x => x.FollowerId == userId && x.FolloweeId == otherUserId),
			otherFollowsUser = await _db.Follows.AnyAsync(x => x.FollowerId == otherUserId && x.FolloweeId == userId)
		});
	}

}
