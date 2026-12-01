using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Xml.Linq;

var builder = WebApplication.CreateBuilder(args);

// game server machine: Arbiter:Tls:Cert/Key/Ca (pem, cluster ca) = https, callers need a cluster client cert too
var arbTls = builder.Configuration["Arbiter:Tls:Cert"];
System.Security.Cryptography.X509Certificates.X509Certificate2Collection? arbCa = null;
if (!string.IsNullOrEmpty(arbTls))
{
	var pem = System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPemFile(arbTls, builder.Configuration["Arbiter:Tls:Key"]);
	var serverCert = new System.Security.Cryptography.X509Certificates.X509Certificate2(pem.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pkcs12));
	arbCa = new System.Security.Cryptography.X509Certificates.X509Certificate2Collection();
	arbCa.ImportFromPemFile(builder.Configuration["Arbiter:Tls:Ca"]!);
	builder.WebHost.ConfigureKestrel(o => o.ConfigureHttpsDefaults(h =>
	{
		h.ServerCertificate = serverCert;
		h.ClientCertificateMode = Microsoft.AspNetCore.Server.Kestrel.Https.ClientCertificateMode.RequireCertificate;
		h.ClientCertificateValidation = (cert, _, _) =>
		{
			using var chain = new System.Security.Cryptography.X509Certificates.X509Chain();
			chain.ChainPolicy.TrustMode = System.Security.Cryptography.X509Certificates.X509ChainTrustMode.CustomRootTrust;
			chain.ChainPolicy.CustomTrustStore.AddRange(arbCa);
			chain.ChainPolicy.RevocationMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck;
			return chain.Build(cert);
		};
	}));
}
builder.Logging.ClearProviders();
builder.Logging.AddConsole();

var cfg = builder.Configuration.GetSection("Arbiter");
var listenPort = cfg.GetValue("ListenPort", 64990);
var gatewayUrl = (builder.Configuration["Gateway:Url"] ?? "http://127.0.0.1:5000").TrimEnd('/'); // an instance (staging) has its own gateway port
var rccExe = cfg.GetValue("RccExe", "RCCService/RCCService.exe");
var rccDir = cfg.GetValue("RccDir", "RCCService");
var rccBasePort = cfg.GetValue("RccBasePort", 64989);
var rccArgs = cfg.GetValue("RccArgs", "-Console");
var sweepSeconds = cfg.GetValue("SweepSeconds", 30);
var maxRcc = cfg.GetValue("MaxRcc", 5);
if (maxRcc <= 0) maxRcc = Environment.ProcessorCount; // scale with cores
var queueWaitSeconds = cfg.GetValue("QueueWaitSeconds", 300);

var jobs = new ConcurrentDictionary<string, JobRec>(StringComparer.Ordinal);
var workers = new ConcurrentDictionary<int, WorkerRec>(); // port -> worker
var errors = new ConcurrentQueue<string>();
var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
var log = builder.Services.BuildServiceProvider().GetRequiredService<ILoggerFactory>().CreateLogger("arbiter");
var gate = new SemaphoreSlim(1, 1);
var pool = new object();
var spawning = 0;
var maxSpawning = Math.Max(1, cfg.GetValue("MaxConcurrentSpawns", 2)); // rcc boots are mostly waiting, two at once is fine
var recycleAfter = cfg.GetValue("RecycleAfterJobs", 400); // fresh rcc every so often, long lived ones bloat

void Err(string m, Exception? e = null)
{
	log.LogError(e, "{M}", m);
	errors.Enqueue(DateTime.UtcNow.ToString("o") + " " + m + (e == null ? "" : " :: " + e.GetType().Name + " " + e.Message + " @ " + (e.StackTrace ?? "").Split('\n').FirstOrDefault()));
	while (errors.Count > 20 && errors.TryDequeue(out _)) { }
}

