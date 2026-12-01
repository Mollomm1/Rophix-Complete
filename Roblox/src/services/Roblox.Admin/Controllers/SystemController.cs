using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;
using System.Diagnostics;
using System.Text.Json;

namespace Roblox.Admin.Controllers;

/// <summary>
/// The stack itself: its services (nomad runs them, deploy/stack.py), consul health, logs, restarts, render arbiter, thumbnail cache, emote camera.
/// </summary>
public class SystemController : AdminBase
{
	private readonly Internal _i;
	private readonly IHttpClientFactory _http;
	private readonly IConfiguration _config;
	private readonly IWebHostEnvironment _env;

	public SystemController(Internal i, IHttpClientFactory http, IConfiguration config, IWebHostEnvironment env)
	{
		_i = i;
		_http = http;
		_config = config;
		_env = env;
	}

	// rophix-project (deploy\stack.py, logs\)
	private string Project => _config["System:ProjectDir"] ?? Path.GetFullPath(Path.Combine(_env.ContentRootPath, "..", "..", "..", ".."));
	private string Arbiter => (_config["Arbiter:BaseUrl"] ?? "http://127.0.0.1:64990").TrimEnd('/');

	// what nomad runs (deploy/stack.py SERVICES), exe name -> consul name
	private static readonly (string Name, string Exe, string? Consul)[] Stack =
	{
		("consul", "consul", null), ("seaweed", "weed", null),
		("Roblox.Gateway", "Roblox.Gateway", "gateway"), ("Roblox.Authentication", "Roblox.Authentication", "auth"),
		("Roblox.AccountInformation", "Roblox.AccountInformation", "accountinformation"), ("Roblox.Users", "Roblox.Users", "users"),
		("Roblox.PrivateMessages", "Roblox.PrivateMessages", "privatemessages"), ("Roblox.Economy", "Roblox.Economy", "economy"),
		("Roblox.PremiumFeatures", "Roblox.PremiumFeatures", "premiumfeatures"), ("Roblox.AssetDelivery", "Roblox.AssetDelivery", "assetdelivery"),
		("Roblox.Friends", "Roblox.Friends", "friends"), ("Roblox.TextFilter", "Roblox.TextFilter", "textfilter"),
		("Roblox.Followings", "Roblox.Followings", "followings"), ("Roblox.UserModeration", "Roblox.UserModeration", "usermoderation"),
		("Roblox.Chat", "Roblox.Chat", "chat"), ("Roblox.RealTime", "Roblox.RealTime", "realtime"),
		("Roblox.AccountSettings", "Roblox.AccountSettings", "accountsettings"), ("Roblox.Presence", "Roblox.Presence", "presence"),
		("Roblox.Inventory", "Roblox.Inventory", "inventory"), ("Roblox.ClientSettings", "Roblox.ClientSettings", "clientsettings"),
		("Roblox.ApiProxy", "Roblox.ApiProxy", "apiproxy"), ("Roblox.Badges", "Roblox.Badges", "badges"),
		("Roblox.Groups", "Roblox.Groups", "groups"), ("Roblox.Catalog", "Roblox.Catalog", "catalog"),
		("Roblox.Avatar", "Roblox.Avatar", "avatar"), ("Roblox.Thumbnails", "Roblox.Thumbnails", "thumbnails"),
		("Roblox.Games", "Roblox.Games", "games"), ("Roblox.Notifications", "Roblox.Notifications", "notifications"),
		("Roblox.Web", "Roblox.Web", "web"), ("Roblox.Admin", "Roblox.Admin", "admin"), ("arbiter", "rophix-arbiter", null),
	};

	[HttpGet("system/services")]
	[Perm("system.view")]
	public async Task<IActionResult> Services()
	{
		var health = new Dictionary<string, (int healthy, int total)>();
		using var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromSeconds(5);
		var consul = (_config["Consul:Url"] ?? "http://127.0.0.1:8500").TrimEnd('/');
		try
		{
			var names = JsonDocument.Parse(await client.GetStringAsync(consul + "/v1/catalog/services")).RootElement;
			foreach (var n in names.EnumerateObject().Select(p => p.Name).Where(n => n != "consul"))
			{
				var rows = JsonDocument.Parse(await client.GetStringAsync(consul + "/v1/health/service/" + n)).RootElement;
				health[n] = (rows.EnumerateArray().Count(r => r.GetProperty("Checks").EnumerateArray().All(c => c.GetProperty("Status").GetString() == "passing")), rows.GetArrayLength());
			}
		}
		catch { }
		var data = Stack.Select(s =>
		{
			var procs = Process.GetProcessesByName(s.Exe);
			long mem = 0;
			DateTime? started = null;
			TimeSpan cpu = TimeSpan.Zero;
			int threads = 0;
			foreach (var p in procs)
			{
				try { mem += p.WorkingSet64; cpu += p.TotalProcessorTime; threads += p.Threads.Count; var st = p.StartTime.ToUniversalTime(); if (started == null || st < started) started = st; } catch { }
				p.Dispose();
			}
			var h = s.Consul != null && health.TryGetValue(s.Consul, out var x) ? x : ((int healthy, int total)?)null;
			return new
			{
				name = s.Name, consul = s.Consul, processes = procs.Length, memory = mem, cpuSeconds = (long)cpu.TotalSeconds, threads,
				started, healthy = h?.healthy, instances = h?.total
			};
		}).ToList();
		return Ok(new { data });
	}

