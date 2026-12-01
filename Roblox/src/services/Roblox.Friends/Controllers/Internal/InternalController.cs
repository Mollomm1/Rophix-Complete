using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Friends.Database;

namespace Roblox.Friends.Controllers;

[ApiController]
public class InternalController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly string _key;

	public InternalController(AppDbContext db, IConfiguration config)
	{
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool Open()
	{
		if (string.IsNullOrEmpty(_key)) return false;
		return string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);
	}

	private IActionResult Key() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

	/// <summary>
	/// Lists friend ids.
	/// </summary>
	[HttpGet("/i1/users/{userId}/friends")]
	public async Task<IActionResult> Friends(long userId)
	{
		if (!Open()) return Key();
		var ids = await _db.Friendships.Where(x => x.UserId == userId).Select(x => x.FriendId).ToListAsync();
		return Ok(new { friendIds = ids });
	}

	/// <summary>
	/// Counts friends.
	/// </summary>
	[HttpGet("/i1/users/{userId}/friend-count")]
	public async Task<IActionResult> Count(long userId)
	{
		if (!Open()) return Key();
		return Ok(new { count = await _db.Friendships.CountAsync(x => x.UserId == userId) });
	}

	/// <summary>
	/// Counts incoming requests.
	/// </summary>
	[HttpGet("/i1/requests/incoming")]
	public async Task<IActionResult> Incoming([FromQuery] long userId)
	{
		if (!Open()) return Key();
		return Ok(new { count = await _db.FriendRequests.CountAsync(x => x.TargetId == userId) });
	}

	/// <summary>
	/// Checks a follow.
	/// </summary>
	[HttpGet("/i1/follows/exists")]
	public async Task<IActionResult> FollowExists([FromQuery] long followerId, [FromQuery] long followeeId)
	{
		if (!Open()) return Key();
		return Ok(new { following = await _db.Follows.AnyAsync(x => x.FollowerId == followerId && x.FolloweeId == followeeId) });
	}

	public class PairBody
	{
		public long a { get; set; }
		public long b { get; set; }
	}

	/// <summary>
	/// Adds a friend request.
	/// </summary>
	[HttpPost("/i1/requests")]
	public async Task<IActionResult> AddRequest([FromBody] PairBody body)
	{
		if (!Open()) return Key();
		if (!await _db.FriendRequests.AnyAsync(x => x.RequesterId == body.a && x.TargetId == body.b))
		{
			_db.FriendRequests.Add(new Database.Models.FriendRequest
			{ RequesterId = body.a, TargetId = body.b, Created = DateTime.UtcNow });
			await _db.SaveChangesAsync();
		}
		return Ok(new { });
	}

	/// <summary>
	/// Removes a friend request.
	/// </summary>
	[HttpDelete("/i1/requests")]
	public async Task<IActionResult> DropRequest([FromBody] PairBody body)
	{
		if (!Open()) return Key();
		var r = await _db.FriendRequests.FirstOrDefaultAsync(x => x.RequesterId == body.a && x.TargetId == body.b);
		if (r != null)
		{
			_db.FriendRequests.Remove(r);
			await _db.SaveChangesAsync();
		}
		return Ok(new { });
	}

	/// <summary>
	/// Adds both friendship rows.
	/// </summary>
	[HttpPost("/i1/friendships")]
	public async Task<IActionResult> AddFriendship([FromBody] PairBody body)
	{
		if (!Open()) return Key();
		foreach (var (u, f) in new[] { (body.a, body.b), (body.b, body.a) })
			if (!await _db.Friendships.AnyAsync(x => x.UserId == u && x.FriendId == f))
				_db.Friendships.Add(new Database.Models.Friendship
				{ UserId = u, FriendId = f, Created = DateTime.UtcNow });
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Removes both friendship rows.
	/// </summary>
	[HttpDelete("/i1/friendships")]
	public async Task<IActionResult> DropFriendship([FromBody] PairBody body)
	{
		if (!Open()) return Key();
		var rows = await _db.Friendships.Where(x =>
			(x.UserId == body.a && x.FriendId == body.b) || (x.UserId == body.b && x.FriendId == body.a)).ToListAsync();
		_db.Friendships.RemoveRange(rows);
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Adds a follow.
	/// </summary>
	[HttpPost("/i1/follows")]
	public async Task<IActionResult> AddFollow([FromBody] PairBody body)
	{
		if (!Open()) return Key();
		if (!await _db.Follows.AnyAsync(x => x.FollowerId == body.a && x.FolloweeId == body.b))
		{
			_db.Follows.Add(new Database.Models.Follow
			{ FollowerId = body.a, FolloweeId = body.b, Created = DateTime.UtcNow });
			await _db.SaveChangesAsync();
		}
		return Ok(new { });
	}

	/// <summary>
	/// Removes a follow.
	/// </summary>
	[HttpDelete("/i1/follows")]
	public async Task<IActionResult> DropFollow([FromBody] PairBody body)
	{
		if (!Open()) return Key();
		var r = await _db.Follows.FirstOrDefaultAsync(x => x.FollowerId == body.a && x.FolloweeId == body.b);
		if (r != null)
		{
			_db.Follows.Remove(r);
			await _db.SaveChangesAsync();
		}
		return Ok(new { });
	}
}