string? FindRcc(out string? dir)
{
	foreach (var root in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
	{
		var d = root;
		for (var i = 0; i < 4 && d != null; i++, d = Directory.GetParent(d)?.FullName)
		{
			var exe = Path.Combine(d, rccExe);
			var rdir = Path.Combine(d, rccDir);
			if (File.Exists(exe)) { dir = rdir; return exe; }
		}
	}
	dir = null;
	return null;
}

int NextPort()
{
	var bound = new HashSet<int>();
	try
	{
		foreach (var ep in System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
			bound.Add(ep.Port);
	}
	catch { }
	var p = rccBasePort;
	var used = workers.Keys.Concat(bound).ToHashSet();
	used.Add(listenPort);
	while (used.Contains(p)) p++;
	return p;
}

void WriteProbeScripts()
{
	try
	{
		File.WriteAllText(ScriptFile("rophixwarm"),
			"local tg = game:GetService(\"ThumbnailGenerator\")\nlocal p = Instance.new(\"Part\")\np.Parent = workspace\nlocal ok = pcall(function() tg:Click(\"PNG\", 32, 32, true) end)\np:Destroy()\nif not ok then error(\"click not ready\") end\nreturn \"rophix-ok\"\n");
		File.WriteAllText(ScriptFile("rophixping"), "return \"rophix-ok\"\n");
	}
	catch (Exception e) { log.LogError(e, "probe scripts"); }
}

// soap answers HelloWorld
async Task<bool> SoapUpAsync(int port, Process proc, int seconds)
{
	for (var i = 0; i < seconds * 4 && !proc.HasExited; i++) // crashed rcc bails early
	{
		try
		{
			using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/");
			req.Content = new StringContent(
				"<?xml version=\"1.0\"?><SOAP-ENV:Envelope xmlns:SOAP-ENV=\"http://schemas.xmlsoap.org/soap/envelope/\" xmlns:ns1=\"http://rophix.lol/\"><SOAP-ENV:Body><ns1:HelloWorld></ns1:HelloWorld></SOAP-ENV:Body></SOAP-ENV:Envelope>",
				Encoding.UTF8, "text/xml");
			req.Headers.TryAddWithoutValidation("SOAPAction", "HelloWorld");
			using var cts = new CancellationTokenSource(2000);
			using var res = await http.SendAsync(req, cts.Token);
			if (res.IsSuccessStatusCode) return true;
		}
		catch { }
		await Task.Delay(250);
	}
	return false;
}

// warm-up instead of a blind 90s: run a tiny job until rcc actually answers it. render workers also click a 32x32 so the
// graphics side is initialised before the first real render. capped at the old 90s, after that it's used as before
async Task<bool> ProbeAsync(int port, Process proc, bool render)
{
	var type = render ? "rophixwarm" : "rophixping"; // written once at startup (WriteProbeScripts), two spawns racing on the file broke one
	var until = DateTime.UtcNow.AddSeconds(90);
	await Task.Delay(1500);
	while (DateTime.UtcNow < until && !proc.HasExited)
	{
		var id = Guid.NewGuid().ToString();
		try
		{
			var res = await SendAsync(port, "OpenJob", WrapOpen("OpenJob", id, 60, OpenJson(id, type, new List<object?>(), "ExecuteScript")));
			if (res.Contains("rophix-ok", StringComparison.Ordinal))
			{
				await CloseJobOnly(port, id);
				return true;
			}
			await CloseJobOnly(port, id);
		}
		catch { }
		await Task.Delay(2000);
	}
	return false;
}

// first avatar render in a fresh rcc builds the rig + loads the base character assets (~4s), do a throwaway one
// before the worker takes real jobs so nobody waits on it
async Task WarmAvatarAsync(int port)
{
	var id = Guid.NewGuid().ToString();
	var type = new string(id.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
	try
	{
		var src = AvatarScript(SpecOf(null), 64, 64, false, "png");
		await File.WriteAllTextAsync(ScriptFile(type), "_G.__rophix = nil\nlocal __r = table.pack(pcall(function()\n" + src + "\nend))\n_G.__rophix = __r\nif __r[1] then return unpack(__r, 2, __r.n) end\nerror(__r[2], 0)\n");
		var res = await SendAsync(port, "OpenJob", WrapOpen("OpenJob", id, 120, OpenJson(id, type, new List<object?>(), "ExecuteScript")));
		if (!IsFault(res) && !res.Contains("<ns1:value>", StringComparison.Ordinal)) await PollResultAsync(port, id);
	}
	catch { } // warm-up only, worker is usable either way
	await CloseJobOnly(port, id);
	DropScript(type);
}

async Task CloseJobOnly(int port, string id)
{
	try
	{
		await SendAsync(port, "CloseJob",
			"<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
			"<SOAP-ENV:Envelope xmlns:SOAP-ENV=\"http://schemas.xmlsoap.org/soap/envelope/\" xmlns:ns1=\"http://rophix.lol/\">" +
			"<SOAP-ENV:Body><ns1:CloseJob><ns1:jobID>" + id + "</ns1:jobID><ns1:job><ns1:id>" + id +
			"</ns1:id></ns1:job></ns1:CloseJob></SOAP-ENV:Body></SOAP-ENV:Envelope>");
	}
	catch { }
}

async Task<WorkerRec?> SpawnAsync()
{
	WorkerRec w;
	// lock only covers picking a port + starting the process, warm-up runs in parallel with other spawns
	await gate.WaitAsync();
	try
	{
		if (workers.Count >= maxRcc) return null;
		var exe = FindRcc(out var dir);
		if (exe == null || dir == null) { log.LogError("rcc exe not found"); return null; }
		var port = NextPort();
		var proc = Process.Start(new ProcessStartInfo(exe, $"-port {port} {rccArgs}")
		{
			WorkingDirectory = dir,
			UseShellExecute = false,
			CreateNoWindow = true, // no console window flashing up for every rcc
			WindowStyle = ProcessWindowStyle.Hidden
		});
		if (proc == null) return null;
		w = new WorkerRec(port, proc);
		workers[port] = w;
		log.LogInformation("rcc worker pid {Pid} on {Port}", proc.Id, port);
	}
	finally { gate.Release(); }
	var t0 = DateTime.UtcNow;
	try
	{
		if (!await SoapUpAsync(w.Port, w.Proc, 30)) throw new Exception("soap never came up");
		await ProbeAsync(w.Port, w.Proc, true);
	}
	catch (Exception e)
	{
		// never leave a half warmed rcc around, it would count as warming forever
		log.LogError("worker on {Port} failed to warm: {M}", w.Port, e.Message);
		try { w.Proc.Kill(); } catch { }
		workers.TryRemove(w.Port, out _);
		return null;
	}
	await WarmAvatarAsync(w.Port);
	if (!w.Alive) { workers.TryRemove(w.Port, out _); return null; }
	w.Ready = true;
	log.LogInformation("worker on {Port} ready in {Sec}s", w.Port, (int)(DateTime.UtcNow - t0).TotalSeconds);
	return w;
}

// claim under lock, two callers never get the same rcc. fewest jobs first so caches spread
WorkerRec? Reserve(string id)
{
	lock (pool)
	{
		var w = workers.Values.Where(x => x.Ready && x.Alive && x.JobId == null && !x.Retire).OrderBy(x => x.Jobs).FirstOrDefault();
		if (w != null) w.JobId = id;
		return w;
	}
}

// grow pool in bg so waiters still grab whatever frees up first. a couple can warm at once
void Grow()
{
	if (workers.Count >= maxRcc) return;
	if (Interlocked.Increment(ref spawning) > maxSpawning) { Interlocked.Decrement(ref spawning); return; }
	_ = Task.Run(async () =>
	{
		try { await SpawnAsync(); }
		catch (Exception e) { Err("spawn failed", e); }
		finally { Interlocked.Decrement(ref spawning); }
	});
}

// one rcc does one job, the rest wait in line
async Task<WorkerRec?> AcquireAsync(string id)
{
	var deadline = DateTime.UtcNow.AddSeconds(queueWaitSeconds);
	while (true)
	{
		var w = Reserve(id);
		if (w != null) return w;
		Grow();
		if (DateTime.UtcNow >= deadline) return null;
		await Task.Delay(100);
	}
}

void Release(WorkerRec w)
{
	if (!w.Alive) workers.TryRemove(w.Port, out _);
	w.Jobs++;
	w.JobId = null;
}

(List<object?> args, string source, string name) ScriptOf(string xml)
{
	var args = new List<object?>();
	string source = "", name = "Script";
	try
	{
		var doc = XDocument.Parse(xml);
		var script = doc.Descendants().FirstOrDefault(d => d.Name.LocalName == "script"
			&& d.Elements().Any(e => e.Name.LocalName == "script"));
		if (script != null)
		{
			name = script.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value ?? name;
			source = script.Elements().FirstOrDefault(e => e.Name.LocalName == "script")?.Value ?? "";
			foreach (var lv in script.Descendants().Where(d => d.Name.LocalName == "LuaValue"))
			{
				var t = lv.Elements().FirstOrDefault(e => e.Name.LocalName == "type")?.Value;
				var v = lv.Elements().FirstOrDefault(e => e.Name.LocalName == "value")?.Value ?? "";
				args.Add(t switch
				{
					"1" => v == "true" || v == "1",
					"3" => double.TryParse(v, out var d) ? d : 0.0,
					_ => v
				});
			}
		}
	}
	catch { }
	return (args, source, name);
}

string OpenOk(string id) =>
	"<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
	"<SOAP-ENV:Envelope xmlns:SOAP-ENV=\"http://schemas.xmlsoap.org/soap/envelope/\" xmlns:ns1=\"http://rophix.lol/\">" +
	"<SOAP-ENV:Body><ns1:OpenJobResponse><ns1:OpenJobResult>" +
	$"<ns1:id>{System.Security.SecurityElement.Escape(id)}</ns1:id>" +
	"</ns1:OpenJobResult></ns1:OpenJobResponse></SOAP-ENV:Body></SOAP-ENV:Envelope>";

WorkerRec? Owner(string jobId)
{
	foreach (var w in workers.Values)
		if (w.JobId == jobId) return w;
	return null;
}

async Task<string> SendAsync(int port, string action, string xml)
{
	// rcc wants our base namespace, not roblox.com
	xml = xml.Replace("\"http://roblox.com/\"", "\"http://rophix.lol/\"");
	using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/");
	req.Content = new StringContent(xml, Encoding.UTF8, "text/xml");
	req.Headers.TryAddWithoutValidation("SOAPAction", action);
	using var res = await http.SendAsync(req);
	return await res.Content.ReadAsStringAsync();
}

string? Val(string xml, params string[] names)
{
	try
	{
		var doc = XDocument.Parse(xml);
		foreach (var n in names)
		{
			var el = doc.Descendants().FirstOrDefault(d => d.Name.LocalName == n);
			if (el != null) return el.Value;
		}
	}
	catch { }
	return null;
}

string Fault(string msg) =>	"<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
	"<SOAP-ENV:Envelope xmlns:SOAP-ENV=\"http://schemas.xmlsoap.org/soap/envelope/\">" +
	"<SOAP-ENV:Body><SOAP-ENV:Fault>" +
	$"<faultstring>{System.Security.SecurityElement.Escape(msg)}</faultstring>" +
	"</SOAP-ENV:Fault></SOAP-ENV:Body></SOAP-ENV:Envelope>";

bool IsFault(string res) => res.Contains(":Fault", StringComparison.Ordinal) || res.Contains("faultstring", StringComparison.Ordinal);

string NormId(string? id) =>
	Guid.TryParse(id, out var g) && g != Guid.Empty ? g.ToString() : Guid.NewGuid().ToString(); // job ids are uuids

// asks the job for what its render script parked in _G, every 500ms until it shows up (2 min cap)
async Task<string?> PollResultAsync(int port, string id)
{
	const string poll = "rophixpoll";
	var pf = ScriptFile(poll);
	if (!File.Exists(pf))
		await File.WriteAllTextAsync(pf,
			"local r = _G.__rophix\n" +
			"if not r then return \"__pending\" end\n" +
			"if not r[1] then return \"__error\", tostring(r[2]) end\n" +
			"return unpack(r, 2, r.n)\n");
	var xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
		"<SOAP-ENV:Envelope xmlns:SOAP-ENV=\"http://schemas.xmlsoap.org/soap/envelope/\" xmlns:ns1=\"http://rophix.lol/\">" +
		$"<SOAP-ENV:Body><ns1:Execute><ns1:jobID>{System.Security.SecurityElement.Escape(id)}</ns1:jobID>" +
		"<ns1:script><ns1:name>Poll</ns1:name><ns1:script><![CDATA[" + OpenJson(id, poll, new List<object?>(), "ExecuteScript") +
		"]]></ns1:script></ns1:script></ns1:Execute></SOAP-ENV:Body></SOAP-ENV:Envelope>";
	var until = DateTime.UtcNow.AddMinutes(2);
	var started = DateTime.UtcNow;
	while (DateTime.UtcNow < until)
	{
		await Task.Delay(DateTime.UtcNow - started < TimeSpan.FromSeconds(3) ? 100 : 300); // most renders land in the first seconds
		string r;
		try { r = await SendAsync(port, "Execute", xml); }
		catch { return null; } // worker died
		if (IsFault(r)) return r;
		if (r.Contains(">__pending<", StringComparison.Ordinal)) continue;
		if (r.Contains(">__error<", StringComparison.Ordinal)) { Err("render script error: " + r); return null; }
		return r;
	}
	Err("render " + id + " never finished");
	return null;
}

string ScriptFile(string type)
{
	FindRcc(out var dir);
	return Path.Combine(dir ?? rccDir, "internalscripts", "scripts", type + ".lua");
}

void DropScript(string type)
{
	try { File.Delete(ScriptFile(type)); } catch { }
}

async Task CloseRemote(WorkerRec w, string id, string? type = null)
{
	try
	{
		await SendAsync(w.Port, "CloseJob",
			"<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
			"<SOAP-ENV:Envelope xmlns:SOAP-ENV=\"http://schemas.xmlsoap.org/soap/envelope/\" xmlns:ns1=\"http://rophix.lol/\">" +
			"<SOAP-ENV:Body><ns1:CloseJob><ns1:jobID>" + System.Security.SecurityElement.Escape(id) +
			"</ns1:jobID><ns1:job><ns1:id>" + System.Security.SecurityElement.Escape(id) +
			"</ns1:id></ns1:job></ns1:CloseJob></SOAP-ENV:Body></SOAP-ENV:Envelope>");
	}
	catch { }
	DropScript(type ?? new string(id.Where(c => char.IsLetterOrDigit(c)).ToArray()).ToLowerInvariant());
	w.JobId = null;
}

string OpenJson(string id, string type, List<object?> args, string mode)
{
	var sb = new StringBuilder();
	sb.Append("{\"Mode\":\"").Append(mode).Append("\",\"JobID\":\"").Append(id).Append("\",\"Settings\":{\"PlaceId\":1000000,\"Type\":\"").Append(type).Append("\",\"Arguments\":[");
	for (var i = 0; i < args.Count; i++)
	{
		if (i > 0) sb.Append(',');
		sb.Append(args[i] switch
		{
			bool b => b ? "true" : "false",
			double d => d.ToString(System.Globalization.CultureInfo.InvariantCulture),
			long l => l.ToString(),
			int n => n.ToString(),
			_ => System.Text.Json.JsonSerializer.Serialize(args[i]?.ToString() ?? "")
		});
	}
	sb.Append("]}}");
	return sb.ToString();
}

string WrapOpen(string action, string id, double exp, string json) =>
	"<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
	"<SOAP-ENV:Envelope xmlns:SOAP-ENV=\"http://schemas.xmlsoap.org/soap/envelope/\" xmlns:ns1=\"http://rophix.lol/\">" +
	"<SOAP-ENV:Body><ns1:" + action + "><ns1:job>" +
	$"<ns1:id>{System.Security.SecurityElement.Escape(id)}</ns1:id>" +
	$"<ns1:expirationInSeconds>{exp.ToString(System.Globalization.CultureInfo.InvariantCulture)}</ns1:expirationInSeconds>" +
	"<ns1:category>0</ns1:category><ns1:cores>1</ns1:cores>" +
	"</ns1:job><ns1:script><ns1:name>GameStart</ns1:name><ns1:script><![CDATA[" +
	json.Replace("]]>", "]] >") +
	"]]></ns1:script></ns1:script></ns1:" + action + "></SOAP-ENV:Body></SOAP-ENV:Envelope>";

// lease sweeper frees workers
var timer = new PeriodicTimer(TimeSpan.FromSeconds(sweepSeconds));
_ = Task.Run(async () =>
{
	while (await timer.WaitForNextTickAsync())
	{
		foreach (var (port, w) in workers)
		{
			if (!w.Alive) // dead worker drops its job and slot
			{
				workers.TryRemove(port, out _);
				if (w.JobId != null) jobs.TryRemove(w.JobId, out _);
				log.LogInformation("dropped dead worker on {Port}", port);
			}
		}
		foreach (var (id, rec) in jobs)
		{
			if (rec.Expires <= DateTime.UtcNow && jobs.TryRemove(id, out _))
			{
				var w = Owner(id);
				if (w != null) await CloseRemote(w, id);
				log.LogInformation("swept expired job {Id}", id);
			}
		}
	}
});

var app = builder.Build();

// every caller (games, thumbnails, admin) sends Arbiter:Key; this runs lua inside rcc, so nothing gets in without it,
// not even other processes on this machine (a game's HttpService can reach loopback). /health stays open for rphx
var arbiterKey = builder.Configuration["Arbiter:Key"] ?? "";
if (arbiterKey.Length < 32) log0("Arbiter:Key is missing or short, every call except /health will be refused");
app.Use(async (ctx, next) =>
{
	if (ctx.Request.Path.Equals("/health", StringComparison.OrdinalIgnoreCase)) { await next(); return; }
	var got = ctx.Request.Headers["X-Arbiter-Key"].ToString();
	var ok = arbiterKey.Length >= 32 && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
		Encoding.UTF8.GetBytes(got), Encoding.UTF8.GetBytes(arbiterKey));
	if (!ok) { ctx.Response.StatusCode = 403; return; }
	await next();
});
static void log0(string m) => Console.Error.WriteLine("[arbiter] " + m);

// leftovers from a killed arbiter hold our ports
{
	var exe = FindRcc(out var rdir);
	if (exe != null)
	{
		var full = Path.GetFullPath(exe);
		foreach (var p in Process.GetProcessesByName("RCCService"))
		{
			try
			{
				if (string.Equals(p.MainModule?.FileName, full, StringComparison.OrdinalIgnoreCase))
				{
					p.Kill();
					log.LogInformation("killed stale rcc pid {Pid}", p.Id);
				}
			}
			catch { }
		}
	}
	if (rdir != null)
	{
		// orphaned per-job scripts, named by stripped guid
		var sdir = Path.Combine(rdir, "internalscripts", "scripts");
		if (Directory.Exists(sdir))
			foreach (var f in Directory.GetFiles(sdir, "*.lua"))
				if (System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileNameWithoutExtension(f), "^[0-9a-f]{32}$"))
					try { File.Delete(f); } catch { }
	}
}

WriteProbeScripts();

// keep MinWarm idle ready workers (busy ones don't count) so a burst of renders never waits on a cold boot.
// worn out workers get retired once a replacement is idle
var minWarm = Math.Min(maxRcc, cfg.GetValue("MinWarm", 2));
_ = Task.Run(async () =>
{
	await Task.Delay(2000);
	while (true)
	{
		try
		{
			var live = workers.Values.Where(w => w.Alive).ToList();
			var idle = live.Count(w => w.Ready && w.JobId == null && !w.Retire);
			var warming = live.Count(w => !w.Ready);
			if (idle + warming < minWarm) Grow();
			foreach (var w in live.Where(w => w.Ready && w.JobId == null && !w.Retire && w.Jobs >= recycleAfter))
			{
				if (idle <= 1) break; // keep one around while the replacement warms
				w.Retire = true;
				idle--;
				log.LogInformation("recycling worker on {Port} after {Jobs} jobs", w.Port, w.Jobs);
				try { w.Proc.Kill(); } catch { }
				workers.TryRemove(w.Port, out _);
			}
		}
		catch (Exception e) { log.LogError(e, "prewarm failed"); }
		await Task.Delay(1000);
	}
});

app.MapGet("/health", () => Results.Json(new
{
	workers = workers.Values.Select(w => new { port = w.Port, job = w.JobId, alive = w.Alive, ready = w.Ready, jobs = w.Jobs }).ToList(),
	jobs = jobs.Count,
	max = maxRcc,
	errors = errors.ToList()
}));

async Task<System.Text.Json.JsonElement?> FetchAvatarAsync(long userId)
{
	try
	{
		using var req = new HttpRequestMessage(HttpMethod.Get, gatewayUrl + "/v1/users/" + userId + "/avatar?includeDefaultClothing=true"); // placeholder shirt/pants like 2021 renders
		req.Headers.TryAddWithoutValidation("Host", "avatar.rophix.lol");
		using var res = await http.SendAsync(req);
		if (!res.IsSuccessStatusCode) return null;
		return await System.Text.Json.JsonSerializer.DeserializeAsync<System.Text.Json.JsonElement>(
			await res.Content.ReadAsStreamAsync());
	}
	catch { return null; }
}

async Task<System.Text.Json.JsonElement?> FetchOutfitAsync(long outfitId)
{
	try
	{
		using var req = new HttpRequestMessage(HttpMethod.Get, gatewayUrl + "/v1/outfits/" + outfitId + "/details");
		req.Headers.TryAddWithoutValidation("Host", "avatar.rophix.lol");
		using var res = await http.SendAsync(req);
		if (!res.IsSuccessStatusCode) return null;
		return await System.Text.Json.JsonSerializer.DeserializeAsync<System.Text.Json.JsonElement>(
			await res.Content.ReadAsStreamAsync());
	}
	catch { return null; }
}

AvatarSpec SpecOf(System.Text.Json.JsonElement? avatar)
{
	var colors = new Dictionary<string, int>
	{
		["headColorId"] = 24, ["torsoColorId"] = 23, ["leftArmColorId"] = 24,
		["rightArmColorId"] = 24, ["leftLegColorId"] = 26, ["rightLegColorId"] = 26
	};
	var scales = new Dictionary<string, double>
	{
		["height"] = 1, ["width"] = 1, ["head"] = 1, ["depth"] = 1, ["proportion"] = 0, ["bodyType"] = 0
	};
	var assets = new List<(long Id, int Type)>();
	var rig = "R15";
	if (avatar is { } a)
	{
		if (a.TryGetProperty("playerAvatarType", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.String &&
			t.GetString() == "R6") rig = "R6";
		if (a.TryGetProperty("bodyColors", out var bc) && bc.ValueKind == System.Text.Json.JsonValueKind.Object)
			foreach (var p in bc.EnumerateObject())
				if (colors.ContainsKey(p.Name) && p.Value.ValueKind == System.Text.Json.JsonValueKind.Number) colors[p.Name] = p.Value.GetInt32();
		// avatars say scales, outfits say scale
		if ((a.TryGetProperty("scales", out var sc) || a.TryGetProperty("scale", out sc)) && sc.ValueKind == System.Text.Json.JsonValueKind.Object)
			foreach (var p in sc.EnumerateObject())
				if (scales.ContainsKey(p.Name) && p.Value.ValueKind == System.Text.Json.JsonValueKind.Number) scales[p.Name] = p.Value.GetDouble();
		if (a.TryGetProperty("assets", out var arr) && arr.ValueKind == System.Text.Json.JsonValueKind.Array)
			foreach (var x in arr.EnumerateArray())
			{
				if (!x.TryGetProperty("id", out var id) || id.ValueKind != System.Text.Json.JsonValueKind.Number) continue;
				var tid = x.TryGetProperty("assetType", out var at) && at.ValueKind == System.Text.Json.JsonValueKind.Object &&
					at.TryGetProperty("id", out var ti) && ti.ValueKind == System.Text.Json.JsonValueKind.Number ? ti.GetInt32() : 0;
				assets.Add((id.GetInt64(), tid));
			}
	}
	return new AvatarSpec(rig, colors, scales, assets);
}

// asset type -> HumanoidDescription prop
string? DescProp(int type) => type switch
{
	2 => "GraphicTShirt", 11 => "Shirt", 12 => "Pants", 17 => "Head", 18 => "Face",
	27 => "Torso", 28 => "RightArm", 29 => "LeftArm", 30 => "LeftLeg", 31 => "RightLeg",
	8 => "HatAccessory", 41 => "HairAccessory", 42 => "FaceAccessory", 43 => "NeckAccessory",
	44 => "ShouldersAccessory", 45 => "FrontAccessory", 46 => "BackAccessory", 47 => "WaistAccessory",
	_ => null
};

// builds `char` (+ player, desc) from an avatar spec, shared by stills, 3d and animated manifests.
// yields (CreateHumanoidModelFromDescription, LoadAsset, wait) are fine, RenderAsync polls the parked result
void AppendCharacter(StringBuilder sb, AvatarSpec s)
{
	var inv = System.Globalization.CultureInfo.InvariantCulture;
	double Cl(string n, double lo, double hi) => Math.Max(lo, Math.Min(hi, s.Scales[n]));
	sb.Append($"local RIG = Enum.HumanoidRigType.{(s.Rig == "R6" ? "R6" : "R15")}\n");
	sb.Append("local players = game:GetService(\"Players\")\n");
	sb.Append("local player = players:CreateLocalPlayer(0)\n");
	sb.Append("local desc = Instance.new(\"HumanoidDescription\")\n");
	foreach (var (prop, key) in new[] { ("HeadColor", "headColorId"), ("TorsoColor", "torsoColorId"),
		("LeftArmColor", "leftArmColorId"), ("RightArmColor", "rightArmColorId"),
		("LeftLegColor", "leftLegColorId"), ("RightLegColor", "rightLegColorId") })
		sb.Append($"desc.{prop} = BrickColor.new({s.Colors[key]}).Color\n");
	sb.Append($"desc.HeightScale = {Cl("height", 0.9, 1.05).ToString(inv)}\n");
	sb.Append($"desc.WidthScale = {Cl("width", 0.7, 1).ToString(inv)}\n");
	sb.Append($"desc.HeadScale = {Cl("head", 0.95, 1).ToString(inv)}\n");
	sb.Append($"desc.DepthScale = {Cl("depth", 0.9, 1).ToString(inv)}\n");
	sb.Append($"desc.ProportionScale = {Cl("proportion", 0, 1).ToString(inv)}\n");
	sb.Append($"desc.BodyTypeScale = {Cl("bodyType", 0, 1).ToString(inv)}\n");
	var accs = new Dictionary<string, List<long>>();
	var gear = new List<long>();
	foreach (var (id, type) in s.Assets)
	{
		if (type == 19) { gear.Add(id); continue; }
		var prop = DescProp(type);
		if (prop == null) continue;
		if (prop.EndsWith("Accessory"))
		{
			if (!accs.TryGetValue(prop, out var l)) accs[prop] = l = new();
			l.Add(id);
		}
		else sb.Append($"desc.{prop} = {id}\n");
	}
	foreach (var (prop, ids) in accs)
		sb.Append($"desc.{prop} = \"{string.Join(",", ids)}\"\n"); // accessories are csv
	sb.Append(
		// LoadCharacterWithHumanoidDescription takes no rig arg, the model builder does
		"local char\n" +
		"local ok = pcall(function() char = players:CreateHumanoidModelFromDescription(desc, RIG) end)\n" +
		"if ok and char then\n" +
		"	char.Name = \"Player\"\n" +
		"	char.Parent = workspace\n" +
		"	pcall(function() player.Character = char end)\n" +
		"else\n" +
		"	pcall(function() game:GetService(\"StarterPlayer\").GameSettingsAvatar = RIG == Enum.HumanoidRigType.R6 and Enum.GameAvatarType.R6 or Enum.GameAvatarType.R15 end)\n" +
		"	player:LoadCharacterWithHumanoidDescription(desc)\n" +
		"	char = player.Character\n" +
		"end\n");
	if (gear.Count > 0)
		sb.Append(
			$"for _, id in ipairs({{{string.Join(",", gear)}}}) do\n" +
			"	pcall(function()\n" +
			"		local m = game:GetService(\"InsertService\"):LoadAsset(id)\n" +
			"		for _, t in ipairs(m:GetChildren()) do if t:IsA(\"Tool\") then t.Parent = char end end\n" +
			"	end)\n" +
			"end\n" +
			"if char and RIG == Enum.HumanoidRigType.R6 and char:FindFirstChildOfClass(\"Tool\") then\n" +
			"	pcall(function() char.Torso[\"Right Shoulder\"].CurrentAngle = math.rad(90) end)\n" + // arm out like stock Avatar.lua
			"elseif char and char:FindFirstChildOfClass(\"Tool\") then\n" +
			// r15 has no CurrentAngle and no animator running, bend the shoulder itself, grip follows the hand
			"	pcall(function() local m = char.RightUpperArm.RightShoulder m.C0 = m.C0 * CFrame.Angles(math.rad(90), 0, 0) end)\n" +
			"end\n");
}

// rcc AvatarAnimation.lua (2021 animation and animation pack thumbs): middle keyframe pose on our R15 mannequin, tinted
string AvatarAnimationScript(string assetUrl, string baseUrl, int w, int h, int tint)
{
	var src = StockScript("AvatarAnimation", "", baseUrl, "png", w, h, assetUrl).Replace("\r\n", "\n");
	const string load = "local player = game:GetService(\"Players\"):CreateLocalPlayer(0)\nplayer.CharacterAppearance = characterAppearanceUrl\nplayer:LoadCharacterBlocking()\n";
	if (!src.Contains(load)) throw new Exception("AvatarAnimation.lua changed, character block not found");
	var spec = SpecOf(null);
	foreach (var k in spec.Colors.Keys.ToList()) spec.Colors[k] = tint;
	var sb = new StringBuilder();
	AppendCharacter(sb, spec with { Rig = "R15" });
	sb.Append("if char then local hm = char:FindFirstChildOfClass(\"Humanoid\") if hm then hm.DisplayDistanceType = Enum.HumanoidDisplayDistanceType.None end end\n");
	sb.Append("player = { Character = char }\n"); // the script only reads player.Character
	src = src.Replace(load, sb.ToString());
	// bare keyframe sequences (and a top level Animation) have no children for getAnimations to find
	const string loaded = "ThumbnailGenerator:AddProfilingCheckpoint(\"AnimationsLoaded\")";
	if (!src.Contains(loaded)) throw new Exception("AvatarAnimation.lua changed, AnimationsLoaded not found");
	return src.Replace(loaded,
		"if #keyframes == 0 then\n" +
		"\tfor _, o in pairs(animationObjects) do\n" +
		"\t\tlocal kfs = o:IsA(\"KeyframeSequence\") and o or (o:IsA(\"Animation\") and KeyframeSequenceProvider:GetKeyframeSequence(o.AnimationId)) or nil\n" +
		"\t\tif kfs then for _, k in pairs(kfs:GetKeyframes()) do table.insert(keyframes, k) end end\n" +
		"\tend\n" +
		"end\n" + loaded);
}

// rcc AnimationSilhouette.lua (2021 grey emote thumbs). the stock script dresses roblox bundle 401 (rthro), ours is
// 515 Mannequin Blocky (imported, off sale). bare keyframe sequences work too, the camera defaults come from silhouette.json
string SilhouetteScript(string assetUrl, string baseUrl, int w, int h, SilhouetteCamera c)
{
	static string N(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
	var src = StockScript("AnimationSilhouette", assetUrl, baseUrl, w, h, c.Color).Replace("\r\n", "\n");
	string Swap(string s, string from, string to)
	{
		if (!s.Contains(from)) throw new Exception("AnimationSilhouette.lua changed, missing: " + from);
		return s.Replace(from, to);
	}
	src = Swap(src, "local bundleId = 401 -- Default is Alexandra Ninniflip", "local bundleId = 515 -- Mannequin Blocky");
	src = Swap(src, "KeyframeSequenceProvider:GetKeyframeSequence(emoteAnim.AnimationId)",
		"(emoteAnim:IsA(\"KeyframeSequence\") and emoteAnim or KeyframeSequenceProvider:GetKeyframeSequence(emoteAnim.AnimationId))");
	// fov is a default (emotes that set ThumbnailFieldOfView keep theirs), zoom and offsets go on top of the emote's own values
	src = Swap(src, "local fieldOfView = 20\n", "local fieldOfView = " + N(c.Fov) + "\n");
	src = Swap(src, "local rotationDegrees = 0\n",
		"thumbnailZoom = thumbnailZoom * " + N(c.Zoom) + "\n" +
		"horizontalOffset = horizontalOffset + " + N(c.OffsetX) + "\n" +
		"verticalOffset = verticalOffset + " + N(c.OffsetY) + "\n" +
		"local rotationDegrees = 0\n");
	// orbit the camera: yaw around up, then pitch around the camera's right. the camera aims along the root, so turning the root does nothing
	src = Swap(src, "    local thumbnailCamera = Instance.new(\"Camera\")",
		"    lookVector = CFrame.fromAxisAngle(Vector3.new(0, 1, 0), math.rad(" + N(c.Yaw) + ")):VectorToWorldSpace(lookVector)\n" +
		"    local camRight = lookVector:Cross(Vector3.new(0, 1, 0))\n" +
		"    if camRight.Magnitude > 0.001 then lookVector = CFrame.fromAxisAngle(camRight.Unit, math.rad(" + N(c.Pitch) + ")):VectorToWorldSpace(lookVector) end\n" +
		"    local thumbnailCamera = Instance.new(\"Camera\")");
	// without this ClickSilhouette shoots from rcc's default camera and the script's framing is ignored
	src = Swap(src, "createThumbnailCamera(bundleCharacter)\n",
		"createThumbnailCamera(bundleCharacter)\nworkspace.CurrentCamera = bundleCharacter:FindFirstChild(\"ThumbnailCamera\")\n");
	return src;
}

// rcc AnimationManifest.lua (2021 animated 3d thumbnails), our character instead of CharacterAppearance / roblox bundles
string AnimatedManifestScript(AvatarSpec spec, string baseUrl, string animationUrl)
{
	var src = StockScript("AnimationManifest", baseUrl, "", animationUrl).Replace("\r\n", "\n") // rcc scripts ship with crlf
		// assets can also be a bare KeyframeSequence instead of an Animation pointing at one
		.Replace("local animations = {}", "local animations = {}\nlocal directKfs = nil\nfor _, o in pairs(animationObjects) do if o:IsA(\"KeyframeSequence\") then directKfs = o end end")
		.Replace("local keyframeSequence = KeyframeSequenceProvider:GetKeyframeSequence(animationId)", "local keyframeSequence = directKfs or KeyframeSequenceProvider:GetKeyframeSequence(animationId)")
		// one bad part export (empty/odd obj) used to kill the whole render, skip it instead
		.Replace("local decodedPartObj = game:GetService(\"HttpService\"):JSONDecode(val)", "local okPart, decodedPartObj = pcall(function() return game:GetService(\"HttpService\"):JSONDecode(val) end)\n\tif not okPart then print(\"skip part \" .. tostring(key) .. \": \" .. tostring(val):sub(1, 200)) decodedPartObj = {} end");
	const string from = "local character\n\nif bundleId then";
	const string to = "PlayerCharacterLoaded\")\nend";
	var a = src.IndexOf(from);
	var b = a < 0 ? -1 : src.IndexOf(to, a);
	if (a < 0 || b < 0) throw new Exception("AnimationManifest.lua changed, character block not found");
	b += to.Length;
	var sb = new StringBuilder();
	sb.Append("local character = (function()\n");
	// 2021 emotes and animation packs only play on R15, gear stays off (held tool bends the arm)
	AppendCharacter(sb, spec with { Rig = "R15", Assets = spec.Assets.Where(a => a.Type != 19).ToList() });
	sb.Append("if char then local hm = char:FindFirstChildOfClass(\"Humanoid\") if hm then hm.DisplayDistanceType = Enum.HumanoidDisplayDistanceType.None end end\n");
	sb.Append("return char\nend)()\n");
	return src.Substring(0, a) + sb.ToString() + src.Substring(b);
}

string AvatarScript(AvatarSpec s, int w, int h, bool head, string format)
{
	var inv = System.Globalization.CultureInfo.InvariantCulture;
	double Cl(string n, double lo, double hi) => Math.Max(lo, Math.Min(hi, s.Scales[n]));
	var fmt = format == "obj" ? "obj" : "png";
	var sb = new StringBuilder();
	sb.Append("-- avatar render\n");
	sb.Append("pcall(function() game:GetService(\"ContentProvider\"):SetBaseUrl(\"https://www.rophix.lol\") end)\n");
	sb.Append("game:GetService(\"ScriptContext\").ScriptsDisabled = true\n");
	AppendCharacter(sb, s);
	sb.Append(
		"if char then\n" +
		"	local hm = char:FindFirstChildOfClass(\"Humanoid\")\n" +
		"	if hm then pcall(function() hm.DisplayDistanceType = Enum.HumanoidDisplayDistanceType.None end) end\n" + // no name tag when the camera gets close
		"	local function paint(n, id) local p = char:FindFirstChild(n) if p and p:IsA(\"BasePart\") then p.BrickColor = BrickColor.new(id) end end\n" +
		$"	paint(\"Head\", {s.Colors["headColorId"]})\n" +
		$"	for _, n in ipairs({{\"Torso\",\"UpperTorso\",\"LowerTorso\"}}) do paint(n, {s.Colors["torsoColorId"]}) end\n" +
		$"	for _, n in ipairs({{\"Left Arm\",\"LeftUpperArm\",\"LeftLowerArm\",\"LeftHand\"}}) do paint(n, {s.Colors["leftArmColorId"]}) end\n" +
		$"	for _, n in ipairs({{\"Right Arm\",\"RightUpperArm\",\"RightLowerArm\",\"RightHand\"}}) do paint(n, {s.Colors["rightArmColorId"]}) end\n" +
		$"	for _, n in ipairs({{\"Left Leg\",\"LeftUpperLeg\",\"LeftLowerLeg\",\"LeftFoot\"}}) do paint(n, {s.Colors["leftLegColorId"]}) end\n" +
		$"	for _, n in ipairs({{\"Right Leg\",\"RightUpperLeg\",\"RightLowerLeg\",\"RightFoot\"}}) do paint(n, {s.Colors["rightLegColorId"]}) end\n" +
		"end\n" +
		$"local W, H = {w}, {h}\n" +
		$"local HEADSHOT = {(head ? "true" : "false")}\n" +
		"local tg = game:GetService(\"ThumbnailGenerator\")\n" +
		"pcall(function() tg.GraphicsMode = 2 end)\n" +
		"local cp = game:GetService(\"ContentProvider\")\n" +
		// stills never play Animate, its ~20 animations were half the preload time. keep its pose animation first:
		// 2021 Avatar_R15_Action.lua stands r15 in the equipped pose, else roblox's ActionPose (532421348)
		"local poseId = \"rbxassetid://532421348\"\n" +
		"if char then local an = char:FindFirstChild(\"Animate\") if an then\n" +
		"	local pv = an:FindFirstChild(\"Pose\") or an:FindFirstChild(\"pose\")\n" +
		"	local pa = pv and pv:FindFirstChildOfClass(\"Animation\")\n" +
		"	if pa and pa.AnimationId ~= \"\" then poseId = pa.AnimationId end\n" +
		"	an:Destroy()\n" +
		"end end\n" +
		"local phm = char and char:FindFirstChildOfClass(\"Humanoid\")\n" +
		"if not HEADSHOT and phm and phm.RigType == Enum.HumanoidRigType.R15 then pcall(function()\n" +
		"	local kf = game:GetService(\"KeyframeSequenceProvider\"):GetKeyframeSequence(poseId):GetKeyframes()[1]\n" +
		"	local function joint(p0, p1) for _, o in pairs(p1:GetChildren()) do if o:IsA(\"Motor6D\") and o.Part0 == p0 then return o end end end\n" +
		"	local function apply(parent, pose)\n" +
		"		if parent then\n" +
		"			local a, b = char:FindFirstChild(parent.Name), char:FindFirstChild(pose.Name)\n" +
		"			local j = a and b and joint(a, b)\n" +
		"			if j and pose.Weight ~= 0 then j.C1 = pose.CFrame:inverse() + j.C1.p end\n" +
		"		end\n" +
		"		for _, sub in pairs(pose:GetSubPoses()) do apply(pose, sub) end\n" +
		"	end\n" +
		"	for _, p in pairs(kf:GetPoses()) do apply(nil, p) end\n" +
		"end) end\n" +
		// r6 package limbs are CharacterMeshes, their MeshId/texture ids are numbers so PreloadAsync({char}) skips them.
		// stock Avatar.lua got them through LoadCharacterBlocking; without it the obj export has no limb geometry
		"local pre = {char}\n" +
		"if char then for _, c in ipairs(char:GetChildren()) do if c:IsA(\"CharacterMesh\") then\n" +
		"	if c.MeshId > 0 then local s = Instance.new(\"SpecialMesh\") s.MeshType = Enum.MeshType.FileMesh s.MeshId = \"rbxassetid://\" .. c.MeshId table.insert(pre, s) end\n" +
		"	for _, t in ipairs({c.BaseTextureId, c.OverlayTextureId}) do if t > 0 then local d = Instance.new(\"Decal\") d.Texture = \"rbxassetid://\" .. t table.insert(pre, d) end end\n" +
		"end end end\n" +
		"pcall(function() cp:PreloadAsync(pre) end)\n" +
		"local t0 = os.clock()\n" +
		"while cp.RequestQueueSize > 0 and os.clock() - t0 < 90 do wait() end\n" + // yields are fine, the result comes back through the _G poll
		// obj export reads the built scene as is: render one small frame so the humanoid builds r6 package geometry
		// and composites clothing, then let what that frame requested land
		(fmt == "obj"
			? "if char then\n" +
			  "	pcall(function() tg:Click(\"png\", 64, 64, true) end)\n" +
			  "	local t1 = os.clock()\n" +
			  "	while cp.RequestQueueSize > 0 and os.clock() - t1 < 30 do wait() end\n" +
			  "	for i = 1, 10 do wait() end\n" +
			  "end\n"
			: "") +
		"if HEADSHOT and char and char:FindFirstChild(\"Head\") then\n" +
		"	local camera = Instance.new(\"Camera\", char)\n" +
		"	camera.Name = \"ThumbnailCamera\"\n" +
		"	camera.CameraType = Enum.CameraType.Scriptable\n" +
		// stock Closeup.lua assumes the head faces -Z, description rigs dont, so go off the head's own facing
		// zoom out for big hats/hair like Closeup.lua with the 2021 web args (quadratic, base 30, max 100)
		"	local maxDim = 0\n" +
		"	for _, c in ipairs(char:GetChildren()) do\n" +
		"		if c:IsA(\"Tool\") then c:Destroy()\n" +
		"		elseif c:IsA(\"Accoutrement\") then\n" +
		"			local hd = c:FindFirstChild(\"Handle\")\n" +
		"			if hd then\n" +
		"				local sz = hd.Size / 2 + hd.Position - char.Head.Position\n" +
		"				local m = Vector2.new(sz.x, sz.y).magnitude\n" +
		"				if m > maxDim then maxDim = m end\n" +
		"			end\n" +
		"		end\n" +
		"	end\n" +
		"	maxDim = math.min(1, maxDim / 3)\n" +
		"	maxDim = maxDim * maxDim\n" +
		"	local face = (char.Head.CFrame * CFrame.Angles(0, -math.pi / 16, 0)).lookVector.unit\n" +
		"	camera.CoordinateFrame = CFrame.new(char.Head.Position + face * 3, (char.Head.CFrame * CFrame.new(0, 0.5 * maxDim, -0.1)).p)\n" +
		"	camera.FieldOfView = 30 + 70 * maxDim\n" +
		"	pcall(function() workspace.CurrentCamera = camera end)\n" + // description built models arent player.Character, point the generator at it directly
		"	pcall(function() player.Character = char end)\n" +
		"end\n" +
		$"local result = tg:Click(\"{fmt}\", W, H, true)\n" +
		"local di = {}\n" +
		"if char then for _, c in ipairs(char:GetChildren()) do if c:IsA(\"BasePart\") then table.insert(di, c.Name) end end end\n" +
		"table.sort(di)\n" +
		"local hh = char and char:FindFirstChildOfClass(\"Humanoid\")\n" +
		"return result, \"RIG:\" .. tostring(hh and hh.RigType.Name) .. \" PARTS:\" .. table.concat(di, \",\")\n");
	return sb.ToString();
}

string LuaLit(object? v) => v switch
{
	null => "nil",
	bool b => b ? "true" : "false",
	int n => n.ToString(),
	long l => l.ToString(),
	double d => d.ToString(System.Globalization.CultureInfo.InvariantCulture),
	_ => "\"" + v.ToString()!.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\""
};

// runs a stock thumbnails/<kind>.lua with its varargs baked in
string StockScript(string kind, params object?[] args)
{
	FindRcc(out var dir);
	var body = File.ReadAllText(Path.Combine(dir ?? rccDir, "internalscripts", "thumbnails", kind + ".lua"));
	return "return (function(...)\n" + body + "\nend)(" + string.Join(", ", args.Select(LuaLit)) + ")\n";
}

// R15 thumbnail mannequin from rcc content tinted white, dressed per asset kind like the 2021 Shirt/Pants/Head/BodyPart scripts
string R6MannequinScript(string baseUrl, string assetUrl, int w, int h, string fmt = "png") =>
	"local BASE, ASSET, W, H, FMT = " + LuaLit(baseUrl) + ", " + LuaLit(assetUrl) + ", " + w + ", " + h + ", " + LuaLit(fmt) + "\n" + """
pcall(function() game:GetService("ContentProvider"):SetBaseUrl(BASE) end)
game:GetService("ScriptContext").ScriptsDisabled = true
local m = game:GetService("InsertService"):LoadLocalAsset("rbxasset://models/Thumbnails/Mannequins/R15.rbxm")
m.Humanoid.DisplayDistanceType = Enum.HumanoidDisplayDistanceType.None
m.Parent = workspace
local bc = m:FindFirstChildOfClass("BodyColors") if bc then bc:Destroy() end
for _, p in ipairs(m:GetDescendants()) do if p:IsA("BasePart") then p.BrickColor = BrickColor.new("White") end end -- tinted white
local function wear(o)
	if o:IsA("DataModelMesh") then -- head mesh replaces the mannequin's
		local old = m.Head:FindFirstChildWhichIsA("DataModelMesh")
		if old then old:Destroy() end
		o.Parent = m.Head
	elseif o:IsA("Decal") and o.Name == "face" then
		local old = m.Head:FindFirstChild("face")
		if old then old:Destroy() end
		o.Parent = m.Head
	elseif o:IsA("CharacterMesh") or o:IsA("Clothing") or o:IsA("ShirtGraphic") or o:IsA("Accessory") then
		o.Parent = m
	elseif o:IsA("Part") and o.Name == "Head" then -- head assets shipped as a part
		for _, c in ipairs(o:GetChildren()) do wear(c) end
	end
end
for _, o in ipairs(game:GetObjects(ASSET)) do
	local r6 = o:FindFirstChild("R6") -- body parts carry their r6 CharacterMeshes in a folder
	if r6 then
		for _, c in ipairs(r6:GetChildren()) do wear(c) end
	elseif o:IsA("Folder") or o:IsA("Model") then
		for _, c in ipairs(o:GetChildren()) do wear(c) end
	else
		wear(o)
	end
end
local tg = game:GetService("ThumbnailGenerator")
if FMT == "obj" then -- 3d viewer looks from the front, this mannequin faces away
	pcall(function() tg.GraphicsMode = 2 end)
	local cp, t0 = game:GetService("ContentProvider"), os.clock() -- clothing composites async, obj export would grab the bare body
	while cp.RequestQueueSize > 0 and os.clock() - t0 < 30 do wait() end
	for i = 1, 10 do wait() end
end
return tg:Click(FMT, W, H, true)
""";

// BodyPart.lua wants roblox hosted rigs + a custom clothing url, point it at rcc's local mannequins instead
string BodyPartScript(string src) => src
	.Replace("http://www.roblox.com/asset/?id=1664543044", "rbxasset://models/Thumbnails/Mannequins/R15.rbxm")
	.Replace("http://www.roblox.com/asset/?id=2337256345", "rbxasset://models/Thumbnails/Mannequins/Rthro.rbxm")
	.Replace("game:GetObjects(customUrl)[1].Parent = mannequin", "if customUrl and customUrl ~= \"\" then game:GetObjects(customUrl)[1].Parent = mannequin end")
	.Replace("mannequin.Parent = workspace\n", "mannequin.Parent = workspace\nlocal bc = mannequin:FindFirstChildOfClass(\"BodyColors\") if bc then bc:Destroy() end for _, p in ipairs(mannequin:GetDescendants()) do if p:IsA(\"BasePart\") then p.BrickColor = BrickColor.new(\"White\") end end\n");

// Head.lua without the mannequin flags loads asset/?id=<mannequinId> from roblox (404 here), use rcc's local R15 mannequin
string HeadScript(string src)
{
	const string from = "mannequin = game:GetObjects(baseUrl.. \"asset/?id=\" .. tostring(mannequinId))[1]";
	if (!src.Contains(from)) throw new Exception("Head.lua changed, mannequin load not found");
	return src.Replace(from, "mannequin = game:GetService(\"InsertService\"):LoadLocalAsset(\"rbxasset://models/Thumbnails/Mannequins/R15.rbxm\")");
}

// white R15 dummy wearing one item, through the avatar script so obj exports keep the composited clothing
string WhiteDummy3d(long assetId, int typeId, int w, int h)
{
	var spec = SpecOf(null); // R15 like the 2d mannequin
	foreach (var k in spec.Colors.Keys.ToList()) spec.Colors[k] = 1; // BrickColor White
	spec.Assets.Add((assetId, typeId));
	return AvatarScript(spec, w, h, false, "obj");
}

string Asset3dScript(long assetId, int w, int h) =>
	"-- asset 3d render\n" +
	"pcall(function() game:GetService(\"ContentProvider\"):SetBaseUrl(\"https://www.rophix.lol\") end)\n" +
	"game:GetService(\"ScriptContext\").ScriptsDisabled = true\n" +
	$"local ok, m = pcall(function() return game:GetService(\"InsertService\"):LoadAsset({assetId}) end)\n" +
	"if ok and m then m.Parent = game:GetService(\"Workspace\") end\n" +
	"local tg = game:GetService(\"ThumbnailGenerator\")\n" +
	"pcall(function() tg.GraphicsMode = 2 end)\n" +
	$"local result = tg:Click(\"obj\", {w}, {h}, true)\n" +
	"return result\n";

List<object?> ThumbArgs(string type, System.Text.Json.JsonElement b)
{
	long L(string n) => b.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetInt64() : 0;
	string S(string n) => b.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? "" : "";
	int W() => b.TryGetProperty("width", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetInt32() : 512;
	int H() => b.TryGetProperty("height", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetInt32() : 512;
	string appearance() => "https://rophix.lol/avatar-appearance/" + L("userId");
	string asset() => "http://rophix.lol/asset/?id=" + L("assetId");
	return type switch
	{
		"Avatar" => new() { "custom:full", L("userId"), W(), H() },
		"Avatar_R15_Standard" or "Avatar_R15_Action" => new() { "custom:full", L("userId"), W(), H() },
		"Closeup" => new() { "custom:head", L("userId"), W(), H() },
		"AnimationManifest" => new() { "http://rophix.lol", appearance(), S("animationUrl") },
		"AnimationSilhouette" => new() { asset(), "http://rophix.lol", W(), H(), "000000" },
		"BodyPart" => new() { asset(), "http://rophix.lol", "png", W(), H(), "", "" },
		"Package" => new() { asset(), "http://rophix.lol", "png", W(), H(), "", "" },
		"Place" => new() { asset(), "png", W(), H(), "http://rophix.lol", L("universeId") },
		"Head" or "Pants" or "Shirt" => new() { asset(), "png", W(), H(), "http://rophix.lol", 0L },
		_ => new() { asset(), "png", W(), H(), "http://rophix.lol" },
	};
}

// saved emote silhouette camera, admin calibration page reads and writes it
app.MapGet("/thumbnails/silhouette-camera", () => Results.Content(SilhouetteCamera.Load().ToJson(), "application/json"));
app.MapPut("/thumbnails/silhouette-camera", async (HttpRequest request) =>
{
	if (request.HttpContext.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip)) return Results.StatusCode(403); // admin service only, we listen on 0.0.0.0
	using var sr = new StreamReader(request.Body);
	var cam = SilhouetteCamera.Parse(await sr.ReadToEndAsync());
	if (cam == null) return Results.BadRequest(new { errors = new[] { new { code = 0, message = "bad json" } } });
	cam.Clean().Save();
	return Results.Content(cam.ToJson(), "application/json");
});

app.MapPost("/thumbnails/render", async (HttpRequest request) =>
{
	try
	{
		return await RenderAsync(request);
	}
	catch (Exception e)
	{
		Err("render failed", e);
		return Results.Content(Fault(e.Message), "text/xml");
	}
});

async Task<IResult> RenderAsync(HttpRequest request)
{
	System.Text.Json.JsonElement body;
	try { body = await System.Text.Json.JsonSerializer.DeserializeAsync<System.Text.Json.JsonElement>(request.Body); }
	catch { return Results.Content(Fault("bad json"), "text/xml"); }
	var kind = body.TryGetProperty("type", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.String
		? t.GetString() ?? "" : "";
	if (string.IsNullOrEmpty(kind) || kind.Any(c => !char.IsLetterOrDigit(c) && c != '_'))
		return Results.BadRequest(new { errors = new[] { new { code = 0, message = "bad type" } } });
	var id = Guid.NewGuid().ToString();
	var type = new string(id.Where(c => char.IsLetterOrDigit(c)).ToArray()).ToLowerInvariant();
	long Uid() => body.TryGetProperty("userId", out var u) && u.ValueKind == System.Text.Json.JsonValueKind.Number ? u.GetInt64() : 0;
	long Aid() => body.TryGetProperty("assetId", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetInt64() : 0;
	int Wd() => body.TryGetProperty("width", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetInt32() : 512;
	int Ht() => body.TryGetProperty("height", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetInt32() : 512;
	string Fmt() => body.TryGetProperty("format", out var f) && f.ValueKind == System.Text.Json.JsonValueKind.String &&
		string.Equals(f.GetString(), "obj", StringComparison.OrdinalIgnoreCase) ? "obj" : "png";
	int Atid() => body.TryGetProperty("assetTypeId", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetInt32() : 0;
	var renderType = kind;
	var sw = Stopwatch.StartNew();
	const string Base = "https://www.rophix.lol/"; // https straight away, http costs a 301 per asset
	var assetUrl = Base + "asset/?id=" + Aid();
	string source;
	string appearanceDbg = "";
	string atDbg = "";
	if (renderType == "Avatar" || renderType == "Closeup" || renderType.StartsWith("Avatar_") || renderType == "Avatar3d")
	{
		var avatar = await FetchAvatarAsync(Uid());
		if (avatar == null) Err("avatar fetch failed for " + Uid());
		else
		{
			if (avatar.Value.TryGetProperty("bodyColors", out var dbc)) appearanceDbg = dbc.GetRawText();
			if (avatar.Value.TryGetProperty("playerAvatarType", out var pat)) atDbg = pat.GetString() ?? "";
		}
		source = AvatarScript(SpecOf(avatar), Wd(), Ht(), renderType == "Closeup", renderType == "Avatar3d" ? "obj" : Fmt());
	}
	else if (renderType == "Outfit")
	{
		long Oid() => body.TryGetProperty("outfitId", out var o) && o.ValueKind == System.Text.Json.JsonValueKind.Number ? o.GetInt64() : 0;
		var outfit = await FetchOutfitAsync(Oid());
		if (outfit == null) return Results.Content(Fault("outfit " + Oid() + " not found"), "text/xml");
		source = AvatarScript(SpecOf(outfit), Wd(), Ht(), false, "png");
	}
	else if (renderType == "TryOn")
	{
		// item page try on: user's avatar + the item, single slot types replace what's worn
		var avatar = await FetchAvatarAsync(Uid());
		if (avatar == null) return Results.Content(Fault("avatar fetch failed for " + Uid()), "text/xml");
		var spec = SpecOf(avatar);
		var tt = Atid();
		if (tt is 2 or 11 or 12 or 17 or 18 or 19 or (>= 27 and <= 31) or (>= 48 and <= 56))
			spec.Assets.RemoveAll(a => a.Type == tt);
		spec.Assets.RemoveAll(a => a.Id == Aid());
		spec.Assets.Add((Aid(), tt));
		source = AvatarScript(spec, Wd(), Ht(), false, Fmt()); // obj = 3d try on
	}
	else if (renderType == "Asset3d")
		source = Atid() switch // mannequin items get the same mannequin in 3d, everything else loads alone
		{
			2 or 11 or 12 => WhiteDummy3d(Aid(), Atid(), Wd(), Ht()), // avatar pipeline bakes clothing into the obj, the loose mannequin didnt
			>= 27 and <= 31 => BodyPartScript(StockScript("BodyPart", assetUrl, Base, "obj", Wd(), Ht(), "rbxasset://models/Thumbnails/Mannequins/R6.rbxmx", "")),
			17 => HeadScript(StockScript("Head", assetUrl, "obj", Wd(), Ht(), Base, 0L)),
			_ => Asset3dScript(Aid(), Wd(), Ht()),
		};
	else if (renderType is "Hat" or "Gear" or "Decal" or "Mesh" or "Model")
		source = StockScript(renderType, assetUrl, "png", Wd(), Ht(), Base);
	else if (renderType == "Image")
		source = "local tg = game:GetService(\"ThumbnailGenerator\")\n" +
			$"return tg:ClickTexture({LuaLit(assetUrl)}, \"png\", {Wd()}, {Ht()})\n";
	else if (renderType is "Clothing" or "Mannequin")
		source = R6MannequinScript(Base, assetUrl, Wd(), Ht()); // clothing on the R15 thumbnail mannequin, tinted white
	else if (renderType == "AnimatedManifest")
	{
		// 2021 three-dee-animated: the viewer's own avatar does the emote/animation, signed out gets the default body
		var who = Uid() > 0 ? await FetchAvatarAsync(Uid()) : null;
		var spec = SpecOf(who);
		if (who == null) foreach (var k in spec.Colors.Keys.ToList()) spec.Colors[k] = 1; // no try on: white R15 mannequin like 2021
		source = AnimatedManifestScript(spec, Base, assetUrl);
	}
	else if (renderType == "AvatarAnimation")
	{
		// tint is a brickcolor: 1 white for single animations, 194 grey for animation pack thumbs
		var tint = body.TryGetProperty("tint", out var tv) && tv.ValueKind == System.Text.Json.JsonValueKind.Number ? tv.GetInt32() : 1;
		source = AvatarAnimationScript(assetUrl, Base, Wd(), Ht(), tint);
	}
	else if (renderType == "TryOnBundle")
	{
		// bundle page try on: the user's avatar, the bundle's parts take over their slots (body bundles swap the whole body)
		var who = await FetchAvatarAsync(Uid());
		if (who == null) return Results.Content(Fault("avatar fetch failed for " + Uid()), "text/xml");
		var spec = SpecOf(who);
		var add = new List<(long Id, int Type)>();
		if (body.TryGetProperty("assets", out var al) && al.ValueKind == System.Text.Json.JsonValueKind.Array)
			foreach (var x in al.EnumerateArray())
				add.Add((x.GetProperty("id").GetInt64(), x.GetProperty("type").GetInt32()));
		var bodyTypes = new HashSet<int> { 17, 27, 28, 29, 30, 31 };
		var drop = add.Select(a => a.Type).ToHashSet();
		if (add.Any(a => bodyTypes.Contains(a.Type))) drop.UnionWith(bodyTypes);
		var accessoryTypes = new HashSet<int> { 8, 41, 42, 43, 44, 45, 46, 47 };
		var keep = spec.Assets.Where(a => !(drop.Contains(a.Type) && !accessoryTypes.Contains(a.Type)) && a.Type != 19).ToList(); // accessories stack, gear off
		source = AvatarScript(spec with { Rig = "R15", Assets = keep.Concat(add).ToList() }, Wd(), Ht(), false, Fmt());
	}
	else if (renderType == "AssetList")
	{
		// body bundles: the bundle's parts on an R15 with the bundle outfit's colors/scales ("avatar" is avatar-shaped json)
		System.Text.Json.JsonElement? av = body.TryGetProperty("avatar", out var avv) && avv.ValueKind == System.Text.Json.JsonValueKind.Object ? avv : null;
		source = AvatarScript(SpecOf(av) with { Rig = "R15" }, Wd(), Ht(), false, Fmt());
	}
	else if (renderType == "AnimationSilhouette")
	{
		// saved camera, the admin calibration page can send "camera" to try values without saving
		var cam = SilhouetteCamera.Load();
		if (body.TryGetProperty("camera", out var cv) && cv.ValueKind == System.Text.Json.JsonValueKind.Object)
			cam = SilhouetteCamera.Parse(cv.GetRawText()) ?? cam;
		source = SilhouetteScript(assetUrl, Base, Wd(), Ht(), cam.Clean());
	}
	else if (renderType == "BodyPart")
		source = BodyPartScript(StockScript("BodyPart", assetUrl, Base, "png", Wd(), Ht(), "rbxasset://models/Thumbnails/Mannequins/R6.rbxmx", "")); // rcc BodyPart.lua zooms on the part
	else if (renderType == "Head")
		source = HeadScript(StockScript("Head", assetUrl, "png", Wd(), Ht(), Base, 0L)); // rcc Head.lua
	else if (renderType == "Place")
	{
		// rcc Place.lua: load the place, click from its camera. game icons and thumbnails both come from this
		var uni = body.TryGetProperty("universeId", out var uv) && uv.ValueKind == System.Text.Json.JsonValueKind.Number ? uv.GetInt64() : 0;
		source = StockScript("Place", assetUrl, "png", Wd(), Ht(), Base, uni);
	}
	else
	{
		return Results.BadRequest(new { errors = new[] { new { code = 0, message = "unsupported render type" } } });
	}
	// rcc answers OpenJob at the script's first yield (asset loads, PreloadAsync) with nothing in it, the script keeps
	// running in the job though. so the script parks its return values in _G and we pick them up with Execute
	source = "_G.__rophix = nil\n" +
		"local __r = table.pack(pcall(function()\n" + source + "\nend))\n" +
		"_G.__rophix = __r\n" +
		"if __r[1] then return unpack(__r, 2, __r.n) end\n" +
		"error(__r[2], 0)\n";
	try { await File.WriteAllTextAsync(ScriptFile(type), source); }
	catch (Exception e2) { return Results.Content(Fault(e2.Message), "text/xml"); }
	var tPrep = sw.ElapsedMilliseconds;
	var w = await AcquireAsync(id);
	if (w == null) { DropScript(type); return Results.Content(Fault("queue timeout, all rcc busy"), "text/xml"); }
	var tAcq = sw.ElapsedMilliseconds;
	string res;
	try { res = await SendAsync(w.Port, "OpenJob", WrapOpen("OpenJob", id, 600, OpenJson(id, type, new List<object?>(), "ExecuteScript"))); }
	catch (Exception e2) { DropScript(type); Release(w); return Results.Content(Fault(e2.Message), "text/xml"); }
	var tOpen = sw.ElapsedMilliseconds;
	if (!IsFault(res) && !res.Contains("<ns1:value>", StringComparison.Ordinal))
		res = await PollResultAsync(w.Port, id) ?? res; // yielded, wait for the parked result
	log.LogInformation("render {Type} prep {P}ms queue {Q}ms open {O}ms total {T}ms on {Port}", renderType, tPrep, tAcq - tPrep, tOpen - tAcq, sw.ElapsedMilliseconds, w.Port);
	// one-shot render, close after we answer so the caller doesnt wait on it
	_ = Task.Run(async () => { await CloseRemote(w, id, type); Release(w); });
	var values = new List<string>();
	try
	{
		var doc = XDocument.Parse(res);
		foreach (var el in doc.Descendants().Where(d => !d.HasElements && !string.IsNullOrWhiteSpace(d.Value)))
		{
			var s = el.Value.Trim();
			if (s.Length > 200 && !s.StartsWith("iVBOR") && !s.StartsWith("<"))
				s = Convert.ToBase64String(Encoding.UTF8.GetBytes(s)); // blob text packs as base64
			values.Add(s);
		}
	}
	catch { }
	return Results.Json(new { jobId = id, values, raw = res, appearance = appearanceDbg, at = atDbg });
}

app.MapPost("/", async (HttpRequest request) =>
{
	using var reader = new StreamReader(request.Body);
	var xml = await reader.ReadToEndAsync();
	var raw = request.Headers["SOAPAction"].ToString().Trim('\"', '\'');
	var action = raw.Split('/', '#').Last();
	if (string.IsNullOrEmpty(action)) action = Val(xml, "action") ?? "";
	var jobId = Val(xml, "jobID", "id") ?? "";
	log.LogInformation("soap {Action} job {Job} {Bytes}b", action, jobId, xml.Length);

	async Task<IResult> ToOwner(string a, string x, string j)
	{
		var w = Owner(j);
		if (w == null) return Results.Content(Fault("unknown job " + j), "text/xml");
		try { return Results.Content(await SendAsync(w.Port, a, x), "text/xml"); }
		catch (Exception e2) { return Results.Content(Fault(e2.Message), "text/xml"); }
	}

	string WrapOpen(string action, string id, double exp, string json) =>
		"<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
		"<SOAP-ENV:Envelope xmlns:SOAP-ENV=\"http://schemas.xmlsoap.org/soap/envelope/\" xmlns:ns1=\"http://rophix.lol/\">" +
		"<SOAP-ENV:Body><ns1:" + action + "><ns1:job>" +
		$"<ns1:id>{System.Security.SecurityElement.Escape(id)}</ns1:id>" +
		$"<ns1:expirationInSeconds>{exp.ToString(System.Globalization.CultureInfo.InvariantCulture)}</ns1:expirationInSeconds>" +
		"<ns1:category>0</ns1:category><ns1:cores>1</ns1:cores>" +
		"</ns1:job><ns1:script><ns1:name>GameStart</ns1:name><ns1:script><![CDATA[" +
		json.Replace("]]>", "]] >") +
		"]]></ns1:script></ns1:script></ns1:" + action + "></SOAP-ENV:Body></SOAP-ENV:Envelope>";

	switch (action)
	{
		case "OpenJob":
		case "OpenJobEx":
		case "BatchJob":
		case "BatchJobEx":
		{
			var id = NormId(Val(xml, "id", "jobID"));
			var exp = double.TryParse(Val(xml, "expirationInSeconds"), out var e) ? e : 600;
			if (Owner(id) is { } dup && dup.Alive)
				return Results.Content(Fault("job " + id + " already running"), "text/xml");
			var (args, source, _) = ScriptOf(xml);
			if (string.IsNullOrWhiteSpace(source))
				return Results.Content(Fault("no script in request"), "text/xml");
			var type = new string(id.Where(c => char.IsLetterOrDigit(c)).ToArray()).ToLowerInvariant();
			if (string.IsNullOrEmpty(type))
				return Results.Content(Fault("bad job id"), "text/xml");
			WorkerRec? w = null;
			string res = "";
			var tries = 0;
			while (tries < 3)
			{
				w = await AcquireAsync(id); // line forms behind busy rcc
				if (w == null) break;
				try { await File.WriteAllTextAsync(ScriptFile(type), source); }
				catch (Exception e2) { Release(w); return Results.Content(Fault(e2.Message), "text/xml"); }
			try
			{
				res = await SendAsync(w.Port, action switch
				{
					"OpenJobEx" or "BatchJob" or "BatchJobEx" => "OpenJobEx",
					_ => "OpenJob"
				}, WrapOpen(action switch
				{
					"OpenJobEx" or "BatchJob" or "BatchJobEx" => "OpenJobEx",
					_ => "OpenJob"
				}, id, exp, OpenJson(id, type, args, "ExecuteScript")));
				break; // answered, done
			}
				catch
				{
					DropScript(type); // worker died under the job, next in line retries
					workers.TryRemove(w.Port, out _);
					w.JobId = null;
					jobs.TryRemove(id, out _);
					w = null;
					tries++;
					log.LogInformation("job {Id} lost a worker, retry {N}", id, tries);
				}
			}
			if (w == null) return Results.Content(Fault("queue timeout, all rcc busy"), "text/xml");
			if (IsFault(res)) { DropScript(type); Release(w); return Results.Content(res, "text/xml"); }
			jobs[id] = new JobRec(id, DateTime.UtcNow.AddSeconds(exp), w.Port);
			return Results.Content(res, "text/xml");
		}
		case "Execute":
		case "ExecuteEx":
		case "RenewLease":
		{
			if (action == "RenewLease")
			{
				var exp = double.TryParse(Val(xml, "expirationInSeconds"), out var e) ? e : 600;
				if (jobs.TryGetValue(jobId, out var rec)) rec.Expires = DateTime.UtcNow.AddSeconds(exp);
			}
			return await ToOwner(action, xml, jobId);
		}
		case "CloseJob":
		{
			jobs.TryRemove(jobId, out _);
			var w = Owner(jobId);
			if (w != null) await CloseRemote(w, jobId);
			return Results.Content(OpenOk(jobId), "text/xml");
		}
		case "CloseAllJobs":
		{
			jobs.Clear();
			foreach (var w in workers.Values) await CloseRemote(w, w.JobId ?? "");
			return Results.Content(OpenOk("all"), "text/xml");
		}
		case "CloseExpiredJobs":
		{
			foreach (var (id, rec) in jobs)
				if (rec.Expires <= DateTime.UtcNow && jobs.TryRemove(id, out _))
				{
					var w = Owner(id);
					if (w != null) await CloseRemote(w, id);
				}
			var any = workers.Values.FirstOrDefault(w => w.Alive);
			if (any == null) return Results.Content(Fault("no workers"), "text/xml");
			try { return Results.Content(await SendAsync(any.Port, action, xml), "text/xml"); }
			catch (Exception e2) { return Results.Content(Fault(e2.Message), "text/xml"); }
		}
		case "GetAllJobs":
		{
			var items = string.Concat(jobs.Values.Select(j =>
				$"<job><id>{System.Security.SecurityElement.Escape(j.Id)}</id></job>"));
			return Results.Content(
				"<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
				"<SOAP-ENV:Envelope xmlns:SOAP-ENV=\"http://schemas.xmlsoap.org/soap/envelope/\" xmlns:ns1=\"http://rophix.lol/\">" +
				"<SOAP-ENV:Body><ns1:GetAllJobsResponse><ns1:GetAllJobsResult>" + items +
				"</ns1:GetAllJobsResult></ns1:GetAllJobsResponse></SOAP-ENV:Body></SOAP-ENV:Envelope>",
				"text/xml");
		}
		case "HelloWorld":
		case "GetVersion":
		case "GetStatus":
		{
			var any = workers.Values.FirstOrDefault(w => w.Alive) ?? await SpawnAsync();
			if (any == null) return Results.Content(Fault("no rcc capacity"), "text/xml");
			try { return Results.Content(await SendAsync(any.Port, action, xml), "text/xml"); }
			catch (Exception e2) { return Results.Content(Fault(e2.Message), "text/xml"); }
		}
		case "Diag":
		case "DiagEx":
		{
			var w = Owner(jobId) ?? workers.Values.FirstOrDefault(x => x.Alive);
			if (w == null) return Results.Content(Fault("no workers"), "text/xml");
			try { return Results.Content(await SendAsync(w.Port, action, xml), "text/xml"); }
			catch (Exception e2) { return Results.Content(Fault(e2.Message), "text/xml"); }
		}
		default:
			return Results.Content(Fault("unknown action " + action), "text/xml");
	}
});

// ---- game servers: one rcc per server in GameServer mode, the games service asks for them ----
var gsCfg = builder.Configuration.GetSection("GameServers");
var gsUdpBase = gsCfg.GetValue("UdpBasePort", 53640);
var gsSoapBase = gsCfg.GetValue("SoapBasePort", 64000);
var gsMax = gsCfg.GetValue("Max", 20);
var gsAddress = gsCfg.GetValue("MachineAddress", "127.0.0.1");
var gsApiKey = gsCfg.GetValue("ApiKey", "76E5A40C-3AE1-4028-9F10-7C62520BD94F"); // rcc builds versioncompatibility/api urls with it, empty skips them
var gsSettingsFile = gsCfg.GetValue("SettingsFile", ""); // optional -settingsfile (flags from a file instead of clientsettings), relative to RCCService
var gameServers = new ConcurrentDictionary<Guid, GameServerRec>();
var gsPrestart = gsCfg.GetValue("Prestart", 2); // booted + probed rccs waiting for a game, a join skips the whole cold start
var spares = new ConcurrentDictionary<int, SpareRec>(); // soap port -> spare
var spareSpawning = 0;
// ports reserved by in-flight /gameservers/start calls (between lock release and gameServers entry commit)
var gsPendingUdp = new HashSet<int>();
var gsPendingSoap = new HashSet<int>();

int FreeSoap()
{
	var bound = new HashSet<int>();
	try
	{
		foreach (var ep in System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
			bound.Add(ep.Port);
	}
	catch { }
	var used = gameServers.Values.Select(g => g.SoapPort).Concat(spares.Keys).Concat(gsPendingSoap).Concat(bound).ToHashSet();
	var soap = gsSoapBase;
	while (used.Contains(soap)) soap++;
	return soap;
}

int FreeUdp()
{
	var bound = new HashSet<int>();
	try
	{
		foreach (var ep in System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners())
			bound.Add(ep.Port);
	}
	catch { }
	var used = gameServers.Values.Select(g => g.Port).Concat(gsPendingUdp).Concat(bound).ToHashSet();
	var udp = gsUdpBase;
	while (used.Contains(udp)) udp++;
	return udp;
}

// gameserver rcc with stdout/stderr going to whatever log the sink points at (spare log, then the job's).
// plain rcc, job comes over soap (-localtest runs the dev security setup, clients get "version out of date").
// RCCService/AppSettings.xml must stay on a single line: rcc's xml reader offsets the BaseUrl value by the
// whitespace in front of it, so an indented file reads as "l>https://www.rophix.lol" and the resulting
// validate-place-join url is unusable (client: "Place ID verification failed" / Invalid teleport destination)
Process? StartGs(string exe, string dir, int soap, LogSink sink)
{
	var sf = string.IsNullOrEmpty(gsSettingsFile) ? "" : $" -settingsfile \"{gsSettingsFile}\"";
	var proc = Process.Start(new ProcessStartInfo(exe, $"-Console -verbose -port {soap}{sf}")
	{
		WorkingDirectory = dir, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
		CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden // no console window per game server
	});
	if (proc == null) return null;
	proc.OutputDataReceived += (_, e) => { if (e.Data != null) sink.Write(e.Data); };
	proc.ErrorDataReceived += (_, e) => { if (e.Data != null) sink.Write(e.Data); };
	proc.Exited += (_, _) => sink.Close();
	proc.EnableRaisingEvents = true;
	proc.BeginOutputReadLine();
	proc.BeginErrorReadLine();
	return proc;
}

// the allowed client md5 list (games service) answers, a game rcc booted without it rejects every client
var secHttp = new HttpClient(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true }) { Timeout = TimeSpan.FromSeconds(5) };
async Task<bool> SecurityDataUpAsync()
{
	try
	{
		using var res = await secHttp.GetAsync("https://versioncompatibility.api.rophix.lol/GetAllowedMD5Hashes/?apiKey=" + gsApiKey);
		return res.IsSuccessStatusCode;
	}
	catch { return false; }
}

// keep Prestart spare rccs booted so /gameservers/start only has to open the job
_ = Task.Run(async () =>
{
	await Task.Delay(5000); // let clientsettings come up first, rcc dies without it
	while (true)
	{
		try
		{
			foreach (var (port, sp) in spares)
				if (sp.Proc.HasExited && spares.TryRemove(port, out _)) log.LogInformation("spare game rcc on {Port} died", port);
			var exe = FindRcc(out var dir);
			if (exe != null && dir != null && spares.Count < gsPrestart && gameServers.Count + spares.Count < gsMax && await SecurityDataUpAsync()
				&& Interlocked.CompareExchange(ref spareSpawning, 1, 0) == 0)
			{
				int soap;
				lock (gameServers)
				{
					soap = FreeSoap();
					gsPendingSoap.Add(soap);
				}
				try
				{
					var jdir = Path.Combine(dir, "jobs");
					Directory.CreateDirectory(jdir);
					var logFile = Path.Combine(jdir, "gs-spare-" + soap + ".log");
					try { if (File.Exists(logFile)) File.Delete(logFile); } catch { }
					var sink = new LogSink(logFile);
					var proc = StartGs(exe, dir, soap, sink);
					if (proc != null)
					{
						var sp = new SpareRec(soap, proc, sink);
						lock (gameServers)
						{
							spares[soap] = sp;
							gsPendingSoap.Remove(soap);
						}
						var t0 = DateTime.UtcNow;
						// rcc fetches the allowed client md5s once at boot: if games was down then, every client gets
						// "version out of date" (disconnect 257). such a spare is thrown away
						if (await SoapUpAsync(soap, proc, 30) && await ProbeAsync(soap, proc, false) && !sink.Contains("SecurityDataUpdater failed"))
						{
							sp.Ready = true;
							log.LogInformation("spare game rcc on {Port} ready in {Sec}s", soap, (int)(DateTime.UtcNow - t0).TotalSeconds);
						}
						else
						{
							try { proc.Kill(); } catch { }
							spares.TryRemove(soap, out _);
						}
					}
					else
					{
						lock (gameServers) { gsPendingSoap.Remove(soap); }
					}
				}
				catch
				{
					lock (gameServers) { gsPendingSoap.Remove(soap); }
					throw;
				}
				finally { Interlocked.Exchange(ref spareSpawning, 0); }
			}
		}
		catch (Exception e) { log.LogError(e, "spare game rcc failed"); }
		await Task.Delay(2000);
	}
});

bool Local(HttpRequest r) => r.HttpContext.Connection.RemoteIpAddress is { } ip && System.Net.IPAddress.IsLoopback(ip);

// drop exited ones so their ports free up
void PruneGameServers()
{
	foreach (var (id, g) in gameServers)
		if (g.Proc.HasExited && gameServers.TryRemove(id, out _))
		{
			try { File.Delete(g.JsonPath); } catch { }
			log.LogInformation("game server {Id} exited", id);
		}
}

app.MapPost("/gameservers/start", async (HttpRequest request) =>
{
	if (!Local(request)) return Results.StatusCode(403);
	System.Text.Json.JsonElement b;
	try { b = await System.Text.Json.JsonSerializer.DeserializeAsync<System.Text.Json.JsonElement>(request.Body); }
	catch { return Results.BadRequest(new { errors = new[] { new { code = 0, message = "bad json" } } }); }
	long L(string n) => b.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetInt64() : 0;
	if (!b.TryGetProperty("jobId", out var jv) || !Guid.TryParse(jv.GetString(), out var jobId)) return Results.BadRequest(new { errors = new[] { new { code = 0, message = "bad jobId" } } });
	var exe = FindRcc(out var dir);
	if (exe == null || dir == null) return Results.StatusCode(503);
	PruneGameServers();
	int udp, soap = 0;
	SpareRec? spare = null;
	Process? proc;
	string jpath, jlog;
	lock (gameServers)
	{
		if (gameServers.Count + gsPendingUdp.Count >= gsMax) return Results.StatusCode(503); // full (checked inside lock so concurrent starts don't race past it)
		udp = FreeUdp();
		gsPendingUdp.Add(udp);
		// a booted spare if there is one, else cold start
		foreach (var (port, sp) in spares)
			if (sp.Ready && !sp.Proc.HasExited && spares.TryRemove(port, out _)) { spare = sp; soap = port; break; }
		if (spare == null) { soap = FreeSoap(); }
		gsPendingSoap.Add(soap);
	}
	var placeId = L("placeId");
	// matches the 2021m revival GameServer payload (no Type/SessionId/DataCenterId; GsmInterval 10)
	var maxp = (int)Math.Clamp(L("maxPlayers"), 1, 100);
	var settings = new Dictionary<string, object?>
	{
		["PlaceId"] = placeId, ["CreatorId"] = L("creatorId"), ["GameId"] = jobId.ToString(),
		["MachineAddress"] = gsAddress, ["MaxPlayers"] = maxp, ["GsmInterval"] = 10, ["MaxGameInstances"] = 5,
		["PreferredPlayerCapacity"] = Math.Min(maxp, 10), ["UniverseId"] = L("universeId"), ["BaseUrl"] = "rophix.lol/", // bare host + slash, no scheme: rcc prepends https:// and substitutes games.api./api. itself (a scheme here yields https://games.api.https://...)
		["PlaceFetchUrl"] = "http://www.rophix.lol/asset?id=" + placeId, ["MatchmakingContextId"] = L("matchmakingContextId") is 3 or 4 ? L("matchmakingContextId") : 1, // 3 = team create (CloudEdit) session, 4 = team test
		["CreatorType"] = b.TryGetProperty("creatorType", out var ct) ? ct.GetString() ?? "User" : "User",
		["PlaceVersion"] = 1, ["JobId"] = jobId.ToString(), ["PreferredPort"] = udp,
		["ApiKey"] = gsApiKey, ["PlaceVisitAccessKey"] = ""
	};
	var json = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object?>
	{
		["Mode"] = "GameServer", ["GameId"] = jobId.ToString(), ["Settings"] = settings, ["Arguments"] = new Dictionary<string, object>()
	});
	var jdir = Path.Combine(dir, "jobs");
	Directory.CreateDirectory(jdir);
	jpath = Path.Combine(jdir, "gs-" + jobId.ToString("N") + ".json");
	await File.WriteAllTextAsync(jpath, json);
	jlog = Path.Combine(jdir, "gs-" + jobId.ToString("N") + ".log"); // -verbose output, join errors are readable here
	if (spare != null)
	{
		proc = spare.Proc;
		spare.Sink.Switch(jlog);
		log.LogInformation("game server {Id} took spare rcc on {Soap}", jobId, soap);
	}
	else proc = StartGs(exe, dir, soap, new LogSink(jlog));
	lock (gameServers)
	{
		gsPendingUdp.Remove(udp);
		gsPendingSoap.Remove(soap);
		if (proc != null)
			gameServers[jobId] = new GameServerRec(jobId, placeId, udp, soap, proc, jpath, DateTime.UtcNow);
	}
	if (proc == null) { try { File.Delete(jpath); } catch { } return Results.StatusCode(503); }
	log.LogInformation("game server {Id} place {Place} pid {Pid} udp {Udp}", jobId, placeId, proc.Id, udp);
	_ = Task.Run(async () =>
	{
		// soap up, then open the GameServer job; games sees it once heartbeats start. a spare answers on the first try
		for (var i = 0; i < 240 && !proc.HasExited; i++)
		{
			try
			{
				var res = await SendAsync(soap, "OpenJobEx", WrapOpen("OpenJobEx", jobId.ToString(), 7 * 24 * 3600, json));
				if (!IsFault(res)) { log.LogInformation("game server {Id} job opened", jobId); return; }
				log.LogInformation("game server {Id} open fault, retrying: {Res}", jobId, res.Length > 300 ? res[..300] : res);
			}
			catch { } // soap not up yet
			await Task.Delay(500);
		}
		Err("game server " + jobId + " never opened its job");
		gameServers.TryRemove(jobId, out _);
		try { if (!proc.HasExited) proc.Kill(); } catch { }
	});
	return Results.Json(new { jobId, port = udp, address = gsAddress });
});

app.MapPost("/gameservers/stop", async (HttpRequest request) =>
{
	if (!Local(request)) return Results.StatusCode(403);
	System.Text.Json.JsonElement b;
	try { b = await System.Text.Json.JsonSerializer.DeserializeAsync<System.Text.Json.JsonElement>(request.Body); }
	catch { return Results.BadRequest(); }
	if (!b.TryGetProperty("jobId", out var jv) || !Guid.TryParse(jv.GetString(), out var jobId)) return Results.BadRequest();
	if (gameServers.TryRemove(jobId, out var g))
	{
		try { if (!g.Proc.HasExited) g.Proc.Kill(); } catch { }
		try { File.Delete(g.JsonPath); } catch { }
		log.LogInformation("stopped game server {Id}", jobId);
	}
	return Results.Json(new { });
});

// runs lua inside a game server's job (kicks, graceful shutdown). rcc 2021 only runs internalscripts files over
// soap, so the source goes to a one-off script file named after a guid. args land in ... as numbers/strings
app.MapPost("/gameservers/execute", async (HttpRequest request) =>
{
	if (!Local(request)) return Results.StatusCode(403);
	System.Text.Json.JsonElement b;
	try { b = await System.Text.Json.JsonSerializer.DeserializeAsync<System.Text.Json.JsonElement>(request.Body); }
	catch { return Results.BadRequest(); }
	if (!b.TryGetProperty("jobId", out var jv) || !Guid.TryParse(jv.GetString(), out var jobId)) return Results.BadRequest();
	if (!gameServers.TryGetValue(jobId, out var g) || g.Proc.HasExited) return Results.NotFound();
	var src = b.TryGetProperty("script", out var sv) ? sv.GetString() ?? "" : "";
	var args = new List<object?>();
	if (b.TryGetProperty("arguments", out var av) && av.ValueKind == System.Text.Json.JsonValueKind.Array)
		foreach (var a in av.EnumerateArray())
			args.Add(a.ValueKind == System.Text.Json.JsonValueKind.Number ? a.GetDouble() : a.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False ? a.GetBoolean() : a.ToString());
	var type = "x" + Guid.NewGuid().ToString("N");
	try
	{
		await File.WriteAllTextAsync(ScriptFile(type), src);
		var xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
			"<SOAP-ENV:Envelope xmlns:SOAP-ENV=\"http://schemas.xmlsoap.org/soap/envelope/\" xmlns:ns1=\"http://rophix.lol/\">" +
			$"<SOAP-ENV:Body><ns1:Execute><ns1:jobID>{jobId}</ns1:jobID>" +
			"<ns1:script><ns1:name>Admin</ns1:name><ns1:script><![CDATA[" + OpenJson(jobId.ToString(), type, args, "ExecuteScript") +
			"]]></ns1:script></ns1:script></ns1:Execute></SOAP-ENV:Body></SOAP-ENV:Envelope>";
		var res = await SendAsync(g.SoapPort, "Execute", xml);
		return Results.Json(new { ok = !IsFault(res), result = res.Length > 2000 ? res[..2000] : res });
	}
	catch (Exception e) { return Results.Json(new { ok = false, result = e.Message }); }
	finally { DropScript(type); }
});

// rcc's own json commands over Execute: EvictPlayer (client gets DisconnectEvicted, "same account launched from
// different device", no kick text) and ServerAction Shutdown (the client's developer/roblox shutdown dialog)
async Task<IResult> GsCommand(HttpRequest request, Func<System.Text.Json.JsonElement, Dictionary<string, object?>?> build)
{
	if (!Local(request)) return Results.StatusCode(403);
	System.Text.Json.JsonElement b;
	try { b = await System.Text.Json.JsonSerializer.DeserializeAsync<System.Text.Json.JsonElement>(request.Body); }
	catch { return Results.BadRequest(); }
	if (!b.TryGetProperty("jobId", out var jv) || !Guid.TryParse(jv.GetString(), out var jobId)) return Results.BadRequest();
	if (!gameServers.TryGetValue(jobId, out var g) || g.Proc.HasExited) return Results.NotFound();
	var cmd = build(b);
	if (cmd == null) return Results.BadRequest();
	var json = System.Text.Json.JsonSerializer.Serialize(cmd);
	var xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
		"<SOAP-ENV:Envelope xmlns:SOAP-ENV=\"http://schemas.xmlsoap.org/soap/envelope/\" xmlns:ns1=\"http://rophix.lol/\">" +
		$"<SOAP-ENV:Body><ns1:Execute><ns1:jobID>{jobId}</ns1:jobID>" +
		"<ns1:script><ns1:name>Command</ns1:name><ns1:script><![CDATA[" + json + "]]></ns1:script></ns1:script></ns1:Execute></SOAP-ENV:Body></SOAP-ENV:Envelope>";
	try
	{
		var res = await SendAsync(g.SoapPort, "Execute", xml);
		log.LogInformation("game server {Id} command {Json}: {Res}", jobId, json, res.Length > 300 ? res[..300] : res);
		return Results.Json(new { ok = !IsFault(res), result = res.Length > 2000 ? res[..2000] : res });
	}
	catch (Exception e) { return Results.Json(new { ok = false, result = e.Message }); }
}

app.MapPost("/gameservers/evict", (HttpRequest request) => GsCommand(request, b =>
	b.TryGetProperty("userId", out var u) && u.ValueKind == System.Text.Json.JsonValueKind.Number
		? new Dictionary<string, object?> { ["Mode"] = "EvictPlayer", ["Settings"] = new Dictionary<string, object?> { ["PlayerId"] = u.GetInt64() } }
		: null));

app.MapPost("/gameservers/shutdown", (HttpRequest request) => GsCommand(request, b =>
	new Dictionary<string, object?>
	{
		["Mode"] = "ServerAction",
		["Settings"] = new Dictionary<string, object?>
		{
			["Action"] = "Shutdown",
			["Reason"] = b.TryGetProperty("reason", out var r) && r.GetString() == "Roblox" ? "Roblox" : "Developer"
		}
	}));

app.MapGet("/gameservers", () =>
{
	PruneGameServers();
	return Results.Json(new
	{
		servers = gameServers.Values.Select(g => new { jobId = g.JobId, placeId = g.PlaceId, port = g.Port, pid = g.Proc.Id, started = g.Started }),
		spares = spares.Values.Select(sp => new { soap = sp.Soap, ready = sp.Ready, pid = sp.Proc.Id })
	});
});

// loopback by default; set Arbiter:ListenAddress only if services run on another machine
app.Run($"{(arbCa != null ? "https" : "http")}://{builder.Configuration["Arbiter:ListenAddress"] ?? "127.0.0.1"}:{listenPort}");

record AvatarSpec(string Rig, Dictionary<string, int> Colors, Dictionary<string, double> Scales, List<(long Id, int Type)> Assets);

// emote silhouette camera, tuned live from the admin "Emote thumbs" page. degrees, studs, fov degrees
class SilhouetteCamera
{
	public double Yaw { get; set; }
	public double Pitch { get; set; }
	public double Zoom { get; set; } = 1;
	public double Fov { get; set; } = 20;
	public double OffsetX { get; set; }
	public double OffsetY { get; set; }
	public string Color { get; set; } = "163/162/165"; // grey like the 2021 emote thumbs

	static readonly string FilePath = Path.Combine(Directory.GetCurrentDirectory(), "silhouette.json");
	static readonly System.Text.Json.JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true, PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase, WriteIndented = true };

	public static SilhouetteCamera Load()
	{
		try { return System.Text.Json.JsonSerializer.Deserialize<SilhouetteCamera>(File.ReadAllText(FilePath), Opts) ?? new(); }
		catch { return new(); }
	}

	public static SilhouetteCamera? Parse(string json)
	{
		try { return System.Text.Json.JsonSerializer.Deserialize<SilhouetteCamera>(json, Opts); }
		catch { return null; }
	}

	// clamp so a typo cant send the camera into space
	public SilhouetteCamera Clean()
	{
		Yaw = Math.Clamp(Yaw, -180, 180);
		Pitch = Math.Clamp(Pitch, -80, 80);
		Zoom = Math.Clamp(Zoom, 0.2, 5);
		Fov = Math.Clamp(Fov, 1, 120);
		OffsetX = Math.Clamp(OffsetX, -10, 10);
		OffsetY = Math.Clamp(OffsetY, -10, 10);
		if (!System.Text.RegularExpressions.Regex.IsMatch(Color ?? "", @"^\d{1,3}/\d{1,3}/\d{1,3}$")) Color = "163/162/165";
		return this;
	}

	public void Save() => File.WriteAllText(FilePath, System.Text.Json.JsonSerializer.Serialize(this, Opts));

	public string ToJson() => System.Text.Json.JsonSerializer.Serialize(this, Opts);
}

record GameServerRec(Guid JobId, long PlaceId, int Port, int SoapPort, Process Proc, string JsonPath, DateTime Started);

record JobRec(string Id, DateTime Expires, int Port)
{
	public DateTime Expires { get; set; } = Expires;
}

class WorkerRec
{
	public int Port { get; }
	public Process Proc { get; }
	public string? JobId { get; set; }
	public bool Ready { get; set; }
	public int Jobs { get; set; }
	public bool Retire { get; set; }
	public bool Alive => !Proc.HasExited;
	public WorkerRec(int port, Process proc) { Port = port; Proc = proc; }
}

// a booted gameserver rcc nobody has taken yet
class SpareRec
{
	public int Soap { get; }
	public Process Proc { get; }
	public LogSink Sink { get; }
	public bool Ready { get; set; }
	public SpareRec(int soap, Process proc, LogSink sink) { Soap = soap; Proc = proc; Sink = sink; }
}

// rcc output target that can move from the spare log to the job log once a game takes the rcc
class LogSink
{
	readonly object _l = new();
	StreamWriter? _w;
	string? _path;
	public LogSink(string path) { Open(path); }
	public bool Contains(string text)
	{
		lock (_l)
		{
			try
			{
				_w?.Flush();
				if (_path == null || !File.Exists(_path)) return false;
				using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); // our own writer still has it open
				using var r = new StreamReader(fs);
				return r.ReadToEnd().Contains(text);
			}
			catch { return false; }
		}
	}
	void Open(string path) { _path = path; try { _w = new StreamWriter(path, append: true) { AutoFlush = true }; } catch { _w = null; } }
	public void Write(string line) { lock (_l) { try { _w?.WriteLine(line); } catch { } } }
	public void Switch(string path)
	{
		lock (_l)
		{
			var old = _path;
			try { _w?.Dispose(); } catch { }
			string boot = "";
			try { if (old != null) { boot = File.ReadAllText(old); File.Delete(old); } } catch { }
			Open(path);
			try { if (boot.Length > 0) _w?.Write(boot); } catch { } // boot output stays at the top
		}
	}
	public void Close() { lock (_l) { try { _w?.Dispose(); } catch { } _w = null; } }
}
