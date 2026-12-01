using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Games.Database;
using Roblox.ServiceDiscovery;

namespace Roblox.Games.Controllers;

/// <summary>
/// Player launcher anticheat (bootstrapper\src\common\Anticheat.cpp). The launcher stays alive next to the client and:
///   session    trades the launch ticket (peeked, the client still redeems it) for a signed launcher token + the rules
///   heartbeat  every few seconds while the client runs; with FFlagLauncherAnticheatRequired the enforcer kicks
///              windows players whose launcher went quiet (skipping the launcher doesn't skip the checks)
///   detection  what it found; filed as an abuse report (usermoderation), kill detections also kick the player
/// All of this runs on the player's machine and can be beaten by someone determined; it raises the bar, the
/// server stays the authority.
/// </summary>
[ApiController]
public class AnticheatController : ControllerBase
{
	private readonly AuthClient _auth;
	private readonly AppDbContext _db;
	private readonly GameServerPool _pool;
	private readonly IConfiguration _config;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly ILogger<AnticheatController> _log;
	private readonly AnticheatFlag _flag;

	public AnticheatController(AuthClient auth, AppDbContext db, GameServerPool pool, IConfiguration config, IServiceResolver resolver, IHttpClientFactory http, ILogger<AnticheatController> log, AnticheatFlag flag)
	{
		_flag = flag;
		_auth = auth;
		_db = db;
		_pool = pool;
		_config = config;
		_resolver = resolver;
		_http = http;
		_log = log;
	}

