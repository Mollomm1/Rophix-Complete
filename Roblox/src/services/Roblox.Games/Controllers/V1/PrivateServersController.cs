using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Games.Database;
using Roblox.Users.Client;

namespace Roblox.Games.Controllers;

/// <summary>
/// Private servers (vip-servers in the 2021 games api). Paid ones are monthly subscriptions renewed when they're read.
/// </summary>
[ApiController]
public class PrivateServersController : ControllerBase
{
	private const int MaxPaidPerGame = 100;
	private const int MaxMembers = 50;
	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly UsersClient _users;
	private readonly GameAccess _access;

	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public PrivateServersController(AppDbContext db, AuthClient auth, UsersClient users, GameAccess access, Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_filter = filter;
		_db = db;
		_auth = auth;
		_users = users;
		_access = access;
	}

	private static IActionResult Err(int status, int code, string message) => new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };
	private static IActionResult Denied() => Err(401, 0, "Authorization has been denied for this request.");
	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;
	private static string Stamp(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

	// 2021 link codes were long digit strings
	private static string NewJoinCode()
	{
		var b = RandomNumberGenerator.GetBytes(32);
		return string.Concat(b.Select(x => (x % 10).ToString()));
	}

	private static bool Expired(Database.Models.PrivateServer s) => s.Price > 0 && s.ExpiresAt != null && s.ExpiresAt <= DateTime.UtcNow;

	private async Task<object> UserAsync(long id)
	{
		InternalUser? u = null;
		try { u = await _users.GetByIdAsync(id); } catch { }
		return new { id, name = u?.Name ?? "", displayName = string.IsNullOrEmpty(u?.DisplayName) ? u?.Name ?? "" : u.DisplayName };
	}

	// VipServerResponse
	private async Task<object> ServerAsync(Database.Models.PrivateServer s, Database.Models.Universe u)
	{
		var place = await _db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == u.RootPlaceId);
		var members = await _db.PrivateServerMembers.AsNoTracking().Where(m => m.ServerId == s.Id).Select(m => m.UserId).ToListAsync();
		var users = new List<object>();
		foreach (var m in members) users.Add(await UserAsync(m));
		return new
		{
			id = s.Id, name = s.Name,
			game = new { id = u.Id, name = u.Name, rootPlace = new { id = u.RootPlaceId, name = place?.Name ?? u.Name } },
			joinCode = s.JoinCode, active = s.IsActive,
			subscription = new
			{
				active = s.SubscriptionActive, expired = Expired(s) || (s.Price > 0 && s.CancelReason != 0),
				expirationDate = s.ExpiresAt == null ? null : Stamp(s.ExpiresAt.Value), price = s.Price,
				canRenew = s.Price > 0 && !s.SubscriptionActive && GameAccess.ServersAllowed(u) && u.PrivateServerPrice == s.Price,
				hasInsufficientFunds = s.CancelReason == 2
			},
			permissions = new { clanAllowed = false, enemyClanId = (long?)null, friendsAllowed = s.FriendsAllowed, users },
			owner = await UserAsync(s.OwnerId), cancelReason = s.CancelReason, maxPlayers = place?.MaxPlayers ?? 10
		};
	}

	private async Task<(Database.Models.PrivateServer? s, Database.Models.Universe? u, long me, IActionResult? err)> OwnedAsync(long id)
	{
		var me = await MeAsync();
		if (me == null) return (null, null, 0, Denied());
		var s = await _db.PrivateServers.FirstOrDefaultAsync(x => x.Id == id);
		if (s == null) return (null, null, 0, Err(404, 1, "That private server does not exist."));
		if (s.OwnerId != me) return (null, null, 0, Err(403, 2, "You are not the owner of this private server."));
		await _access.RenewAsync(s);
		var u = await _db.Universes.FirstAsync(x => x.Id == s.UniverseId);
		return (s, u, me.Value, null);
	}

	public class CreateBody { public string? name { get; set; } public long expectedPrice { get; set; } }

	/// <summary>
	/// Creates (buys) a private server.
	/// </summary>
	[HttpPost("/v1/games/vip-servers/{universeId:long}")]
	public async Task<IActionResult> Create(long universeId, [FromBody] CreateBody b)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var u = await _db.Universes.FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null) return Err(404, 1, "The universe does not exist.");
		if (!GameAccess.ServersAllowed(u)) return Err(403, 3, "The creator of this game has disabled private servers for this game.");
		if (await _access.PlayabilityAsync(u, me) != "Playable") return Err(403, 4, "You can't play this game.");
		var name = (b.name ?? "").Trim();
		if (name.Length == 0 || name.Length > 50) return Err(400, 5, "The name of the private server is either empty or too long.");
		if (await _filter.CheckNameAsync(name, me.Value, 5) is { } badName) return badName;
		if (b.expectedPrice != u.PrivateServerPrice) return Err(400, 6, "The price for this private server has changed. Please refresh the page and try again.");
		var price = u.PrivateServerPrice;
		var mine = _db.PrivateServers.Where(x => x.UniverseId == universeId && x.OwnerId == me);
		if (price == 0 && await mine.AnyAsync(x => x.Price == 0)) return Err(400, 7, "You can not have more free private servers on this game.");
		if (await mine.CountAsync() >= MaxPaidPerGame) return Err(400, 8, "You have created the maximum number of private servers for this game.");
		if (price > 0)
		{
			var (ok, reason, _) = await _access.ChargeAsync(me.Value, price, u, u.RootPlaceId, u.Name, "PrivateServer");
			if (!ok) return Err(400, reason == "InsufficientFunds" ? 9 : 10, reason == "InsufficientFunds" ? "You don't have enough Rophux to buy this private server." : "We are having a problem completing your purchase. Please try again in a few minutes.");
		}
		var now = DateTime.UtcNow;
		var s = new Database.Models.PrivateServer
		{
			UniverseId = universeId, OwnerId = me.Value, Name = name, JoinCode = NewJoinCode(), IsActive = true,
			SubscriptionActive = price > 0, Price = price, ExpiresAt = price > 0 ? now + GameAccess.Period : null, Created = now, Updated = now
		};
		_db.PrivateServers.Add(s);
		await _db.SaveChangesAsync();
		var place = await _db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == u.RootPlaceId);
		// GameServerResponse
		return Ok(new
		{
			id = (string?)null, maxPlayers = place?.MaxPlayers ?? 10, playing = 0, playerTokens = Array.Empty<string>(), players = Array.Empty<object>(),
			fps = 0, ping = 0, name = s.Name, vipServerId = s.Id, accessCode = s.JoinCode
		});
	}

	/// <summary>
	/// Private servers you can see for a game: yours, ones you're invited to, and your friends' that allow friends.
	/// </summary>
	[HttpGet("/v1/games/{placeId:long}/private-servers")]
	public async Task<IActionResult> ForGame(long placeId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var place = await _db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == placeId);
		if (place == null) return Err(404, 1, "The place does not exist.");
		var u = await _db.Universes.AsNoTracking().FirstAsync(x => x.Id == place.UniverseId);
		var invited = _db.PrivateServerMembers.Where(m => m.UserId == me).Select(m => m.ServerId);
		var rows = await _db.PrivateServers.Where(s => s.UniverseId == u.Id && (s.OwnerId == me || invited.Contains(s.Id) || s.FriendsAllowed))
			.OrderByDescending(s => s.OwnerId == me).ThenByDescending(s => s.Id).ToListAsync();
		var data = new List<object>();
		HashSet<long>? friends = null;
		foreach (var s in rows)
		{
			if (s.OwnerId != me && !await _db.PrivateServerMembers.AnyAsync(m => m.ServerId == s.Id && m.UserId == me))
			{
				// friends allowed: only the owner's friends
				if (friends == null)
				{
					var (st, doc) = await _access.CallAsync("friends", HttpMethod.Get, "/i1/users/" + me + "/friends");
					using var _d = doc;
					friends = st == 200 && doc != null ? doc.RootElement.GetProperty("friendIds").EnumerateArray().Select(x => x.GetInt64()).ToHashSet() : new HashSet<long>();
				}
				if (!friends.Contains(s.OwnerId)) continue;
			}
			await _access.RenewAsync(s);
			if (s.OwnerId != me && !s.IsActive) continue; // others only see running ones
			// live game for this private server, join-game still checks who may enter so everyone listed gets the code
			var live = await _db.Servers.AsNoTracking().Where(x => x.PrivateServerId == s.Id && x.Status == "Running").OrderByDescending(x => x.Playing).FirstOrDefaultAsync();
			var ids = live == null ? new List<long>() : live.PlayerIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToList();
			data.Add(new
			{
				maxPlayers = place.MaxPlayers, playing = live?.Playing ?? 0, playerIds = ids, playerTokens = ids.Select(x => x.ToString()), players = Array.Empty<object>(), name = s.Name, vipServerId = s.Id,
				accessCode = s.JoinCode, owner = await UserAsync(s.OwnerId), active = s.IsActive, isOwner = s.OwnerId == me,
				subscriptionActive = s.SubscriptionActive, expirationDate = s.ExpiresAt == null ? null : Stamp(s.ExpiresAt.Value), price = s.Price,
				cancelReason = s.CancelReason, canRenew = s.OwnerId == me && s.Price > 0 && !s.SubscriptionActive && GameAccess.ServersAllowed(u) && u.PrivateServerPrice == s.Price
			});
		}
		return Ok(new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data, gameAllowsPrivateServers = GameAccess.ServersAllowed(u), price = u.PrivateServerPrice });
	}

	/// <summary>
	/// Gets a private server (owner only).
	/// </summary>
	[HttpGet("/v1/vip-servers/{id:long}")]
	public async Task<IActionResult> Get(long id)
	{
		var (s, u, _, err) = await OwnedAsync(id);
		if (err != null) return err;
		return Ok(await ServerAsync(s!, u!));
	}

	public class UpdateBody { public string? name { get; set; } public bool? newJoinCode { get; set; } public bool? active { get; set; } }

	/// <summary>
	/// Renames, makes a new join link, or switches a private server on/off.
	/// </summary>
	[HttpPatch("/v1/vip-servers/{id:long}")]
	public async Task<IActionResult> Update(long id, [FromBody] UpdateBody b)
	{
		var (s, u, _, err) = await OwnedAsync(id);
		if (err != null) return err;
		if (s!.CancelReason != 0 || Expired(s)) return Err(400, 3, "You may not configure a cancelled private server. Please renew your subscription before configuring.");
		if (b.name != null)
		{
			var n = b.name.Trim();
			if (n.Length == 0 || n.Length > 50) return Err(400, 5, "The name of the private server is either empty or too long.");
			if (n != s.Name && await _filter.CheckNameAsync(n, s.OwnerId, 5) is { } badName) return badName;
			s.Name = n;
		}
		if (b.newJoinCode == true) s.JoinCode = NewJoinCode();
		var turnedOff = b.active == false && s.IsActive;
		if (b.active != null) s.IsActive = b.active.Value;
		s.Updated = DateTime.UtcNow;
		if (turnedOff) await ShutdownInstancesAsync(s.Id); // switching it off closes the running server like 2021
		await _db.SaveChangesAsync();
		return Ok(await ServerAsync(s, u!));
	}

	private async Task<int> ShutdownInstancesAsync(long privateServerId)
	{
		var pool = HttpContext.RequestServices.GetRequiredService<GameServerPool>();
		var live = await _db.Servers.Where(x => x.PrivateServerId == privateServerId && x.Status != "Closed").ToListAsync();
		await Task.WhenAll(live.Select(x => pool.ShutdownAsync(x)));
		return live.Count;
	}

	/// <summary>
	/// Shuts down the private server's running instance (owner), the server stays active for new joins.
	/// </summary>
	[HttpPost("/v1/vip-servers/{id:long}/shutdown")]
	public async Task<IActionResult> Shutdown(long id)
	{
		var (s, _, _, err) = await OwnedAsync(id);
		if (err != null) return err;
		var n = await ShutdownInstancesAsync(s!.Id);
		await _db.SaveChangesAsync();
		return Ok(new { shutdownCount = n });
	}

	public class PermissionsBody
	{
		public bool? clanAllowed { get; set; }
		public long? enemyClanId { get; set; }
		public bool? friendsAllowed { get; set; }
		public long[]? usersToAdd { get; set; }
		public long[]? usersToRemove { get; set; }
	}

	/// <summary>
	/// Who can join: friends allowed and the invite list.
	/// </summary>
	[HttpPatch("/v1/vip-servers/{id:long}/permissions")]
	public async Task<IActionResult> Permissions(long id, [FromBody] PermissionsBody b)
	{
		var (s, u, me, err) = await OwnedAsync(id);
		if (err != null) return err;
		if (!s!.IsActive) return Err(400, 4, "You may only add or remove players when your private server is active.");
		if (b.friendsAllowed != null) s.FriendsAllowed = b.friendsAllowed.Value;
		foreach (var r in b.usersToRemove ?? Array.Empty<long>())
			_db.PrivateServerMembers.RemoveRange(_db.PrivateServerMembers.Where(m => m.ServerId == s.Id && m.UserId == r));
		await _db.SaveChangesAsync();
		var have = await _db.PrivateServerMembers.Where(m => m.ServerId == s.Id).Select(m => m.UserId).ToListAsync();
		foreach (var a in (b.usersToAdd ?? Array.Empty<long>()).Distinct())
		{
			if (a == me || have.Contains(a)) continue;
			if (have.Count >= MaxMembers) return Err(400, 6, "You cannot add so many players to the private server's invite list.");
			InternalUser? target = null;
			try { target = await _users.GetByIdAsync(a); } catch { }
			if (target == null) return Err(400, 7, "You may only add or remove valid players to your private server's invite list.");
			_db.PrivateServerMembers.Add(new Database.Models.PrivateServerMember { ServerId = s.Id, UserId = a });
			have.Add(a);
		}
		s.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		var users = new List<object>();
		foreach (var m in have) users.Add(await UserAsync(m));
		return Ok(new { clanAllowed = false, enemyClanId = (long?)null, friendsAllowed = s.FriendsAllowed, users });
	}

	public class SubscriptionBody { public bool? active { get; set; } public long? price { get; set; } }

	/// <summary>
	/// Cancels future payments, or renews (charges now if the server already expired).
	/// </summary>
	[HttpPatch("/v1/vip-servers/{id:long}/subscription")]
	public async Task<IActionResult> Subscription(long id, [FromBody] SubscriptionBody b)
	{
		var (s, u, me, err) = await OwnedAsync(id);
		if (err != null) return err;
		if (s!.Price == 0) return Err(400, 8, "You cannot change the subscription status of a free private server.");
		if (b.active == false)
		{
			s.SubscriptionActive = false;
		}
		else if (b.active == true)
		{
			if (!GameAccess.ServersAllowed(u!)) return Err(403, 3, "The creator of this game has disabled private servers for this game.");
			if (b.price != null && b.price != u.PrivateServerPrice) return Err(400, 9, "The price for renewing this private server has changed. Please refresh the page and try again.");
			if (s.SubscriptionActive && s.CancelReason == 0 && !Expired(s)) return Err(400, 10, "The subscription to this private server is already active. There is no need to renew.");
			var lapsed = Expired(s) || s.CancelReason != 0;
			if (lapsed)
			{
				// renew now at the current price
				var (ok, reason, _) = await _access.ChargeAsync(me, u.PrivateServerPrice, u, u.RootPlaceId, u.Name, "PrivateServer");
				if (!ok) return Err(400, 11, reason == "InsufficientFunds" ? "You don't have enough Rophux to renew this private server." : "We are having a problem completing your purchase. Please try again in a few minutes.");
				s.Price = u.PrivateServerPrice;
				s.ExpiresAt = DateTime.UtcNow + GameAccess.Period;
				s.IsActive = true;
				s.CancelReason = 0;
			}
			else if (s.Price != u.PrivateServerPrice)
				return Err(400, 12, "The price for this private server has been changed by the developer, you may renew your subscription after the private server expires.");
			s.SubscriptionActive = true;
		}
		s.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new
		{
			active = s.SubscriptionActive, expired = Expired(s), expirationDate = s.ExpiresAt == null ? null : Stamp(s.ExpiresAt.Value), price = s.Price,
			canRenew = !s.SubscriptionActive && GameAccess.ServersAllowed(u!) && u.PrivateServerPrice == s.Price, hasInsufficientFunds = s.CancelReason == 2
		});
	}

	/// <summary>
	/// Can a user be invited to private servers.
	/// </summary>
	[HttpGet("/v1/vip-server/can-invite/{userId:long}")]
	public async Task<IActionResult> CanInvite(long userId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		InternalUser? target = null;
		try { target = await _users.GetByIdAsync(userId); } catch { }
		return Ok(new { canInvite = target != null && userId != me });
	}
}
