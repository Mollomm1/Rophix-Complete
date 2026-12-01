using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Games.Database;

namespace Roblox.Games;

// asks the arbiter for game servers (one rcc each) and shuts down dead or empty ones
public class GameServerPool
{
	private readonly AppDbContext _db;
	private readonly IHttpClientFactory _http;
	private readonly string _arbiter;
	private readonly string _address;

	public GameServerPool(AppDbContext db, IHttpClientFactory http, IConfiguration config)
	{
		_db = db;
		_http = http;
		_arbiter = (config["GameServers:ArbiterUrl"] ?? "http://127.0.0.1:64990").TrimEnd('/');
		_address = config["GameServers:PublicAddress"] ?? "127.0.0.1"; // what clients connect to
	}

	public async Task<Database.Models.GameServer?> StartAsync(Database.Models.Universe u, Database.Models.Place place, long privateServerId)
	{
		var s = new Database.Models.GameServer
		{
			Id = Guid.NewGuid(), PlaceId = place.Id, UniverseId = u.Id, PrivateServerId = privateServerId, Status = "Starting",
			Address = _address, MaxPlayers = place.MaxPlayers, Created = DateTime.UtcNow
		};
		try
		{
			var c = _http.CreateClient();
			c.Timeout = TimeSpan.FromSeconds(20);
			using var res = await c.PostAsJsonAsync(_arbiter + "/gameservers/start", new
			{
				jobId = s.Id, placeId = place.Id, universeId = u.Id, maxPlayers = place.MaxPlayers, creatorId = u.CreatorId, creatorType = u.CreatorType,
				// 3 = team create session, 4 = team test game (rcc configures itself as a team test server)
				matchmakingContextId = privateServerId == Database.Models.GameServer.CloudEdit ? 3 : privateServerId == Database.Models.GameServer.TeamTest ? 4 : 1
			});
			if (!res.IsSuccessStatusCode) return null;
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			s.Port = doc.RootElement.GetProperty("port").GetInt32();
		}
		catch { return null; } // arbiter down
		_db.Servers.Add(s);
		await _db.SaveChangesAsync();
		return s;
	}

	public async Task StopAsync(Guid jobId)
	{
		try
		{
			var c = _http.CreateClient();
			c.Timeout = TimeSpan.FromSeconds(10);
			using var _ = await c.PostAsJsonAsync(_arbiter + "/gameservers/stop", new { jobId });
		}
		catch { } // already gone
	}

	// 2021 wording players saw
	public const string ShutdownMessage = "The game's developer has temporarily shut down the game server. Please try again.";
	public const string DuplicateMessage = "Same account launched game from different device. Reconnect if you prefer to use this device.";

	private const string KickScript = """
		local userId, msg = ...
		userId = tonumber(userId) or 0
		for _, p in ipairs(game:GetService("Players"):GetPlayers()) do
			if userId == 0 or p.UserId == userId then pcall(function() p:Kick(msg) end) end
		end
		return true
		""";

	// runs lua in the server's job through the arbiter
	public async Task<bool> ExecuteAsync(Guid jobId, string script, params object[] args)
	{
		try
		{
			var c = _http.CreateClient();
			c.Timeout = TimeSpan.FromSeconds(15);
			using var res = await c.PostAsJsonAsync(_arbiter + "/gameservers/execute", new { jobId, script, arguments = args });
			if (!res.IsSuccessStatusCode) return false;
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			return doc.RootElement.GetProperty("ok").GetBoolean();
		}
		catch { return false; }
	}

	// userId 0 kicks everyone
	public Task<bool> KickAsync(Guid jobId, long userId, string message) => ExecuteAsync(jobId, KickScript, userId, message);

	private async Task<bool> CommandAsync(string path, object body)
	{
		try
		{
			var c = _http.CreateClient();
			c.Timeout = TimeSpan.FromSeconds(15);
			using var res = await c.PostAsJsonAsync(_arbiter + path, body);
			if (!res.IsSuccessStatusCode) return false;
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			return doc.RootElement.GetProperty("ok").GetBoolean();
		}
		catch { return false; }
	}

	// rcc EvictPlayer: the client drops with its own duplicate login error (DisconnectEvicted), no kick text
	public Task<bool> EvictAsync(Guid jobId, long userId) => CommandAsync("/gameservers/evict", new { jobId, userId });

	// rcc ServerAction Shutdown/Developer: clients get the real developer shutdown dialog, then the rcc goes away
	public async Task ShutdownAsync(Database.Models.GameServer s, string message = ShutdownMessage)
	{
		if (s.Status == "Running" && s.Playing > 0)
		{
			if (!await CommandAsync("/gameservers/shutdown", new { jobId = s.Id, reason = "Developer" }))
				await KickAsync(s.Id, 0, message); // fallback
			await Task.Delay(2000); // let the disconnects go out
		}
		await StopAsync(s.Id);
		s.Status = "Closed";
		s.Playing = 0;
		s.PlayerIds = "";
	}
}

// closes servers that never came up, stopped heartbeating, or sat empty
public class GameServerSweeper : BackgroundService
{
	private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(90), Silent = TimeSpan.FromSeconds(45), EmptyFor = TimeSpan.FromMinutes(2);
	private readonly IServiceScopeFactory _scopes;
	private readonly ILogger<GameServerSweeper> _log;

	public GameServerSweeper(IServiceScopeFactory scopes, ILogger<GameServerSweeper> log)
	{
		_scopes = scopes;
		_log = log;
	}

	protected override async Task ExecuteAsync(CancellationToken stop)
	{
		while (!stop.IsCancellationRequested)
		{
			try
			{
				using var scope = _scopes.CreateScope();
				var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
				var pool = scope.ServiceProvider.GetRequiredService<GameServerPool>();
				var now = DateTime.UtcNow;
				var dead = await db.Servers.Where(s => s.Status != "Closed" && (
					(s.Status == "Starting" && s.Created < now - StartTimeout) ||
					(s.Status == "Running" && s.LastHeartbeat < now - Silent) ||
					(s.Status == "Running" && s.EmptySince < now - EmptyFor))).ToListAsync(stop);
				foreach (var s in dead)
				{
					s.Status = "Closed";
					s.Playing = 0;
					s.PlayerIds = "";
					await pool.StopAsync(s.Id);
					_log.LogInformation("closed game server {Id} place {Place}", s.Id, s.PlaceId);
				}
				// private server switched off, cancelled or out of its paid month: its running instance goes too
				var off = await db.Servers.Where(s => s.Status == "Running" && s.PrivateServerId > 0 &&
					db.PrivateServers.Any(p => p.Id == s.PrivateServerId && (!p.IsActive || (p.ExpiresAt != null && p.ExpiresAt < now)))).ToListAsync(stop);
				foreach (var s in off)
				{
					await pool.ShutdownAsync(s);
					_log.LogInformation("closed private server instance {Id}", s.Id);
				}
				if (dead.Count > 0 || off.Count > 0) await db.SaveChangesAsync(stop);
			}
			catch (Exception e) when (!stop.IsCancellationRequested) { _log.LogError(e, "game server sweep failed"); }
			await Task.Delay(TimeSpan.FromSeconds(15), stop);
		}
	}
}
