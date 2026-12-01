using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;
using Roblox.ServiceDiscovery;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Client fflags, site flags and setup.rophix.lol deployments.
/// </summary>
public class ClientController : AdminBase
{
	private readonly Internal _i;
	private readonly Deployments _deploy;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly IConfiguration _config;
	private readonly IWebHostEnvironment _env;

	public ClientController(Internal i, Deployments deploy, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, IWebHostEnvironment env)
	{
		_i = i;
		_deploy = deploy;
		_resolver = resolver;
		_http = http;
		_config = config;
		_env = env;
	}

	// flag files are whole json documents (200 KB), raw text both ways
	private async Task<(int status, string body)> FlagsRawAsync(HttpMethod method, string path, string? body = null)
	{
		var svc = await _resolver.GetServiceAsync("clientsettings");
		if (svc == null || !svc.Endpoints.Any()) return (0, "");
		var ep = svc.PickEndpoint();
		using var c = _http.CreateClient();
		c.Timeout = TimeSpan.FromSeconds(30);
		using var req = new HttpRequestMessage(method, "http://" + ep.Host + ":" + ep.Port + path);
		req.Headers.Add("X-Internal-Key", _config["Internal:AccessKey"] ?? "");
		if (body != null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
		try
		{
			using var res = await c.SendAsync(req);
			return ((int)res.StatusCode, await res.Content.ReadAsStringAsync());
		}
		catch { return (0, ""); }
	}

	private IActionResult Raw((int status, string body) r) =>
		r.status == 0 ? StatusCode(502, new { errors = new[] { new { code = 0, message = "Service unavailable." } } })
		: new ContentResult { StatusCode = r.status, Content = r.body, ContentType = "application/json" };

	[HttpGet("flags/files")]
	[Perm("flags.view")]
	public async Task<IActionResult> FlagFiles() => Raw(await FlagsRawAsync(HttpMethod.Get, "/i1/flag-files"));

	[HttpGet("flags/files/{file}")]
	[Perm("flags.view")]
	public async Task<IActionResult> FlagFile(string file) => Raw(await FlagsRawAsync(HttpMethod.Get, "/i1/flag-files/" + Uri.EscapeDataString(file)));

	/// <summary>
	/// Replaces a flag file. The audit row keeps every added, removed and changed flag.
	/// </summary>
	[HttpPut("flags/files/{file}")]
	[Perm("flags.edit")]
	public async Task<IActionResult> SaveFlagFile(string file, [FromBody] JsonElement flags)
	{
		if (flags.ValueKind != JsonValueKind.Object) return Bad("Flags must be a JSON object.");
		if (file.Equals(SiteFlags.File, StringComparison.OrdinalIgnoreCase) && !Can("siteflags.edit")) return Forbidden("You don't have permission to do that.");
		var before = await FlagsRawAsync(HttpMethod.Get, "/i1/flag-files/" + Uri.EscapeDataString(file));
		Audit(Diff(before.status == 200 ? before.body : "{}", flags));
		return Raw(await FlagsRawAsync(HttpMethod.Put, "/i1/flag-files/" + Uri.EscapeDataString(file), flags.GetRawText()));
	}

	private static object Diff(string oldJson, JsonElement now)
	{
		var old = new Dictionary<string, string>();
		try { foreach (var p in JsonDocument.Parse(oldJson).RootElement.EnumerateObject()) old[p.Name] = p.Value.ToString(); } catch { }
		var cur = now.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ToString());
		return new
		{
			added = cur.Keys.Except(old.Keys).ToDictionary(k => k, k => cur[k]),
			removed = old.Keys.Except(cur.Keys).ToDictionary(k => k, k => old[k]),
			changed = cur.Keys.Intersect(old.Keys).Where(k => cur[k] != old[k]).ToDictionary(k => k, k => new { from = old[k], to = cur[k] })
		};
	}