	private static IActionResult Fail(int status, int code, string message) =>
		new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };

	public class SessionBody { public string? ticket { get; set; } public string? launcherVersion { get; set; } public string? launcherMd5 { get; set; } }

	// with enforcement on, only the published launcher gets a session (self reported, so it stops the lazy, not the determined)
	private async Task<IActionResult?> OutdatedAsync(string? md5)
	{
		if (!await _flag.RequiredAsync()) return null;
		var want = await _flag.PublishedLauncherMd5Async();
		if (want == null || string.Equals(want, md5?.Trim(), StringComparison.OrdinalIgnoreCase)) return null;
		return Fail(426, 3, "Rophix needs to update. Press Play again.");
	}

	private object Started(long userId, string? token)
	{
		var (sessionId, nonce) = AnticheatState.NewChain(userId);
		return new { token, userId, sessionId, nonce, rules = AnticheatState.Rules(_config) };
	}

	/// <summary>
	/// Starts a launcher anticheat session from a game launch ticket. Returns the launcher token and the rules it scans with.
	/// </summary>
	/// <response code="401">1: The authentication ticket is invalid or has expired.</response>
	[HttpPost("/v1/anticheat/session")]
	public async Task<IActionResult> Session([FromBody] SessionBody b)
	{
		var userId = await _auth.PeekTicketAsync(b.ticket);
		if (userId == null) return Fail(401, 1, "The authentication ticket is invalid or has expired.");
		if (await OutdatedAsync(b.launcherMd5) is { } old) { _log.LogInformation("anticheat: outdated launcher {Md5} for user {U}", b.launcherMd5, userId); return old; }
		var token = AnticheatState.Issue(_config, userId.Value);
		_log.LogInformation("anticheat session user {U} launcher {V}", userId, b.launcherVersion);
		return Ok(Started(userId.Value, token));
	}

	public class TokenBody { public string? token { get; set; } public string? launcherMd5 { get; set; } }

	/// <summary>
	/// A new heartbeat chain for a launcher that already has a token (start menu launch, or its chain broke) + the rules.
	/// </summary>
	[HttpPost("/v1/anticheat/rules")]
	public async Task<IActionResult> RulesFor([FromBody] TokenBody b)
	{
		var userId = AnticheatState.Read(_config, b.token);
		if (userId == null) return Fail(401, 2, "The launcher token is invalid or has expired.");
		if (await OutdatedAsync(b.launcherMd5) is { } old) return old;
		return Ok(Started(userId.Value, null));
	}

	public class HeartbeatBody
	{
		public string? token { get; set; }
		public string? sessionId { get; set; }
		public int pid { get; set; }
		public long seq { get; set; }
		public int scans { get; set; }
		/// <summary>hex HMAC-SHA256(launcher secret, "sessionId|seq|nonce|scans|pid") with the nonce from the last answer</summary>
		public string? sig { get; set; }
	}

	/// <summary>
	/// The launcher is still watching this user's client. Each one answers the last (nonce), is signed with the secret
	/// built into the launcher and has to show its scan count moving; anything else doesn't count as a heartbeat.
	/// </summary>
	/// <response code="409">3: The chain is broken or replaced, start a new one (/rules).<br />5: Bad signature.</response>
	/// <response code="422">4: The scans stopped, not counted.</response>
	[HttpPost("/v1/anticheat/heartbeat")]
	public IActionResult Heartbeat([FromBody] HeartbeatBody b)
	{
		var userId = AnticheatState.Read(_config, b.token);
		if (userId == null) return Fail(401, 2, "The launcher token is invalid or has expired.");
		var (result, nonce) = AnticheatState.Step(_config, userId.Value, b.sessionId, b.seq, b.scans, b.pid, b.sig);
		switch (result)
		{
			case AnticheatState.StepResult.Ok:
				return Ok(new { nonce, interval = AnticheatState.HeartbeatSeconds(_config) });
			case AnticheatState.StepResult.Stalled:
				return Fail(422, 4, "The scans stopped.");
			case AnticheatState.StepResult.BadSignature:
				_log.LogWarning("anticheat: bad heartbeat signature for user {U}", userId);
				return Fail(409, 5, "Bad signature.");
			default:
				return Fail(409, 3, "Start a new heartbeat chain.");
		}
	}

	public class DetectionBody
	{
		public string? token { get; set; }
		public string? kind { get; set; }
		public string? detail { get; set; }
		public string? action { get; set; } // kill | report
		public string? launcherVersion { get; set; }
	}

	/// <summary>
	/// Something the launcher found. Filed as an abuse report; a kill also kicks the user from any game they're in.
	/// </summary>
	[HttpPost("/v1/anticheat/detection")]
	public async Task<IActionResult> Detection([FromBody] DetectionBody b)
	{
		var userId = AnticheatState.Read(_config, b.token);
		if (userId == null) return Fail(401, 2, "The launcher token is invalid or has expired.");
		if (!AnticheatState.DetectionAllowed(userId.Value)) return Ok(new { limited = true });
		var uid = userId.Value;
		var kill = b.action == "kill";
		var needle = "," + uid + ",";
		var servers = await _db.Servers.AsNoTracking().Where(s => s.Status == "Running" && ("," + s.PlayerIds + ",").Contains(needle)).ToListAsync();
		var at = servers.FirstOrDefault();
		_log.LogWarning("anticheat detection user {U} {Kind} {Action}: {Detail}", uid, b.kind, b.action, b.detail);

		await ForwardAsync(new
		{
			userId = uid,
			kind = Cut(b.kind, 32),
			detail = Cut(b.detail, 700),
			action = kill ? "kill" : "report",
			placeId = at?.PlaceId,
			jobId = at?.Id.ToString(),
			launcherVersion = Cut(b.launcherVersion, 40),
		});
		if (kill)
			foreach (var s in servers)
				await _pool.KickAsync(s.Id, uid, "Rophix's anticheat closed your game.");
		return Ok(new { });
	}

	private static string? Cut(string? s, int max) => s == null ? null : s.Length <= max ? s : s[..max];

	private async Task ForwardAsync(object body)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync("usermoderation");
			if (!svc.Endpoints.Any()) { _log.LogWarning("anticheat: no usermoderation endpoints, detection not filed"); return; }
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(10);
			using var req = new HttpRequestMessage(HttpMethod.Post, "http://" + ep.Host + ":" + ep.Port + "/i1/anticheat-detections");
			req.Headers.Add("X-Internal-Key", _config["Internal:AccessKey"] ?? "");
			req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
			using var res = await client.SendAsync(req);
			if (!res.IsSuccessStatusCode) _log.LogWarning("anticheat: usermoderation answered {S}", (int)res.StatusCode);
		}
		catch (Exception e) { _log.LogWarning(e, "anticheat: filing the detection failed"); }
	}
}

/// <summary>
/// Launcher tokens, heartbeats and who has to have one. In memory like the join intents (one games instance).
/// </summary>
public static class AnticheatState
{
	public const string RequiredFlag = "FFlagLauncherAnticheatRequired";
	private static readonly TimeSpan TokenLife = TimeSpan.FromDays(30); // start menu launches reuse the last one

