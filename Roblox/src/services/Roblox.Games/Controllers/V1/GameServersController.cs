using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Games.Database;
using Roblox.Users.Client;

namespace Roblox.Games.Controllers;

/// <summary>
/// Playing games: matchmaking (assetgame PlaceLauncher.ashx, gamejoin.roblox.com), the signed join script (Join.ashx),
/// rcc game server heartbeats (gameinstances.api / games.api), game-start-info and the server list.
/// Game servers are RCC jobs the arbiter starts, one per server.
/// </summary>
[ApiController]
public class GameServersController : ControllerBase
{
	// 2021 PlaceLauncher status codes
	private const int Waiting = 0, Loading = 1, Joining = 2, Error = 4, GameFull = 6, Unauthorized = 12;
	private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(90);

	// what place/job each user was last handed a join script for; the game server reads this from
	// /game/players/{id}/ and compares to its own place ("Place ID verification") before spawning
	private record JoinIntent(long PlaceId, Guid JobId, string Membership, long AccountAge, DateTime Expires);
	private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, JoinIntent> Intents = new();
	// duplicate login eviction: the evicted device can reconnect to that server for a minute and take the session
	// back (the other device gets evicted instead). moderation evictions never get one
	private record Reclaim(Guid JobId, long PlaceId, long AccountAge, DateTime Until);
	private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, Reclaim> Reclaims = new();
	private static readonly TimeSpan ReclaimWindow = TimeSpan.FromMinutes(1);

	private static Reclaim? ActiveReclaim(long userId, Guid? jobId = null) =>
		Reclaims.TryGetValue(userId, out var r) && r.Until > DateTime.UtcNow && (jobId == null || r.JobId == jobId) ? r : null;

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly UsersClient _users;
	private readonly GameAccess _access;
	private readonly GameServerPool _pool;
	private readonly JoinSigner _signer;
	private readonly IConfiguration _config;
	private readonly ILogger<GameServersController> _log;
	private readonly GamePresence _presence;

	private readonly Roblox.ServiceDiscovery.IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;

	private readonly AnticheatFlag _anticheat;

	public GameServersController(AppDbContext db, AuthClient auth, UsersClient users, GameAccess access, GameServerPool pool, JoinSigner signer, IConfiguration config, ILogger<GameServersController> log, GamePresence presence,
		Roblox.ServiceDiscovery.IServiceResolver resolver, IHttpClientFactory http, AnticheatFlag anticheat)
	{
		_anticheat = anticheat;
		_resolver = resolver;
		_http = http;
		_presence = presence;
		_config = config;
		_log = log;
		_db = db;
		_auth = auth;
		_users = users;
		_access = access;
		_pool = pool;
		_signer = signer;
	}

	private const string NoLauncherMessage = "Start Rophix from rophix.lol to play: press Play on the game's page.";

	// FFlagLauncherAnticheatRequired: the windows client only gets in while its launcher is heartbeating (studio, other
	// platforms and the server box itself are left alone, same as the enforcer)
	private async Task<bool> MissingLauncherAsync(long userId)
	{
		var ua = Request.Headers.UserAgent.ToString();
		if (!ua.Contains("WinInet", StringComparison.OrdinalIgnoreCase) || ua.Contains("Studio", StringComparison.OrdinalIgnoreCase) || FromThisMachine()) return false;
		if (!await _anticheat.RequiredAsync()) return false;
		if (AnticheatState.Fresh(userId, TimeSpan.FromSeconds(45))) return false;
		_log.LogInformation("join refused for user {U}: no launcher heartbeat", userId);
		return true;
	}

	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;

	private static IActionResult Launch(int status, string? message = null) =>
		new JsonResult(new { jobId = (string?)null, status, joinScriptUrl = (string?)null, authenticationUrl = (string?)null, authenticationTicket = (string?)null, message }, new JsonSerializerOptions());

	// studio's test join reads status as an int and chokes on null strings
	private static IActionResult TeamLaunch(int status, string message) =>
		new JsonResult(new { jobId = "", status, joinScriptUrl = "", authenticationUrl = "", authenticationTicket = "", message }, new JsonSerializerOptions());

	public class JoinBody
	{
		public long placeId { get; set; }
		public string? gameId { get; set; }
		public string? accessCode { get; set; }
		public string? linkCode { get; set; }
		public long? userIdToFollow { get; set; }
		public bool cloudEdit { get; set; } // PlaceLauncher request=CloudEdit (studio team create)
		public bool teamTest { get; set; } // /game/jointeamtest (studio team test)
	}

	/// <summary>
	/// Studio team test: joins (or starts) the team test game of a team create place, same reply as PlaceLauncher.
	/// </summary>
	[HttpGet("/game/jointeamtest")]
	[HttpPost("/game/jointeamtest")]
	public Task<IActionResult> JoinTeamTest([FromQuery] long placeId, [FromQuery] string? gameId, [FromQuery] string? jobId) =>
		JoinAsync(new JoinBody { placeId = placeId, gameId = gameId ?? jobId, teamTest = true });