	public class RestartBody { public string? name { get; set; } }

	/// <summary>
	/// Kills a service so nomad starts it again (deploy\stack.py restart).
	/// </summary>
	[HttpPost("system/restart")]
	[Perm("system.restart")]
	public IActionResult Restart([FromBody] RestartBody b)
	{
		var svc = Stack.FirstOrDefault(s => s.Name == b.name);
		if (svc.Name == null || svc.Name is "consul" or "seaweed") return Bad("That service can't be restarted from here.");
		AuditTarget("service", svc.Name);
		var stack = Path.Combine(Project, "deploy", "stack.py");
		// after the reply goes out: restarting admin or gateway would cut it off
		Response.OnCompleted(() =>
		{
			_ = Task.Run(async () =>
			{
				await Task.Delay(500);
				var psi = new ProcessStartInfo(_config["Deploy:Python"] ?? "py") { WorkingDirectory = Project, UseShellExecute = false, CreateNoWindow = true };
				psi.ArgumentList.Add("-I");
				psi.ArgumentList.Add(stack);
				psi.ArgumentList.Add("restart");
				psi.ArgumentList.Add(svc.Name);
				try { Process.Start(psi); } catch { }
			});
			return Task.CompletedTask;
		});
		return Ok(new { });
	}

	/// <summary>
	/// Last lines of a service's stdout + stderr log.
	/// </summary>
	[HttpGet("system/logs/{name}")]
	[Perm("system.logs")]
	[AuditRead]
	public IActionResult Logs(string name, [FromQuery] int lines = 300, [FromQuery] string? filter = null)
	{
		if (name is not ("watchdog" or "stack" or "nomad") && !Stack.Any(s => s.Name == name)) return Missing("Unknown service.");
		lines = Math.Clamp(lines, 20, 5000);
		var dir = Path.Combine(Project, "logs");
		var files = name switch
		{
			"watchdog" or "stack" => new[] { "stack.log" },   // ("watchdog": what the panel called the supervisor's log)
			"nomad" => new[] { "nomad.log" },
			_ => new[] { name + ".log", name + ".err.log" },
		};
		var outp = files.Select(f =>
		{
			var path = Path.Combine(dir, f);
			if (!System.IO.File.Exists(path)) return new { file = f, size = 0L, updated = (DateTime?)null, lines = new List<string>() };
			var tail = Tail(path, lines * 4, filter).TakeLast(lines).ToList();
			return new { file = f, size = new FileInfo(path).Length, updated = (DateTime?)System.IO.File.GetLastWriteTimeUtc(path), lines = tail };
		});
		return Ok(new { data = outp });
	}

	// reads the end of a log another process is still writing
	private static List<string> Tail(string path, int max, string? filter)
	{
		using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		var take = Math.Min(fs.Length, 4L * 1024 * 1024);
		fs.Seek(-take, SeekOrigin.End);
		using var sr = new StreamReader(fs);
		var all = sr.ReadToEnd().Replace("\r\n", "\n").Split('\n');
		IEnumerable<string> rows = take < fs.Length ? all.Skip(1) : all;
		if (!string.IsNullOrWhiteSpace(filter)) rows = rows.Where(l => l.Contains(filter, StringComparison.OrdinalIgnoreCase));
		return rows.Where(l => l.Length > 0).TakeLast(max).Select(l => l.Length > 2000 ? l[..2000] : l).ToList();
	}

	// --- arbiter

	[HttpGet("system/arbiter")]
	[Perm("system.view", "servers.view")]
	public async Task<IActionResult> ArbiterHealth()
	{
		using var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromSeconds(5);
		try
		{
			var health = JsonDocument.Parse(await client.GetStringAsync(Arbiter + "/health")).RootElement.Clone();
			var gs = JsonDocument.Parse(await client.GetStringAsync(Arbiter + "/gameservers")).RootElement.Clone();
			return Ok(new { up = true, health, gameservers = gs });
		}
		catch { return Ok(new { up = false }); }
	}