	private static readonly ConcurrentDictionary<long, DateTime> Beats = new();
	// users whose last join script went to the windows desktop client (the only one the launcher can watch)
	private static readonly ConcurrentDictionary<long, bool> Windows = new();
	private static readonly ConcurrentDictionary<long, (DateTime start, int n)> Detections = new();

	private static byte[] Key(IConfiguration config)
	{
		var k = config["Anticheat:Key"];
		if (!string.IsNullOrEmpty(k) && k.Length >= 32) return Encoding.UTF8.GetBytes(k);
		var rcc = config["Rcc:AccessKey"] ?? "";
		if (rcc.Length < 32) throw new InvalidOperationException("Anticheat:Key (or Rcc:AccessKey) must be set, 32+ chars");
		return HMACSHA256.HashData(Encoding.UTF8.GetBytes(rcc), Encoding.UTF8.GetBytes("rophix-launcher-anticheat"));
	}

	private static string Sign(IConfiguration config, string payload) =>
		Convert.ToHexString(HMACSHA256.HashData(Key(config), Encoding.UTF8.GetBytes("ac1|" + payload))).ToLowerInvariant();

	// "<userId>.<issued unix>.<hmac>"
	public static string Issue(IConfiguration config, long userId)
	{
		var payload = userId + "." + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		return payload + "." + Sign(config, payload);
	}