	// --- site flags (gateway + site read them from SiteFlags.json)

	[HttpGet("siteflags")]
	[Perm("flags.view", "siteflags.edit")]
	public async Task<IActionResult> GetSiteFlags()
	{
		var r = await FlagsRawAsync(HttpMethod.Get, "/i1/flag-files/" + SiteFlags.File);
		if (r.status == 0) return Raw(r);
		var values = new Dictionary<string, JsonElement>();
		try { foreach (var p in JsonDocument.Parse(r.status == 200 ? r.body : "{}").RootElement.EnumerateObject()) values[p.Name] = p.Value.Clone(); } catch { }
		return Ok(new { definitions = SiteFlags.All.Select(d => new { key = d.Key, type = d.Type, group = d.Group, @default = d.Default, value = values.TryGetValue(d.Key, out var v) ? v.ToString() : null }) });
	}

	[HttpPut("siteflags")]
	[Perm("siteflags.edit")]
	public async Task<IActionResult> SaveSiteFlags([FromBody] Dictionary<string, JsonElement> values)
	{
		var obj = new JsonObject();
		foreach (var d in SiteFlags.All)
		{
			if (!values.TryGetValue(d.Key, out var v)) continue;
			if (d.Type == "bool" && v.ValueKind is JsonValueKind.True or JsonValueKind.False) obj[d.Key] = v.GetBoolean() ? "True" : "False";
			else if (d.Type == "string" && v.ValueKind == JsonValueKind.String) { var s = v.GetString()!.Trim(); if (s.Length > 500) return Bad("Text is too long."); obj[d.Key] = s; }
			else if (d.Type == "datetime" && v.ValueKind == JsonValueKind.String)
			{
				var s = v.GetString()!.Trim();
				if (s != "" && !DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out _)) return Bad("Bad value for " + d.Key + ".");
				obj[d.Key] = s;
			}
			else return Bad("Bad value for " + d.Key + ".");
		}
		var body = obj.ToJsonString();
		var before = await FlagsRawAsync(HttpMethod.Get, "/i1/flag-files/" + SiteFlags.File);
		Audit(Diff(before.status == 200 ? before.body : "{}", JsonDocument.Parse(body).RootElement));
		return Raw(await FlagsRawAsync(HttpMethod.Put, "/i1/flag-files/" + SiteFlags.File, body));
	}

	// --- deployments

	[HttpGet("deploy")]
	[Perm("deploy.view")]
	public IActionResult Deploy() => Ok(new
	{
		products = Deployments.Products.Select(p => new { key = p.Key, exe = p.Exe, current = _deploy.Current(p), versions = _deploy.Versions(p) }),
		jobs = _deploy.Jobs.Select(JobRow)
	});

	private static object JobRow(Deployments.Job j) => new { id = j.Id, product = j.Product, fileName = j.FileName, startedBy = j.StartedBy, created = j.Created, finished = j.Finished, state = j.State, version = j.Version, exeMd5 = j.ExeMd5 };

	[HttpGet("deploy/history")]
	[Perm("deploy.view")]
	public IActionResult History()
	{
		var f = Path.Combine(_deploy.Cdn, "DeployHistory.txt");
		return Ok(new { text = System.IO.File.Exists(f) ? System.IO.File.ReadAllText(f) : "" });
	}

	public class CurrentBody { public string? version { get; set; } }

	[HttpPost("deploy/{product}/current")]
	[Perm("deploy.publish")]
	public IActionResult SetCurrent(string product, [FromBody] CurrentBody b)
	{
		var p = Deployments.Find(product);
		if (p == null) return Missing("Unknown product.");
		Audit(new { before = _deploy.Current(p) });
		var err = _deploy.SetCurrent(p, b.version ?? "");
		return err == null ? Ok(new { }) : Bad(err);
	}

	[HttpDelete("deploy/{product}/{version}")]
	[Perm("deploy.publish")]
	public IActionResult DeleteVersion(string product, string version)
	{
		var p = Deployments.Find(product);
		if (p == null) return Missing("Unknown product.");
		var err = _deploy.DeleteVersion(p, version);
		return err == null ? Ok(new { }) : Bad(err);
	}

	/// <summary>
	/// Uploads a zipped build (the folder holding the exe, patched like rophix-client) and publishes it.
	/// </summary>
	[HttpPost("deploy/{product}/upload")]
	[Perm("deploy.publish")]
	[RequestSizeLimit(2L * 1024 * 1024 * 1024)]
	[RequestFormLimits(MultipartBodyLengthLimit = 2L * 1024 * 1024 * 1024)]
	public async Task<IActionResult> Upload(string product, [FromForm] IFormFile file, [FromForm] bool force = false)
	{
		var p = Deployments.Find(product);
		if (p == null) return Missing("Unknown product.");
		if (file == null || file.Length == 0) return Bad("File is required.");
		if (!file.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return Bad("Upload the build as a .zip.");
		var staging = Path.Combine(_deploy.SetupDir, "staging");
		Directory.CreateDirectory(staging);
		var zip = Path.Combine(staging, product + "-" + Guid.NewGuid().ToString("N")[..8] + ".zip");
		await using (var fs = System.IO.File.Create(zip)) await file.CopyToAsync(fs);
		var job = _deploy.Start(p, zip, file.FileName, AdminId, force);
		AuditTarget("deploy", job.Id);
		return Ok(JobRow(job));
	}

	[HttpGet("deploy/jobs/{id}")]
	[Perm("deploy.view")]
	public IActionResult Job(string id)
	{
		var j = _deploy.Get(id);
		if (j == null) return Missing("Job not found.");
		List<string> log;
		lock (j.Log) log = j.Log.ToList();
		return Ok(new { job = JobRow(j), log });
	}

	// --- client md5s game servers let in (Games appsettings GameServers:AllowedMD5Hashes, read live)

	private string GamesSettings => _config["Deploy:GamesSettings"] ?? Path.GetFullPath(Path.Combine(_env.ContentRootPath, "..", "Roblox.Games", "appsettings.json"));

	[HttpGet("deploy/allowed-md5")]
	[Perm("deploy.view")]
	public IActionResult AllowedMd5()
	{
		var root = JsonNode.Parse(System.IO.File.ReadAllText(GamesSettings));
		var list = root?["GameServers"]?["AllowedMD5Hashes"] as JsonArray;
		return Ok(new { data = list?.Select(x => x?.GetValue<string>()).Where(x => x != null) ?? Enumerable.Empty<string?>() });
	}

	public class Md5Body { public string[]? hashes { get; set; } }

	[HttpPut("deploy/allowed-md5")]
	[Perm("deploy.publish")]
	public IActionResult SaveAllowedMd5([FromBody] Md5Body b)
	{
		var hashes = (b.hashes ?? Array.Empty<string>()).Select(h => h.Trim().ToLowerInvariant()).Where(h => h != "").Distinct().ToList();
		if (hashes.Any(h => !System.Text.RegularExpressions.Regex.IsMatch(h, "^[0-9a-f]{32}$"))) return Bad("Hashes are 32 hex characters.");
		var text = System.IO.File.ReadAllText(GamesSettings);
		var root = JsonNode.Parse(text)!.AsObject();
		var gs = root["GameServers"] as JsonObject ?? new JsonObject();
		Audit(new { before = gs["AllowedMD5Hashes"]?.ToJsonString() });
		gs["AllowedMD5Hashes"] = new JsonArray(hashes.Select(h => (JsonNode)h!).ToArray());
		root["GameServers"] = gs;
		var tmp = GamesSettings + ".tmp";
		System.IO.File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
		System.IO.File.Move(tmp, GamesSettings, true);
		return Ok(new { });
	}
}
