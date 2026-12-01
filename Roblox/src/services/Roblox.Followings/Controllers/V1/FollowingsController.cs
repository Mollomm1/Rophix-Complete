using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Followings.Database;

namespace Roblox.Followings.Controllers;
[ApiController]
public class FollowingsController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;

	public FollowingsController(AppDbContext db, AuthClient auth)
	{
		_db = db;
		_auth = auth;
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	private async Task<long?> MeAsync()
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]); // check session
		return check?.UserId;
	}

	/// <summary>
	/// Gets all universes followed by a user.
	/// </summary>
	[HttpGet("/v1/users/{userId}/universes")]
	public async Task<IActionResult> GetFollowed(long userId)
	{
		var rows = await _db.UniverseFollows.Where(x => x.UserId == userId).ToListAsync();
		return Ok(new
		{
			data = rows.Select(x => new { universeId = x.UniverseId, userId = x.UserId }).ToList()
		});
	}

	/// <summary>
	/// Gets the follow status between a user and a universe.
	/// </summary>
	[HttpGet("/v1/users/{userId}/universes/{universeId}/status")]
	public async Task<IActionResult> GetStatus(long userId, long universeId)
	{
		var following = await _db.UniverseFollows.AnyAsync(x => x.UserId == userId && x.UniverseId == universeId);
		var count = await _db.UniverseFollows.CountAsync(x => x.UserId == userId);

		return Ok(new
		{
			UniverseId = universeId,
			UserId = userId,
			CanFollow = true,
			IsFollowing = following,
			FollowingCountByType = count,
			FollowingLimitByType = 100
		});
	}

	/// <summary>
	/// Follows a universe.
	/// </summary>
	[HttpPost("/v1/users/{userId}/universes/{universeId}")]
	public async Task<IActionResult> Follow(long userId, long universeId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (me != userId) return Denied();

		if (!await _db.UniverseFollows.AnyAsync(x => x.UserId == userId && x.UniverseId == universeId))
		{
			_db.UniverseFollows.Add(new Database.Models.UniverseFollow
			{
				UserId = userId,
				UniverseId = universeId,
				Created = DateTime.UtcNow
			});
			await _db.SaveChangesAsync();
		}
		return Ok(new { universeId, userId });
	}

	/// <summary>
	/// Unfollows a universe.
	/// </summary>
	[HttpDelete("/v1/users/{userId}/universes/{universeId}")]
	public async Task<IActionResult> Unfollow(long userId, long universeId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (me != userId) return Denied();

		var rows = await _db.UniverseFollows.Where(x => x.UserId == userId && x.UniverseId == universeId).ToListAsync();
		_db.UniverseFollows.RemoveRange(rows);
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

}