	private async Task<(Database.Models.Universe? u, IActionResult? err)> TeamTestAccessAsync(long placeId)
	{
		var me = await MeAsync();
		if (me == null) return (null, Unauthorized());
		var p = await _db.Places.AsNoTracking().FirstOrDefaultAsync(x => x.Id == placeId);
		var u = p == null ? null : await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == p.UniverseId);
		if (u == null) return (null, NotFound());
		if (!await _access.CanEditAsync(me.Value, u)) return (null, StatusCode(403));
		return (u, null);
	}

	/// <summary>
	/// Shuts down one running server from the server list: the game's managers, or the owner of the private server it belongs to.
	/// </summary>
	[HttpPost("/v1/games/servers/{jobId:guid}/shutdown")]
	public async Task<IActionResult> ShutdownServer(Guid jobId)
	{
		var me = await MeAsync();
		if (me == null) return new ObjectResult(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } }) { StatusCode = 401 };
		var s = await _db.Servers.FirstOrDefaultAsync(x => x.Id == jobId && x.Status != "Closed");
		if (s == null) return NotFound(new { errors = new[] { new { code = 1, message = "The server does not exist or already shut down." } } });
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == s.UniverseId);
		var ok = u != null && await _access.CanManageAsync(me.Value, u);
		if (!ok && s.PrivateServerId > 0) ok = await _db.PrivateServers.AnyAsync(p => p.Id == s.PrivateServerId && p.OwnerId == me);
		if (!ok) return new ObjectResult(new { errors = new[] { new { code = 2, message = "You don't have permission to shut down this server." } } }) { StatusCode = 403 };
		await _pool.ShutdownAsync(s);
		await _db.SaveChangesAsync();
		_log.LogInformation("user {User} shut down server {Id}", me, s.Id);
		return Ok(new { });
	}

	public class KickBody { public string? message { get; set; } }

	/// <summary>
	/// Kicks a user out of every server they're in (moderation: a punished account's game session ends like 2021, the duplicate login message).
	/// </summary>
	[HttpPost("/i1/users/{userId:long}/kick")]
	public async Task<IActionResult> KickUser(long userId, [FromBody] KickBody? b)
	{
		var key = _config["Internal:AccessKey"] ?? "";
		if (string.IsNullOrEmpty(key) || Request.Headers["X-Internal-Key"].ToString() != key) return StatusCode(403);
		Reclaims.TryRemove(userId, out _); // punished accounts can't reconnect their way back in
		Intents.TryRemove(userId, out _);
		var csv = "," + userId + ",";
		var servers = await _db.Servers.Where(s => s.Status == "Running" && ("," + s.PlayerIds + ",").Contains(csv)).ToListAsync();
		var msg = string.IsNullOrWhiteSpace(b?.message) ? GameServerPool.DuplicateMessage : b!.message!;
		var kicked = 0;
		foreach (var s in servers)
			if (string.IsNullOrWhiteSpace(b?.message) ? await _pool.EvictAsync(s.Id, userId) || await _pool.KickAsync(s.Id, userId, msg) : await _pool.KickAsync(s.Id, userId, msg)) kicked++;
		return Ok(new { servers = servers.Count, kicked });
	}

	/// <summary>
	/// Running team test games of a place (studio polls this before joining).
	/// </summary>
	[HttpGet("/teamtest/{placeId:long}/runninggames")]
	public async Task<IActionResult> TeamTestGames(long placeId)
	{
		var (u, err) = await TeamTestAccessAsync(placeId);
		if (err != null) return err;
		var rows = await _db.Servers.AsNoTracking()
			.Where(s => s.PlaceId == placeId && s.PrivateServerId == Database.Models.GameServer.TeamTest && s.Status == "Running").ToListAsync();
		var games = new List<object>();
		foreach (var s in rows)
		{
			var players = new List<object>();
			foreach (var id in s.PlayerIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse))
			{
				var pu = await _users.GetByIdAsync(id);
				players.Add(new { Id = id, Username = pu?.Name ?? "", Thumbnail = new { AssetId = 0, AssetHash = (string?)null, AssetTypeId = 0, Url = "https://thumbnails.rophix.lol/v1/users/avatar-headshot?userIds=" + id + "&size=48x48&format=Png", IsFinal = true } });
			}
			games.Add(new
			{
				Id = s.Id.ToString(), Capacity = s.MaxPlayers, Ping = s.Ping, Fps = s.Fps, ShowSlowGameMessage = false, Guid = s.Id.ToString(), PlaceId = s.PlaceId,
				CurrentPlayers = players, UserCanJoin = true, ShowShutdownButton = true, JoinScript = ""
			});
		}
		// studio's singleShotCheckTeamServerStatus does root.at("games") then game.at("Id"), a missing key is an
		// uncaught std::out_of_range on the http thread and kills studio. games has to be an array of objects
		return new JsonResult(new { games }, new JsonSerializerOptions());
	}

	/// <summary>
	/// Stops a place's team test game(s), all of them without a gameId.
	/// </summary>
	[HttpGet("/teamtest/{placeId:long}/stopgame")]
	[HttpPost("/teamtest/{placeId:long}/stopgame")]
	public async Task<IActionResult> StopTeamTest(long placeId, [FromQuery] string? gameId)
	{
		var (u, err) = await TeamTestAccessAsync(placeId);
		if (err != null) return err;
		var one = Guid.TryParse(gameId, out var g) ? g : (Guid?)null;
		var rows = await _db.Servers.Where(s => s.PlaceId == placeId && s.PrivateServerId == Database.Models.GameServer.TeamTest && s.Status != "Closed" && (one == null || s.Id == one)).ToListAsync();
		foreach (var s in rows) { await _pool.StopAsync(s.Id); s.Status = "Closed"; }
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// 2021 client matchmaking (RequestGame, RequestGameJob, RequestPrivateGame, RequestFollowUser).
	/// </summary>
	[HttpGet("/game/PlaceLauncher.ashx")]
	[HttpPost("/game/PlaceLauncher.ashx")]
	public Task<IActionResult> PlaceLauncher([FromQuery] string? request, [FromQuery] long placeId, [FromQuery] string? gameId,
		[FromQuery] string? accessCode, [FromQuery] string? linkCode, [FromQuery] long? userId) =>
		JoinAsync(new JoinBody
		{
			placeId = placeId,
			gameId = string.Equals(request, "RequestGameJob", StringComparison.OrdinalIgnoreCase) ? gameId : null,
			accessCode = accessCode, linkCode = linkCode,
			userIdToFollow = string.Equals(request, "RequestFollowUser", StringComparison.OrdinalIgnoreCase) ? userId : null,
			cloudEdit = string.Equals(request, "CloudEdit", StringComparison.OrdinalIgnoreCase)
		});

	/// <summary>
	/// Endpoint to join a game.
	/// </summary>
	[HttpPost("/v1/join-game")]
	[HttpPost("/v1/join-game-instance")]
	[HttpPost("/v1/join-private-game")]
	[HttpPost("/v1/play-with-user")]
	public Task<IActionResult> JoinGame([FromBody] JoinBody b) => JoinAsync(b);

	private async Task<IActionResult> JoinAsync(JoinBody b)
	{
		var me = await MeAsync();
		if (me == null) return Launch(Unauthorized, "You must be logged in to play.");
		if (!b.cloudEdit && !b.teamTest && await MissingLauncherAsync(me.Value)) return Launch(Error, NoLauncherMessage);
		var place = await _db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == b.placeId);
		if (place == null) return Launch(Error, "The place does not exist.");
		var u = await _db.Universes.AsNoTracking().FirstAsync(x => x.Id == place.UniverseId);
		long privateId = 0;
		if (b.cloudEdit || b.teamTest)
		{
			// studio team create: one shared edit session per place (team test: a test game next to it), private games included
			if (b.cloudEdit && !u.TeamCreateEnabled) return Launch(Error, "Team Create is turned off for this game.");
			if (!await _access.CanEditAsync(me.Value, u)) return b.teamTest ? TeamLaunch(Unauthorized, "You do not have permission to edit this place.") : Launch(Unauthorized, "You do not have permission to edit this place.");
			privateId = b.cloudEdit ? Database.Models.GameServer.CloudEdit : Database.Models.GameServer.TeamTest;
		}
		else
		{
			var playable = await _access.PlayabilityAsync(u, me);
			if (playable != "Playable") return Launch(Unauthorized, playable == "PurchaseRequired" ? "You need to buy access to this game." : "You don't have permission to join this game.");
		}

		// private server by access code (also what the configure page link carries)
		var code = b.cloudEdit || b.teamTest ? null : b.accessCode ?? b.linkCode;
		if (!string.IsNullOrEmpty(code))
		{
			var ps = await _db.PrivateServers.FirstOrDefaultAsync(s => s.UniverseId == u.Id && s.JoinCode == code);
			if (ps == null) return Launch(Error, "This private server link is invalid.");
			await _access.RenewAsync(ps);
			if (!ps.IsActive) return Launch(Error, "This private server is not active.");
			if (!await CanJoinPrivateAsync(ps, me.Value)) return Launch(Unauthorized, "You don't have permission to join this private server.");
			privateId = ps.Id;
		}

		var live = _db.Servers.Where(s => s.PlaceId == place.Id && s.Status != "Closed" && s.PrivateServerId == privateId);
		Database.Models.GameServer? server = null;
		if (!string.IsNullOrEmpty(b.gameId))
		{
			if (!Guid.TryParse(b.gameId, out var gid)) return Launch(Error, "The game you requested has ended.");
			server = await live.FirstOrDefaultAsync(s => s.Id == gid);
			if (server == null) return Launch(Error, "The game you requested has ended.");
			if (server.Status == "Running" && server.Playing >= server.MaxPlayers) return Launch(GameFull, "The game you requested is currently full.");
		}
		else if (b.userIdToFollow is > 0)
		{
			if (!await CanFollowAsync(me.Value, b.userIdToFollow.Value)) return Launch(Unauthorized, "You don't have permission to join this user.");
			var csv = "," + b.userIdToFollow + ",";
			server = await live.Where(s => s.Status == "Running" && ("," + s.PlayerIds + ",").Contains(csv)).FirstOrDefaultAsync();
			if (server == null) return Launch(Error, "That user is not in this game.");
		}
		else
		{
			// evicted in the last minute: rejoining from the site puts you back in that server (the other device gets evicted)
			var rc = ActiveReclaim(me.Value);
			if (rc != null && rc.PlaceId == place.Id)
				server = await live.FirstOrDefaultAsync(s => s.Id == rc.JobId && s.Status == "Running");
			// fullest running server with room, else one that's still starting, else start one
			server ??= await live.Where(s => s.Status == "Running" && s.Playing < s.MaxPlayers).OrderByDescending(s => s.Playing).FirstOrDefaultAsync()
				?? await live.Where(s => s.Status == "Starting").OrderBy(s => s.Created).FirstOrDefaultAsync();
			if (server == null)
			{
				server = await _pool.StartAsync(u, place, privateId);
				if (server == null) return Launch(Error, "No game servers are available right now, please try again later.");
			}
		}
		if (server.Status == "Starting")
		{
			// hold the request until the first heartbeat instead of answering "loading": the client's own retry gap
			// grows to 10-15s, so a server that came up right after a "loading" answer sat unused until the next poll.
			// studio's team test window gives up 10s after its first try, so it waits for the whole boot
			var id = server.Id;
			var until = DateTime.UtcNow + (b.teamTest ? TimeSpan.FromSeconds(45) : TimeSpan.FromSeconds(10));
			while (server.Status == "Starting" && DateTime.UtcNow < until && server.Created + StartTimeout > DateTime.UtcNow)
			{
				await Task.Delay(250, HttpContext.RequestAborted);
				server = await _db.Servers.AsNoTracking().FirstAsync(x => x.Id == id);
			}
			if (b.teamTest && server.Status != "Running") return TeamLaunch(Error, "The team test server failed to start, please try again.");
			if (server.Status == "Closed") return Launch(Error, "The game server failed to start, please try again.");
		}
		if (server.Status == "Starting")
			return server.Created + StartTimeout < DateTime.UtcNow ? Launch(Error, "The game server failed to start, please try again.") : Launch(Loading);

		var ticket = _signer.JoinTicket(me.Value, server.Id, place.Id);
		var url = "https://assetgame.rophix.lol/Game/Join.ashx?ticket=" + Uri.EscapeDataString(ticket);
		// 2021 GameJoinResponse also carries the join script inline (gamejoin), no extra fetch
		var inline = _config["GameServers:InlineJoinScript"] == "true" ? await JoinScriptAsync(me.Value, server.Id, place.Id) : null;
		if (b.cloudEdit || b.teamTest)
		{
			// studio's legacy PlaceLauncher path crashes on null strings; 2021m shape: join script as "settings",
			// ticket/message always strings (studio is already signed in, the ticket isn't redeemed)
			return new JsonResult(new
			{
				jobId = server.Id.ToString(), status = Joining, joinScriptUrl = url,
				authenticationUrl = "https://www.rophix.lol/Login/Negotiate.ashx", authenticationTicket = "studio",
				message = b.teamTest ? "Joining team test" : "Joining team create session", settings = inline ?? await JoinScriptAsync(me.Value, server.Id, place.Id)
			}, Relaxed);
		}
		return new JsonResult(new
		{
			jobId = server.Id.ToString(), status = Joining, joinScriptUrl = url,
			authenticationUrl = "https://www.rophix.lol/Login/Negotiate.ashx", authenticationTicket = (string?)null, message = (string?)null,
			joinScript = inline
		}, Relaxed);
	}

	private async Task<bool> CanJoinPrivateAsync(Database.Models.PrivateServer s, long me)
	{
		if (s.OwnerId == me || await _db.PrivateServerMembers.AnyAsync(m => m.ServerId == s.Id && m.UserId == me)) return true;
		if (!s.FriendsAllowed) return false;
		var (st, doc) = await _access.CallAsync("friends", HttpMethod.Get, "/i1/users/" + me + "/friends");
		using var _d = doc;
		return st == 200 && doc != null && doc.RootElement.GetProperty("friendIds").EnumerateArray().Any(x => x.GetInt64() == s.OwnerId);
	}

	// one game session per account like 2021: joining a game server ends the one on the other device (rcc EvictPlayer,
	// client shows its own duplicate login error). team create / team test sessions don't count, studio + playing was fine.
	// rcc's own DFFlagRCCKickDuplicatePlayersOnJoin is off, it drops the newcomer instead of the old session
	private async Task EvictElsewhereAsync(long userId, Guid joining)
	{
		var csv = "," + userId + ",";
		// the server being joined counts too: the old session there goes before the new client connects
		var others = await _db.Servers.Where(s => s.Status == "Running" && s.PrivateServerId >= 0
			&& ("," + s.PlayerIds + ",").Contains(csv)).ToListAsync();
		Reclaims.TryRemove(userId, out _); // a fresh join closes any older window
		foreach (var s in others)
		{
			if (await _pool.EvictAsync(s.Id, userId))
			{
				_log.LogInformation("evicted {User} from {Old}, joining {New}", userId, s.Id, joining);
				var age = Intents.TryGetValue(userId, out var old) ? old.AccountAge : 0;
				Reclaims[userId] = new Reclaim(s.Id, s.PlaceId, age, DateTime.UtcNow + ReclaimWindow);
			}
			var ids = s.PlayerIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(x => x != userId.ToString()).ToList();
			s.PlayerIds = string.Join(",", ids);
			s.Playing = Math.Max(0, s.Playing - 1);
		}
	}

	// games can be translated into these (studio list), other site languages play games in english
	private static readonly HashSet<string> UgcLocales = new() { "en_us", "es_es", "fr_fr", "de_de", "pt_br", "it_it", "ko_kr", "ja_jp", "zh_cn", "zh_tw", "ru_ru", "tr_tr", "id_id", "pl_pl", "th_th", "vi_vn" };

	// the followed user's "who can join me" (and blocks), same check presence uses to show the server. no answer = no
	private async Task<bool> CanFollowAsync(long me, long target)
	{
		if (me == target) return true;
		try
		{
			var svc = await _resolver.GetServiceAsync("accountsettings");
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(5);
			using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + "/i1/privacy/check?setting=followMe&actorUserId=" + me + "&targetUserId=" + target);
			req.Headers.Add("X-Internal-Key", _config["Internal:AccessKey"] ?? "");
			using var res = await client.SendAsync(req);
			if (!res.IsSuccessStatusCode) return false;
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			return doc.RootElement.GetProperty("allowed").GetBoolean();
		}
		catch (Exception e) { _log.LogWarning(e, "follow privacy check failed"); return false; }
	}

	// player's language for the join blob: account choice, else the RBXLocale cookie, else english
	private async Task<string> LocaleAsync(long userId)
	{
		string? loc = null;
		try
		{
			using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(800)); // never hold up a join
			var svc = await _resolver.GetServiceAsync("accountsettings");
			if (svc != null && svc.Endpoints.Any())
			{
				var ep = svc.PickEndpoint();
				using var client = _http.CreateClient();
				using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + "/i1/users/" + userId + "/locale");
				req.Headers.Add("X-Internal-Key", _config["Internal:AccessKey"] ?? "");
				using var res = await client.SendAsync(req, cts.Token);
				if (res.IsSuccessStatusCode)
				{
					using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cts.Token));
					if (doc.RootElement.TryGetProperty("locale", out var l) && l.ValueKind == JsonValueKind.String) loc = l.GetString();
				}
			}
		}
		catch { }
		loc ??= Request.Cookies["RBXLocale"];
		return string.IsNullOrEmpty(loc) || !System.Text.RegularExpressions.Regex.IsMatch(loc, "^[a-z]{2}_[a-z]{2}$") ? "en_us" : loc;
	}

	// the 2021 join script (JoinInformation); counts a visit
	// the visitor as the gateway saw it (apache appends the real one last); loopback or one of this machine's own addresses
	// (the hosts file points *.rophix.lol at the 100.64.0.1 alias here) means the client runs on the server box
	private bool FromThisMachine()
	{
		var raw = Request.Headers["X-Forwarded-For"].ToString() is { Length: > 0 } f ? f.Split(',')[^1].Trim() : HttpContext.Connection.RemoteIpAddress?.ToString() ?? "";
		if (!System.Net.IPAddress.TryParse(raw, out var ip)) return false;
		if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
		if (System.Net.IPAddress.IsLoopback(ip)) return true;
		return LocalAddresses.Value.Contains(ip);
	}

	private static readonly Lazy<HashSet<System.Net.IPAddress>> LocalAddresses = new(() =>
		System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
			.SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address).ToHashSet());

	private async Task<Dictionary<string, object?>?> JoinScriptAsync(long userId, Guid jobId, long placeId)
	{
		var server = await _db.Servers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == jobId && s.Status == "Running");
		var place = await _db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == placeId);
		var user = await _users.GetByIdAsync(userId);
		if (server == null || place == null || user == null) return null;
		var u = await _db.Universes.FirstAsync(x => x.Id == place.UniverseId);
		if (server.PrivateServerId is not (Database.Models.GameServer.CloudEdit or Database.Models.GameServer.TeamTest)) // editing/testing isn't a visit
		{
			await EvictElsewhereAsync(userId, jobId);
			u.Visits++;
			_db.Plays.Add(new Database.Models.GamePlay { UniverseId = u.Id, PlaceId = placeId, UserId = userId, Created = DateTime.UtcNow }); // recently played + discovery stats
			await _db.SaveChangesAsync();
		}
		var appearance = "https://avatar.rophix.lol/v1.1/avatar-fetch?userId=" + userId + "&placeId=" + placeId;
		var session = Guid.NewGuid().ToString();
		var age = Math.Clamp((int)(DateTime.UtcNow - user.Created).TotalDays, 0, 36500); // guard against epoch-0 created dates
		// the game server verifies this place against /game/players/{id}/ before letting the player spawn
		Intents[userId] = new JoinIntent(placeId, jobId, "None", age, DateTime.UtcNow.AddMinutes(5));
		var displayName = string.IsNullOrEmpty(user.DisplayName) ? user.Name : user.DisplayName;
		var ticket = _signer.ClientTicket(userId, user.Name, displayName, appearance, jobId, age, "None");
		var ts = DateTime.UtcNow.ToString("M/d/yyyy h:mm:ss tt", System.Globalization.CultureInfo.InvariantCulture);
		// players on the server machine itself go over loopback (the router has no nat loopback), everyone else gets the public address
		var address = FromThisMachine() ? "127.0.0.1" : server.Address;
		// 2021 SessionId is pipe-delimited and embeds the job id (not a bare guid)
		var sessionId = session + "|" + jobId + "|0|" + address + "|8|" + ts + "|0|null||null|null|null";
		var locale = await LocaleAsync(userId); // corescripts / in-game menu language
		var gameLocale = UgcLocales.Contains(locale) ? locale : "en_us";
		return new Dictionary<string, object?>
		{
			["ClientPort"] = 0, ["MachineAddress"] = address, ["ServerPort"] = server.Port,
			["ServerConnections"] = new[] { new { Address = address, Port = server.Port } },
			["PingUrl"] = "", ["PingInterval"] = 0, ["UserName"] = user.Name, ["DisplayName"] = user.DisplayName,
			["SeleniumTestMode"] = false, ["UserId"] = userId, ["RobloxLocale"] = locale, ["GameLocale"] = gameLocale,
			["SuperSafeChat"] = false, ["CharacterAppearance"] = appearance,
			["ClientTicket"] = ticket, ["NewClientTicket"] = ticket,
			["GameId"] = jobId.ToString(), ["PlaceId"] = placeId, ["MeasurementUrl"] = "", ["WaitingForCharacterGuid"] = Guid.NewGuid().ToString(),
			["BaseUrl"] = "https://www.rophix.lol", ["ChatStyle"] = "ClassicAndBubble", ["VendorId"] = 0, ["ScreenShotInfo"] = "", ["VideoInfo"] = "",
			["CreatorId"] = u.CreatorId, ["CreatorTypeEnum"] = u.CreatorType == "Group" ? "Group" : "User", ["MembershipType"] = "None",
			["AccountAge"] = age,
			["CookieStoreFirstTimePlayKey"] = "rbx_evt_ftp", ["CookieStoreFiveMinutePlayKey"] = "rbx_evt_fmp", ["CookieStoreEnabled"] = true,
			["IsRobloxPlace"] = false, ["GenerateTeleportJoin"] = false, ["IsUnknownOrUnder13"] = false, ["GameChatType"] = "AllUsers",
			["SessionId"] = sessionId, ["AnalyticsSessionId"] = sessionId, ["DataCenterId"] = 0, ["UniverseId"] = u.Id,
			["BrowserTrackerId"] = 0, ["UsePortraitMode"] = false, ["FollowUserId"] = 0,
			["characterAppearanceId"] = userId, ["CountryCode"] = "US", ["AlternateName"] = "", ["RandomSeed1"] = ""
		};
	}

	/// <summary>
	/// The signed join script for a join ticket from PlaceLauncher.
	/// </summary>
	[HttpGet("/Game/Join.ashx")]
	public async Task<IActionResult> Join([FromQuery] string? ticket)
	{
		var t = _signer.ReadJoinTicket(ticket);
		_log.LogInformation("join.ashx ticket {Ok} ua {Ua}", t != null, Request.Headers.UserAgent.ToString());
		if (t == null) return StatusCode(403, "Invalid join ticket");
		if (await MissingLauncherAsync(t.Value.userId)) return StatusCode(403, NoLauncherMessage);
		// the 2021 windows client fetches this over WinInet; only that one runs next to the player launcher's anticheat
		AnticheatState.JoinedFrom(t.Value.userId, Request.Headers.UserAgent.ToString() is var ua && ua.Contains("WinInet", StringComparison.OrdinalIgnoreCase) && !ua.Contains("Studio", StringComparison.OrdinalIgnoreCase) && !FromThisMachine());
		var script = await JoinScriptAsync(t.Value.userId, t.Value.jobId, t.Value.placeId);
		if (script == null) return StatusCode(410, "The game has ended");
		var json = JsonSerializer.Serialize(script, Relaxed);
		return Content(_signer.Sign(json, _config["GameServers:JoinSignature"] ?? "rbxsig2"), "text/plain");
	}

	private static readonly JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

	/// <summary>
	/// RCC game server heartbeat (both 2021 endpoints, same query + GameSessions body).
	/// Only servers we started are known, anything else is ignored.
	/// </summary>
	[HttpPost("/v2/CreateOrUpdate")]
	[HttpPost("/v2.0/Refresh")]
	public async Task<IActionResult> Heartbeat([FromQuery] string? gameId, [FromQuery] int? clientCount, [FromQuery] double? fps, [FromQuery] double? ping, [FromQuery] int? gameCapacity)
	{
		if (!FromRcc()) return StatusCode(403, new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
		if (!Guid.TryParse(gameId, out var id)) return Ok(new { });
		var s = await _db.Servers.FirstOrDefaultAsync(x => x.Id == id);
		if (s == null || s.Status == "Closed") return Ok(new { });
		var ids = new List<long>();
		try
		{
			using var doc = await JsonDocument.ParseAsync(Request.Body);
			if (doc.RootElement.TryGetProperty("GameSessions", out var gs) && gs.ValueKind == JsonValueKind.Array)
				foreach (var g in gs.EnumerateArray())
					foreach (var p in g.EnumerateObject())
						if (p.Name.Equals("UserId", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.Number) ids.Add(p.Value.GetInt64());
		}
		catch { } // empty or odd body, counts still come from the query
		var now = DateTime.UtcNow;
		s.Status = "Running";
		s.Playing = Math.Max(clientCount ?? ids.Count, 0);
		// no sessions in the body but people inside: keep who joined/left through register-game-presence
		if (ids.Count == 0 && s.Playing > 0) ids = Csv(s.PlayerIds);
		if (s.Playing == 0) ids.Clear();
		s.PlayerIds = string.Join(",", ids.Distinct());
		s.Fps = fps ?? 0;
		s.Ping = (int)Math.Round(ping ?? 0);
		if (gameCapacity is > 0) s.MaxPlayers = gameCapacity.Value;
		s.LastHeartbeat = now;
		s.EmptySince = s.Playing == 0 ? s.EmptySince ?? now : null;
		await _db.SaveChangesAsync();
		await PresenceAsync(s, ids.Distinct()); // keeps them in game, stops when the server does
		return Ok(new { });
	}

	// game server callbacks: rcc sends the registry AccessKey (Rcc:AccessKey) on every call
	private bool FromRcc()
	{
		var want = _config["Rcc:AccessKey"] ?? "";
		return want.Length >= 32 && Roblox.ServiceDiscovery.InternalTrust.Same(Request.Headers["accesskey"].ToString(), want);
	}

	private static List<long> Csv(string csv) =>
		csv.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(v => v > 0).ToList();

	// marks players in this server as in game, universe name is the lastLocation friends see
	private async Task PresenceAsync(Database.Models.GameServer s, IEnumerable<long> ids)
	{
		var list = ids.ToList();
		if (list.Count == 0) return;
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == s.UniverseId);
		await _presence.InGameAsync(list, s.PlaceId, u?.RootPlaceId ?? s.PlaceId, s.UniverseId, s.Id, u?.Name ?? "");
	}

	/// <summary>
	/// Avatar rules the game server applies when characters spawn.
	/// </summary>
	[HttpGet("/v1.1/game-start-info")]
	[HttpGet("/v1/game-start-info")]
	public async Task<IActionResult> GameStartInfo([FromQuery] long universeId)
	{
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == universeId);
		var type = u?.AvatarType ?? "MorphToR15";
		// what studio's game settings avatar page saved, the game server applies it to every character
		var scales = AvatarSettings.ReadScales(u?.AvatarScales ?? "");
		return new JsonResult(new
		{
			gameAvatarType = type, allowCustomAnimations = (u?.AnimationType ?? "PlayerChoice") == "PlayerChoice" ? "True" : "False",
			universeAvatarCollisionType = u?.CollisionType ?? "OuterBox", universeAvatarBodyType = "Standard",
			jointPositioningType = "ArtistIntent", message = "",
			universeAvatarMinScales = AvatarSettings.MinScales(scales),
			universeAvatarMaxScales = AvatarSettings.MaxScales(scales),
			universeAvatarAssetOverrides = AvatarSettings.ReadOverrides(u?.AvatarOverrides ?? "").Where(o => !o.isPlayerChoice),
			moderationStatus = (string?)null
		}, new JsonSerializerOptions());
	}

	/// <summary>
	/// Gets the game server list.
	/// </summary>
	/// <response code="400">1: The place is invalid. 6: The server type is invalid.</response>
	[HttpGet("/v1/games/{placeId:long}/servers/{serverType}")]
	public async Task<IActionResult> Servers(long placeId, string serverType, [FromQuery] string? sortOrder, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		// Public (0) or Friend (1): Friend = public servers someone on your friends list is in, like 2021 GetFriendsGameInstances
		var friend = string.Equals(serverType, "Friend", StringComparison.OrdinalIgnoreCase) || serverType == "1";
		if (!friend && !string.Equals(serverType, "Public", StringComparison.OrdinalIgnoreCase) && serverType != "0")
			return BadRequest(new { errors = new[] { new { code = 6, message = "The server type is invalid." } } });
		if (!await _db.Places.AnyAsync(p => p.Id == placeId)) return BadRequest(new { errors = new[] { new { code = 1, message = "The place is invalid." } } });
		var q = _db.Servers.AsNoTracking().Where(s => s.PlaceId == placeId && s.Status == "Running" && s.PrivateServerId == 0);
		q = string.Equals(sortOrder, "Asc", StringComparison.OrdinalIgnoreCase) ? q.OrderBy(s => s.Playing).ThenBy(s => s.Id) : q.OrderByDescending(s => s.Playing).ThenBy(s => s.Id);
		var take = Math.Clamp(limit ?? 10, 1, 100);
		var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
		List<Database.Models.GameServer> rows;
		HashSet<long>? friends = null;
		if (friend)
		{
			var me = await MeAsync();
			if (me == null) return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
			var (st, doc) = await _access.CallAsync("friends", HttpMethod.Get, "/i1/users/" + me + "/friends");
			using (doc) friends = st == 200 && doc != null ? doc.RootElement.GetProperty("friendIds").EnumerateArray().Select(x => x.GetInt64()).ToHashSet() : new HashSet<long>();
			rows = (await q.ToListAsync()).Where(s => Csv(s.PlayerIds).Any(friends.Contains)).Skip(skip).Take(take + 1).ToList();
		}
		else rows = await q.Skip(skip).Take(take + 1).ToListAsync();
		var more = rows.Count > take;
		var data = new List<object>();
		foreach (var s in rows.Take(take))
		{
			var ids = Csv(s.PlayerIds);
			var players = new List<object>();
			foreach (var pid in ids)
			{
				var pu = await _users.GetByIdAsync(pid);
				players.Add(new { playerToken = pid.ToString(), id = pid, name = pu?.Name ?? "", displayName = pu?.DisplayName ?? "" });
			}
			data.Add(new
			{
				id = s.Id.ToString(), maxPlayers = s.MaxPlayers, playing = s.Playing, playerTokens = ids.Select(x => x.ToString()), playerIds = ids, players,
				friendIds = friends == null ? null : ids.Where(friends.Contains), fps = Math.Round(s.Fps, 2), ping = s.Ping
			});
		}
		return Ok(new { previousPageCursor = skip > 0 ? Math.Max(0, skip - take).ToString() : null, nextPageCursor = more ? (skip + take).ToString() : null, data });
	}

	/// <summary>
	/// Client launch progress pings (2021 www client-status), nothing tracks them.
	/// </summary>
	[HttpGet("/client-status")]
	[HttpPost("/client-status/set")]
	public IActionResult ClientStatus() => Content("", "text/plain");

	/// <summary>
	/// Game server reports a player connecting (2021 assetgame ClientPresence.ashx).
	/// </summary>
	[HttpGet("/Game/ClientPresence.ashx")]
	[HttpPost("/Game/ClientPresence.ashx")]
	public IActionResult ClientPresenceAshx() => Content("true", "text/plain");

	public class GamePresenceBody { public long visitorId { get; set; } public long placeId { get; set; } public Guid gameId { get; set; } public string? locationType { get; set; } }

	/// <summary>
	/// Game server registers a player's in-game presence after they connect; the server needs this to
	/// finish the join (it checks the player was really handed a join for this game).
	/// </summary>
	[HttpPost("/presence/register-game-presence")]
	public async Task<IActionResult> RegisterGamePresence([FromQuery] long visitorId, [FromQuery] long placeId, [FromQuery] Guid gameId)
	{
		if (!FromRcc()) return StatusCode(403, new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
		var ok = Intents.TryGetValue(visitorId, out var i) && i.Expires > DateTime.UtcNow && i.JobId == gameId;
		var reclaim = ok ? null : ActiveReclaim(visitorId, gameId);
		if (reclaim != null)
		{
			// reconnect inside the window: this device takes the session back, the other one gets evicted (and its own window)
			Reclaims.TryRemove(visitorId, out _);
			await EvictElsewhereAsync(visitorId, gameId);
			Intents[visitorId] = new JoinIntent(reclaim.PlaceId, gameId, "None", reclaim.AccountAge, DateTime.UtcNow.AddMinutes(5));
			ok = true;
			_log.LogInformation("user {U} reclaimed their session on {G}", visitorId, gameId);
		}
		_log.LogInformation("register-game-presence user {U} game {G} place {P} ok {Ok}", visitorId, gameId, placeId, ok);
		if (!ok) return StatusCode(403, new { errors = new[] { new { code = 0, message = "User does not have a valid placelauncher ticket" } } });
		var s = await _db.Servers.FirstOrDefaultAsync(x => x.Id == gameId);
		if (s != null)
		{
			var ids = Csv(s.PlayerIds);
			if (!ids.Contains(visitorId)) ids.Add(visitorId);
			s.PlayerIds = string.Join(",", ids);
			await _db.SaveChangesAsync();
			await PresenceAsync(s, new[] { visitorId });
		}
		return Ok(new { });
	}

	/// <summary>
	/// Game server reports a player left.
	/// </summary>
	[HttpPost("/presence/register-absence")]
	public async Task<IActionResult> RegisterAbsence([FromQuery] long visitorId)
	{
		if (!FromRcc()) return StatusCode(403, new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
		// rcc doesnt say which server, drop them from any running one
		foreach (var s in await _db.Servers.Where(x => x.Status != "Closed" && x.PlayerIds != "").ToListAsync())
		{
			var ids = Csv(s.PlayerIds);
			if (ids.Remove(visitorId)) s.PlayerIds = string.Join(",", ids);
		}
		await _db.SaveChangesAsync();
		await _presence.LeftAsync(visitorId);
		return Ok(new { });
	}

	/// <summary>
	/// Teleport validation the game server runs before spawning a player. Plain "true"/"false".
	/// origin 0 = a fresh launch: only the universe root place is allowed; teleports stay inside a universe for subplaces.
	/// </summary>
	[HttpGet("/universes/validate-place-join")]
	[HttpPost("/universes/validate-place-join")]
	[HttpGet("/game/validate-place-join")]
	public async Task<IActionResult> ValidatePlaceJoin([FromQuery] long originPlaceId, [FromQuery] long destinationPlaceId)
	{
		var dest = await _db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == destinationPlaceId);
		if (dest == null) return Content("false", "text/plain");
		var du = await _db.Universes.AsNoTracking().FirstAsync(x => x.Id == dest.UniverseId);
		var isSubPlace = du.RootPlaceId != destinationPlaceId;
		bool ok;
		if (originPlaceId == 0) ok = !isSubPlace;              // launch: root place only
		else if (originPlaceId == destinationPlaceId) ok = true;
		else
		{
			var origin = await _db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == originPlaceId);
			ok = origin == null || !isSubPlace || origin.UniverseId == dest.UniverseId; // subplaces stay in-universe
		}
		_log.LogInformation("validate-place-join {Origin} -> {Dest} = {Ok}", originPlaceId, destinationPlaceId, ok);
		return Content(ok ? "true" : "false", "text/plain");
	}

	/// <summary>
	/// Place authentication: the game server reads the place the player was authorized to join and
	/// compares it to its own ("Place ID verification") before spawning them.
	/// </summary>
	[HttpGet("/game/players/{userId:long}")]
	public IActionResult PlayerPlace(long userId)
	{
		// rcc also loads the chat filter from here (www/api/assetgame) and retries forever without it,
		// the player never finishes loading (dev console permission included)
		var rc = ActiveReclaim(userId);
		if (rc != null)
			return new JsonResult(new
			{
				ChatFilter = "blacklist", PlaceId = rc.PlaceId, GameId = rc.JobId.ToString(), UserId = userId,
				MembershipType = "None", AccountAge = rc.AccountAge, VisitorId = userId
			}, new JsonSerializerOptions());
		if (!Intents.TryGetValue(userId, out var i) || i.Expires < DateTime.UtcNow)
			return new JsonResult(new { ChatFilter = "blacklist" }, new JsonSerializerOptions());
		return new JsonResult(new
		{
			ChatFilter = "blacklist",
			PlaceId = i.PlaceId, GameId = i.JobId.ToString(), UserId = userId,
			MembershipType = i.Membership, AccountAge = i.AccountAge, VisitorId = userId
		}, new JsonSerializerOptions());
	}

	/// <summary>
	/// versioncompatibility.api: md5s of the client exes rcc lets in (GameServers:AllowedMD5Hashes).
	/// </summary>
	[HttpGet("/GetAllowedMD5Hashes")]
	[HttpPost("/GetAllowedMD5Hashes")]
	public IActionResult AllowedMD5Hashes() =>
		new JsonResult(new { data = _config.GetSection("GameServers:AllowedMD5Hashes").Get<string[]>() ?? Array.Empty<string>() }, new JsonSerializerOptions());

	/// <summary>
	/// 2021 client machine check before joining.
	/// </summary>
	[HttpPost("/game/validate-machine")]
	public IActionResult ValidateMachine() => new JsonResult(new { success = true, message = "" }, new JsonSerializerOptions());

	/// <summary>
	/// ServerConfigChatFilterUrl: the game server blocks the player on this before spawning them and
	/// retries forever on a bad response, so answer with the key it parses (only "whitelist" is recognized).
	/// </summary>
	[HttpGet("/Game/ChatFilter.ashx")]
	public IActionResult ChatFilter() => Content("{\"ChatFilter\":\"whitelist\"}", "application/json");
}