	public static long? Read(IConfiguration config, string? token)
	{
		var parts = (token ?? "").Split('.');
		if (parts.Length != 3 || !long.TryParse(parts[0], out var uid) || !long.TryParse(parts[1], out var issued) || uid <= 0) return null;
		var want = Sign(config, parts[0] + "." + parts[1]);
		if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(want), Encoding.ASCII.GetBytes(parts[2].ToLowerInvariant()))) return null;
		var age = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(issued);
		return age < TokenLife && age > TimeSpan.FromMinutes(-5) ? uid : null;
	}

	public static void Beat(long userId) => Beats[userId] = DateTime.UtcNow;
	public static DateTime? LastBeat(long userId) => Beats.TryGetValue(userId, out var t) ? t : null;
	public static bool Fresh(long userId, TimeSpan within) => LastBeat(userId) is { } t && DateTime.UtcNow - t < within;

	// one live heartbeat chain per user: a new launcher session replaces the old one
	private class Chain { public string Id = "", Nonce = ""; public long Seq; public int Scans; }
	private static readonly ConcurrentDictionary<long, Chain> Chains = new();
	private static string Random16() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

	public static (string sessionId, string nonce) NewChain(long userId)
	{
		var c = new Chain { Id = Random16(), Nonce = Random16() };
		Chains[userId] = c;
		Beat(userId); // the session itself counts, the client joins before the first heartbeat goes out
		return (c.Id, c.Nonce);
	}

	public enum StepResult { Ok, Broken, BadSignature, Stalled }

	public static (StepResult, string? nonce) Step(IConfiguration config, long userId, string? sessionId, long seq, int scans, int pid, string? sig)
	{
		if (!Chains.TryGetValue(userId, out var c) || c.Id != sessionId) return (StepResult.Broken, null);
		lock (c)
		{
			if (seq != c.Seq + 1) return (StepResult.Broken, null);
			// rophix.py set-anticheat: the current key, plus the one before a --rotate while old launchers are still around
			var keys = new[] { config["Anticheat:LauncherSecret"], config["Anticheat:PreviousLauncherSecret"] }.Where(k => !string.IsNullOrEmpty(k)).ToList();
			if (keys.Count > 0)
			{
				var msg = Encoding.UTF8.GetBytes($"{c.Id}|{seq}|{c.Nonce}|{scans}|{pid}");
				var got = Encoding.ASCII.GetBytes((sig ?? "").ToLowerInvariant());
				if (!keys.Any(k => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(k!), msg)).ToLowerInvariant()), got)))
					return (StepResult.BadSignature, null);
			}
			// the first one goes out before the first scan finishes; after that the watchdog has to be scanning
			if (scans < c.Scans || (seq > 1 && scans == c.Scans)) return (StepResult.Stalled, null);
			c.Seq = seq;
			c.Scans = scans;
			c.Nonce = Random16();
			Beat(userId);
			return (StepResult.Ok, c.Nonce);
		}
	}

	public static void JoinedFrom(long userId, bool windowsDesktop) => Windows[userId] = windowsDesktop;
	public static bool NeedsLauncher(long userId) => Windows.TryGetValue(userId, out var w) && w;

	// 20 a minute per user, a client stuck in a detect loop doesn't flood the reports
	public static bool DetectionAllowed(long userId)
	{
		var now = DateTime.UtcNow;
		var cur = Detections.AddOrUpdate(userId, (now, 1), (_, v) => now - v.start > TimeSpan.FromMinutes(1) ? (now, 1) : (v.start, v.n + 1));
		return cur.n <= 20;
	}

	public static int HeartbeatSeconds(IConfiguration config) => Math.Clamp(config.GetValue("Anticheat:HeartbeatSeconds", 15), 5, 60);

	// what the launcher scans for (appsettings Anticheat section; names are lowercase file names)
	public static object Rules(IConfiguration config)
	{
		string[] List(string name, string[] fallback) => config.GetSection("Anticheat:" + name).Get<string[]>() ?? fallback;
		return new
		{
			heartbeatSeconds = HeartbeatSeconds(config),
			scanSeconds = Math.Clamp(config.GetValue("Anticheat:ScanSeconds", 3), 1, 30),
			// kill | report | off
			unsignedModuleAction = config["Anticheat:UnsignedModuleAction"] ?? "kill",
			privateExecAction = config["Anticheat:PrivateExecAction"] ?? "report",
			privateExecMinKb = Math.Clamp(config.GetValue("Anticheat:PrivateExecMinKb", 256), 16, 1 << 20),
			debuggerAction = config["Anticheat:DebuggerAction"] ?? "kill",
			blockedProcesses = List("BlockedProcesses", new[]
			{
				"cheatengine-x86_64.exe", "cheatengine-i386.exe", "cheatengine-x86_64-sse4-avx2.exe", "cheatengine.exe",
				"artmoney.exe", "artmoneypro.exe", "ollydbg.exe", "x32dbg.exe", "x96dbg.exe",
				"extreme injector v3.exe", "xenos.exe", "xenos64.exe",
			}),
			blockedModules = List("BlockedModules", new[] { "speedhack-i386.dll", "speedhack-x86_64.dll", "vehdebug-i386.dll", "vehdebug-x86_64.dll", "luajit.dll" }),
			// unsigned dlls that are fine in the client (overlays, input tools people actually use)
			allowedModules = List("AllowedModules", new[] { "rtsshooks.dll", "rtsshooks64.dll", "gameoverlayrenderer.dll", "discord_hook.dll", "graphics-hook32.dll", "graphics-hook64.dll" }),
		};
	}
}

/// <summary>
/// With FFlagLauncherAnticheatRequired on: windows desktop players in a running game whose launcher hasn't
/// sent a heartbeat for a while get kicked. Team create / team test sessions and other platforms are left alone.
/// </summary>
public class AnticheatEnforcer : BackgroundService
{
	private static readonly TimeSpan Silent = TimeSpan.FromSeconds(60), Grace = TimeSpan.FromSeconds(60);
	private const string KickMessage = "Rophix's launcher stopped watching your game. Press Play on rophix.lol to join again.";

	private readonly IServiceScopeFactory _scopes;
	private readonly AnticheatFlag _flag;
	private readonly ILogger<AnticheatEnforcer> _log;
	// when we first saw a player in a game without a fresh heartbeat
	private readonly Dictionary<long, DateTime> _missing = new();

	public AnticheatEnforcer(IServiceScopeFactory scopes, AnticheatFlag flag, ILogger<AnticheatEnforcer> log)
	{
		_scopes = scopes;
		_flag = flag;
		_log = log;
	}

	protected override async Task ExecuteAsync(CancellationToken stop)
	{
		while (!stop.IsCancellationRequested)
		{
			try
			{
				if (!await _flag.RequiredAsync()) _missing.Clear();
				else await SweepAsync(stop);
			}
			catch (Exception e) when (!stop.IsCancellationRequested) { _log.LogError(e, "anticheat sweep failed"); }
			await Task.Delay(TimeSpan.FromSeconds(15), stop);
		}
	}

