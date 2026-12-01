using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Roblox.Authentication.Client;
using Roblox.Friends.Database;
using Roblox.Friends.Database.Models;
using Roblox.Users.Client;
using System.Text.Json;

namespace Roblox.Friends.Controllers;
[ApiController]
public class FriendsController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly UsersClient _users;
	private readonly IDistributedCache _cache;

	private readonly Roblox.AccountSettings.Client.PrivacyClient _privacy;

	private readonly StreamNotifier _stream;

	public FriendsController(AppDbContext db, AuthClient auth, UsersClient users, IDistributedCache cache, Roblox.AccountSettings.Client.PrivacyClient privacy, StreamNotifier stream)
	{
		_stream = stream;
		_privacy = privacy;
		_db = db;
		_auth = auth;
		_users = users;
		_cache = cache;
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	private static IActionResult Fail(int code, string message, int status = 400) => new ObjectResult(
		new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private async Task<long?> MeAsync()
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]); // check session
		return check?.UserId;
	}

	private async Task<bool> IsOnlineAsync(long userId)
	{
		try
		{
			var body = await _cache.GetStringAsync("presence:" + userId);
			if (body == null) return false;
			var root = JsonDocument.Parse(body).RootElement;
			DateTime At(string k) => root.TryGetProperty(k, out var v) && v.TryGetDateTime(out var d) ? d : DateTime.MinValue;
			// same windows as presence: 15s web heartbeat, 5 min studio
			return DateTime.UtcNow - At("lastOnline") < TimeSpan.FromSeconds(15) || DateTime.UtcNow - At("lastStudio") < TimeSpan.FromMinutes(5);
		}
		catch { return false; }
	}

	private async Task<object> ShapeUserAsync(long userId)
	{
		InternalUser? u = null;
		try { u = await _users.GetDetailedAsync(userId); } catch { }
		return new
		{
			isOnline = await IsOnlineAsync(userId),
			isDeleted = u == null,
			description = u?.Description ?? "",
			created = u?.Created ?? DateTime.MinValue,
			isBanned = u == null || u.IsBanned, // deleted accounts 404 on users
			id = userId,
			name = u?.Name ?? ("User" + userId),
			displayName = u?.DisplayName ?? u?.Name ?? ("User" + userId)
		};
	}

	private static int TakeLimit(int? limit) => limit switch { 10 or 25 or 50 or 100 => limit.Value, _ => 10 };

	private async Task<string> StatusWithAsync(long me, long other)
	{
		if (me == other) return "Friends";
		if (await _db.Friendships.AnyAsync(x => x.UserId == me && x.FriendId == other)) return "Friends";
		if (await _db.FriendRequests.AnyAsync(x => x.RequesterId == me && x.TargetId == other)) return "RequestSent";
		if (await _db.FriendRequests.AnyAsync(x => x.RequesterId == other && x.TargetId == me)) return "RequestReceived";
		return "NotFriends";
	}

	/// <summary>
	/// Get list of all friends for the specified user.
	/// </summary>
	/// <response code="400">
	/// 1: The target user is invalid or does not exist.
	/// </response>
	[HttpGet("/v1/users/{userId}/friends")]
	public async Task<IActionResult> GetFriends(long userId)
	{
		if (userId < 1) return Fail(1, "The target user is invalid or does not exist.");
		var ids = await _db.Friendships.Where(x => x.UserId == userId).Select(x => x.FriendId).ToListAsync();
		var list = new List<object>();
		foreach (var id in ids) list.Add(await ShapeUserAsync(id)); // hydrate users
		return Ok(new { data = list });
	}

	/// <summary>
	/// Get number of friends.
	/// </summary>
	[HttpGet("/v1/users/{userId}/friends/count")]
	public IActionResult GetFriendsCount(long userId) =>
		Ok(new { count = _db.Friendships.Count(x => x.UserId == userId) });

	[HttpGet("/v1/my/friends/count")]
	public async Task<IActionResult> GetMyFriendsCount()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		return Ok(new { count = _db.Friendships.Count(x => x.UserId == me) });
	}

	/// <summary>
	/// Gets a list of friend statuses of specified users against the specified user.
	/// </summary>
	[HttpGet("/v1/users/{userId}/friends/statuses")]
	public async Task<IActionResult> GetStatuses(long userId, [FromQuery] string userIds)
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		var list = new List<object>();
		foreach (var raw in (userIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
		{
			if (!long.TryParse(raw.Trim(), out var other) || other < 1) continue;
			list.Add(new { id = other, status = await StatusWithAsync(me.Value, other) });
		}
		return Ok(new { data = list });
	}

	/// <summary>
	/// Get all users that friend requests with targetUserId using exclusive start paging
	/// </summary>
	[HttpGet("/v1/my/friends/requests")]
	public async Task<IActionResult> GetRequests([FromQuery] string? sortOrder, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		var take = TakeLimit(limit);
		long after = 0;
		long.TryParse(cursor, out after);
		var desc = string.Equals(sortOrder, "Asc", StringComparison.OrdinalIgnoreCase) ? false : true;

		var q = _db.FriendRequests.Where(x => x.TargetId == me.Value);
		q = desc ? q.OrderByDescending(x => x.Id) : q.OrderBy(x => x.Id);
		var rows = await q.Where(x => desc ? x.Id < (after == 0 ? long.MaxValue : after) : x.Id > after)
			.Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();

		var list = new List<object>();
		foreach (var r in page)
		{
			var u = await ShapeUserAsync(r.RequesterId); // hydrate user
			list.Add(new
			{
				friendRequest = new { sentAt = r.Created, senderId = r.RequesterId },
				mutualFriendsList = new object[] { },
				user = u
			});
		}

		return Ok(new
		{
			previousPageCursor = after > 0 ? after.ToString() : null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data = list
		});
	}

	[HttpGet("/v1/user/friend-requests/count")]
	public async Task<IActionResult> GetRequestCount()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		return Ok(new { count = _db.FriendRequests.Count(x => x.TargetId == me) });
	}

	/// <summary>
	/// Send a friend request to target user
	/// </summary>
	[HttpPost("/v1/users/{targetUserId}/request-friendship")]
	public async Task<IActionResult> RequestFriendship(long targetUserId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var origin = await OriginAsync();
		if (targetUserId < 1 || targetUserId == me) return Fail(1, "The target user is invalid or does not exist.");

		InternalUser? target = null;
		try { target = await _users.GetByIdAsync(targetUserId); } catch { } // check user
		if (target == null) return Fail(1, "The target user is invalid or does not exist.");
		// they already asked: requesting back accepts (the in game "Accept" is Player:RequestFriendship)
		var incoming = await _db.FriendRequests.FirstOrDefaultAsync(x => x.RequesterId == targetUserId && x.TargetId == me);
		if (incoming != null)
		{
			await AcceptAsync(me.Value, incoming);
			return Ok(new { success = true });
		}
		if (await StatusWithAsync(me.Value, targetUserId) != "NotFriends")
			return Fail(5, "You are already friends or have a pending request.");
		if (await _privacy.BlockedAsync(me.Value, targetUserId)) return Fail(1, "The target user is invalid or does not exist."); // blocked either way

		_db.FriendRequests.Add(new FriendRequest
		{
			RequesterId = me.Value,
			TargetId = targetUserId,
			Created = DateTime.UtcNow,
			OriginSource = origin
		});
		await _db.SaveChangesAsync();
		InternalUser? self = null;
		try { self = await _users.GetByIdAsync(me.Value); } catch { }
		await _stream.RequestReceivedAsync(targetUserId, me.Value, self?.Name ?? "", (string.IsNullOrEmpty(self?.DisplayName) ? self?.Name ?? "" : self.DisplayName));
		return Ok(new { success = true });
	}

	[HttpPost("/v1/users/{requesterUserId}/accept-friend-request")]
	public async Task<IActionResult> AcceptRequest(long requesterUserId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		var req = await _db.FriendRequests.FirstOrDefaultAsync(x => x.RequesterId == requesterUserId && x.TargetId == me);
		if (req == null) return Fail(0, "No pending friend request.");
		await AcceptAsync(me.Value, req);
		return Ok(new { success = true });
	}

	private async Task AcceptAsync(long me, FriendRequest req)
	{
		var requesterUserId = req.RequesterId;
		_db.FriendRequests.Remove(req);
		var now = DateTime.UtcNow;
		if (!await _db.Friendships.AnyAsync(x => x.UserId == me && x.FriendId == requesterUserId))
		{
			_db.Friendships.Add(new Friendship { UserId = me, FriendId = requesterUserId, Created = now });
			_db.Friendships.Add(new Friendship { UserId = requesterUserId, FriendId = me, Created = now });
		}
		await _db.SaveChangesAsync();
		InternalUser? self = null;
		try { self = await _users.GetByIdAsync(me); } catch { }
		await _stream.AcceptedAsync(requesterUserId, me, self?.Name ?? "", (string.IsNullOrEmpty(self?.DisplayName) ? self?.Name ?? "" : self.DisplayName));
	}

	// the site posts json, the game client posts whatever (or nothing), a missing origin is fine
	private async Task<string?> OriginAsync()
	{
		try
		{
			if (Request.HasFormContentType) return (await Request.ReadFormAsync())["friendshipOriginSourceType"].FirstOrDefault();
			using var reader = new StreamReader(Request.Body);
			var text = await reader.ReadToEndAsync();
			if (string.IsNullOrWhiteSpace(text)) return null;
			using var doc = System.Text.Json.JsonDocument.Parse(text);
			if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
			if (!doc.RootElement.TryGetProperty("friendshipOriginSourceType", out var v)) return null;
			return v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : v.ToString();
		}
		catch { return null; }
	}

	[HttpPost("/v1/users/{requesterUserId}/decline-friend-request")]
	public async Task<IActionResult> DeclineRequest(long requesterUserId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		var req = await _db.FriendRequests.FirstOrDefaultAsync(x => x.RequesterId == requesterUserId && x.TargetId == me);
		if (req != null) { _db.FriendRequests.Remove(req); await _db.SaveChangesAsync(); }
		await _stream.RevokeRequestAsync(me.Value, requesterUserId);
		return Ok(new { success = true });
	}

	[HttpPost("/v1/user/friend-requests/decline-all")]
	public async Task<IActionResult> DeclineAll()
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		var rows = await _db.FriendRequests.Where(x => x.TargetId == me).ToListAsync();
		_db.FriendRequests.RemoveRange(rows);
		await _db.SaveChangesAsync();
		foreach (var r in rows) await _stream.RevokeRequestAsync(me.Value, r.RequesterId);
		return Ok(new { });
	}

	[HttpPost("/v1/users/{targetUserId}/unfriend")]
	public async Task<IActionResult> Unfriend(long targetUserId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		var rows = await _db.Friendships
			.Where(x => (x.UserId == me && x.FriendId == targetUserId) || (x.UserId == targetUserId && x.FriendId == me))
			.ToListAsync();
		_db.Friendships.RemoveRange(rows);
		// the game client declines and cancels requests through here too (Player:RevokeFriendship)
		var pending = await _db.FriendRequests
			.Where(x => (x.RequesterId == me && x.TargetId == targetUserId) || (x.RequesterId == targetUserId && x.TargetId == me))
			.ToListAsync();
		_db.FriendRequests.RemoveRange(pending);
		await _db.SaveChangesAsync();
		foreach (var p in pending) await _stream.RevokeRequestAsync(p.TargetId, p.RequesterId);
		return Ok(new { success = true });
	}

	[HttpPost("/v1/users/{targetUserId}/follow")]
	public async Task<IActionResult> Follow(long targetUserId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (targetUserId < 1 || targetUserId == me) return Fail(1, "The target user is invalid.");

		if (!await _db.Follows.AnyAsync(x => x.FollowerId == me && x.FolloweeId == targetUserId))
		{
			_db.Follows.Add(new Follow { FollowerId = me.Value, FolloweeId = targetUserId, Created = DateTime.UtcNow });
			await _db.SaveChangesAsync();
		}
		return Ok(new { success = true });
	}

	[HttpPost("/v1/users/{targetUserId}/unfollow")]
	public async Task<IActionResult> Unfollow(long targetUserId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		var rows = await _db.Follows.Where(x => x.FollowerId == me && x.FolloweeId == targetUserId).ToListAsync();
		_db.Follows.RemoveRange(rows);
		await _db.SaveChangesAsync();
		return Ok(new { success = true });
	}

	[HttpGet("/v1/users/{targetUserId}/followers")]
	public async Task<IActionResult> GetFollowers(long targetUserId)
	{
		var ids = await _db.Follows.Where(x => x.FolloweeId == targetUserId).Select(x => x.FollowerId).ToListAsync();
		var list = new List<object>();
		foreach (var id in ids) list.Add(await ShapeUserAsync(id)); // hydrate users
		return Ok(new { data = list });
	}

	[HttpGet("/v1/users/{targetUserId}/followers/count")]
	public IActionResult GetFollowerCount(long targetUserId) =>
		Ok(new { count = (long)_db.Follows.Count(x => x.FolloweeId == targetUserId) });

	[HttpGet("/v1/users/{targetUserId}/followings")]
	public async Task<IActionResult> GetFollowings(long targetUserId)
	{
		var ids = await _db.Follows.Where(x => x.FollowerId == targetUserId).Select(x => x.FolloweeId).ToListAsync();
		var list = new List<object>();
		foreach (var id in ids) list.Add(await ShapeUserAsync(id)); // hydrate users
		return Ok(new { data = list });
	}

	[HttpGet("/v1/users/{targetUserId}/followings/count")]
	public IActionResult GetFollowingCount(long targetUserId) =>
		Ok(new { count = (long)_db.Follows.Count(x => x.FollowerId == targetUserId) });

	[HttpGet("/v1/user/following-exists")]
	public async Task<IActionResult> FollowingExists([FromQuery] long userId, [FromQuery] long followerUserId)
	{
		var exists = await _db.Follows.AnyAsync(x => x.FollowerId == followerUserId && x.FolloweeId == userId);
		return Ok(new { isFollowing = exists, userId = userId });
	}

	[HttpGet("/v1/users/{userId}/friends/online")]
	public async Task<IActionResult> GetOnlineFriends(long userId)
	{
		var ids = await _db.Friendships.Where(x => x.UserId == userId).Select(x => x.FriendId).ToListAsync();
		var list = new List<object>();
		foreach (var id in ids)
		{
			if (!await IsOnlineAsync(id)) continue;
			list.Add(new { id });
		}
		return Ok(new { data = list });
	}

	[HttpGet("/v1/metadata")]
	public IActionResult Metadata() => Ok(new { });

	[HttpGet("/v1/recommended-users")]
	public IActionResult Recommended() => Ok(new { recommendedUsers = new object[] { } });

	[HttpPost("/v1/contacts/match")]
	public IActionResult MatchContacts([FromBody] object? request) => Ok(new { matchedContacts = new object[] { } });

	[HttpPost("/v1/contacts/update")]
	public IActionResult UpdateContacts([FromBody] object? request) => Ok(new { });

	[HttpGet("/v1/friends/verified/nearby/health")]
	public IActionResult NearbyHealth() => Ok(new { success = true });

	[HttpPost("/v1/friends/verified/nearby/session")]
	public async Task<IActionResult> NearbySession()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		return Ok(new { code = Guid.NewGuid().ToString("N"), expires = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds() });
	}

	[HttpGet("/v1/friends/verified/nearby/code/{code}")]
	public IActionResult NearbyCode(string code) => Ok(new { userId = (long)0, username = "", friendshipStatus = "NoFriendship" });

	[HttpPost("/v1/friends/verified/nearby/{code}/redeem")]
	public async Task<IActionResult> NearbyRedeem(string code)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		return Ok(new { userId = (long)0, username = "" });
	}

	[HttpPost("/v1/friends/verified/qr/session")]
	public async Task<IActionResult> QrSession()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		return Ok(new { code = Guid.NewGuid().ToString("N"), expires = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds() });
	}

	[HttpPost("/v1/friends/verified/qr/{code}/redeem")]
	public async Task<IActionResult> QrRedeem(string code)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		return Ok(new { userId = (long)0, username = "" });
	}

	public class FriendshipOrigin
	{
		public string? friendshipOriginSourceType { get; set; }
	}
}