	// --- thumbnails

	public class InvalidateBody { public long? userId { get; set; } public long? placeId { get; set; } public long? outfitId { get; set; } }

	[HttpPost("system/thumbnails/invalidate")]
	[Perm("thumbnails.manage")]
	public async Task<IActionResult> Invalidate([FromBody] InvalidateBody b)
	{
		if (b.userId == null && b.placeId == null && b.outfitId == null) return Bad("Enter a user, place or outfit id.");
		return Pass(await _i.PostAsync("thumbnails", "/i1/cache/invalidate", new { userId = b.userId ?? 0, placeId = b.placeId, outfitId = b.outfitId }));
	}

	public class RerenderBody { public string? kind { get; set; } public long id { get; set; } }

	/// <summary>
	/// Re-render one item (asset, bundle, outfit, place, game, user avatar, group emblem, badge or pass icon):
	/// its cached renders go, the panel then loads it again and the render is made fresh.
	/// </summary>
	[HttpPost("system/thumbnails/rerender")]
	[Perm("thumbnails.manage")]
	public async Task<IActionResult> Rerender([FromBody] RerenderBody b) =>
		Pass(await _i.PostAsync("thumbnails", "/i1/cache/rerender", new { kind = b.kind, id = b.id }));

	public class FlushBody { public string? kind { get; set; } }

	[HttpPost("system/thumbnails/flush")]
	[Perm("thumbnails.manage")]
	public async Task<IActionResult> Flush([FromBody] FlushBody b) =>
		Pass(await _i.CallAsync("thumbnails", "POST", "/i1/cache/flush-kind?kind=" + Uri.EscapeDataString(b.kind ?? ""), new { }));

	// --- emote silhouette camera (EmoteCalibration:Enabled)

	private bool CalibrationOn => _config.GetValue("EmoteCalibration:Enabled", false);
	private static IActionResult Off() => new NotFoundObjectResult(new { errors = new[] { new { code = 0, message = "Emote calibration is disabled." } } });

	[HttpGet("emote-camera")]
	[Perm("thumbnails.manage")]
	public async Task<IActionResult> EmoteCamera()
	{
		if (!CalibrationOn) return Off();
		using var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromSeconds(10);
		try { return Content(await client.GetStringAsync(Arbiter + "/thumbnails/silhouette-camera"), "application/json"); }
		catch { return StatusCode(502, new { errors = new[] { new { code = 0, message = "Arbiter is not running." } } }); }
	}

	public class PreviewBody { public long assetId { get; set; } public JsonElement camera { get; set; } }

	[HttpPost("emote-camera/preview")]
	[Perm("thumbnails.manage")]
	public async Task<IActionResult> EmoteCameraPreview([FromBody] PreviewBody b)
	{
		if (!CalibrationOn) return Off();
		if (b.assetId <= 0) return Bad("Pick an emote.");
		using var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromMinutes(3);
		try
		{
			var payload = JsonSerializer.Serialize(new { type = "AnimationSilhouette", assetId = b.assetId, assetTypeId = 61, width = 420, height = 420, format = "png", camera = b.camera });
			using var res = await client.PostAsync(Arbiter + "/thumbnails/render", new StringContent(payload, System.Text.Encoding.UTF8, "application/json"));
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			var png = doc.RootElement.TryGetProperty("values", out var v) && v.ValueKind == JsonValueKind.Array
				? v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : null).FirstOrDefault(x => x != null && x.StartsWith("iVBOR"))
				: null;
			if (png == null) return Bad("Render failed.");
			return File(Convert.FromBase64String(png), "image/png");
		}
		catch (Exception ex) { return StatusCode(502, new { errors = new[] { new { code = 0, message = "Arbiter: " + ex.Message } } }); }
	}

	[HttpPut("emote-camera")]
	[Perm("thumbnails.manage")]
	public async Task<IActionResult> SaveEmoteCamera([FromBody] JsonElement camera)
	{
		if (!CalibrationOn) return Off();
		using var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromSeconds(10);
		using var res = await client.PutAsync(Arbiter + "/thumbnails/silhouette-camera", new StringContent(camera.GetRawText(), System.Text.Encoding.UTF8, "application/json"));
		if (!res.IsSuccessStatusCode) return Bad("Arbiter refused the camera (" + (int)res.StatusCode + ").");
		var saved = await res.Content.ReadAsStringAsync();
		var flushed = await _i.CallAsync("thumbnails", "POST", "/i1/cache/flush-kind?kind=AnimationSilhouette", new { });
		return Content("{\"camera\":" + saved + ",\"flushed\":" + (flushed.Body?.GetRawText() ?? "null") + "}", "application/json");
	}
}