	private async Task SweepAsync(CancellationToken stop)
	{
		using var scope = _scopes.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
		var pool = scope.ServiceProvider.GetRequiredService<GameServerPool>();
		var now = DateTime.UtcNow;
		var servers = await db.Servers.AsNoTracking()
			.Where(s => s.Status == "Running" && s.PlayerIds != "" && s.PrivateServerId != Database.Models.GameServer.CloudEdit && s.PrivateServerId != Database.Models.GameServer.TeamTest)
			.ToListAsync(stop);
		var seen = new HashSet<long>();
		foreach (var s in servers)
			foreach (var uid in s.PlayerIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => long.TryParse(x, out var v) ? v : 0).Where(v => v > 0))
			{
				if (!AnticheatState.NeedsLauncher(uid)) continue;
				seen.Add(uid);
				var beat = AnticheatState.LastBeat(uid);
				if (beat != null && now - beat < Silent) { _missing.Remove(uid); continue; }
				if (!_missing.TryGetValue(uid, out var since)) { _missing[uid] = now; continue; }
				if (now - since < Grace) continue;
				_log.LogWarning("anticheat: kicking user {U} from {Job}, no launcher heartbeat since {Beat}", uid, s.Id, beat?.ToString("o") ?? "never");
				await pool.KickAsync(s.Id, uid, KickMessage);
				_missing.Remove(uid);
			}
		foreach (var gone in _missing.Keys.Where(k => !seen.Contains(k)).ToList()) _missing.Remove(gone);
	}
}

/// <summary>
/// FFlagLauncherAnticheatRequired (admin panel Site flags, off unless True) and the published player launcher's md5
/// (setup host), both cached for a bit. Singleton.
/// </summary>
public class AnticheatFlag
{
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly IConfiguration _config;
	private readonly ILogger<AnticheatFlag> _log;
	private bool _required;
	private DateTime _flagAt = DateTime.MinValue;
	private string? _md5;
	private DateTime _md5At = DateTime.MinValue;

	public AnticheatFlag(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, ILogger<AnticheatFlag> log)
	{
		_resolver = resolver;
		_http = http;
		_config = config;
		_log = log;
	}

	public async Task<bool> RequiredAsync()
	{
		if (DateTime.UtcNow - _flagAt < TimeSpan.FromSeconds(30)) return _required;
		_flagAt = DateTime.UtcNow;
		try
		{
			var svc = await _resolver.GetServiceAsync("clientsettings");
			if (!svc.Endpoints.Any()) return _required;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(10);
			var text = await client.GetStringAsync("http://" + ep.Host + ":" + ep.Port + "/v2/settings/application/Site");
			using var doc = JsonDocument.Parse(text);
			_required = doc.RootElement.TryGetProperty("applicationSettings", out var s) && s.TryGetProperty(AnticheatState.RequiredFlag, out var v)
				&& string.Equals(v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString(), "True", StringComparison.OrdinalIgnoreCase);
		}
		catch (Exception e) { _log.LogWarning(e, "anticheat: reading site flags failed"); }
		return _required;
	}

	// md5 of the current player version's launcher on the setup host (what launchers self update to). null: unknown, don't check
	public async Task<string?> PublishedLauncherMd5Async()
	{
		if (DateTime.UtcNow - _md5At < TimeSpan.FromSeconds(60)) return _md5;
		_md5At = DateTime.UtcNow;
		var host = (_config["Anticheat:SetupHost"] ?? "https://setup.rophix.lol").TrimEnd('/');
		try
		{
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(10);
			var ver = (await client.GetStringAsync(host + "/version")).Trim();
			if (!ver.StartsWith("version-") || ver.IndexOfAny(new[] { '/', '\\', ':', ' ' }) >= 0) return _md5;
			using var res = await client.GetAsync(host + "/" + ver + "-RophixPlayerLauncher.md5");
			_md5 = res.IsSuccessStatusCode ? (await res.Content.ReadAsStringAsync()).Trim().ToLowerInvariant() : null; // no launcher published: no check
		}
		catch (Exception e) { _log.LogWarning(e, "anticheat: reading the published launcher md5 failed"); }
		return _md5;
	}
}
