using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Same importer as the panel, for scripts holding the internal key (the gateway blocks /i1 from outside).
/// </summary>
[ApiController]
public class InternalImportController : ControllerBase
{

	private readonly ImportJobs _jobs;
	private readonly RobloxImporter _importer;
	private readonly ILogger<InternalImportController> _log;
	private readonly string _key;

	private readonly IServiceScopeFactory _scopes;

	public InternalImportController(ImportJobs jobs, RobloxImporter importer, ILogger<InternalImportController> log, IConfiguration config, IServiceScopeFactory scopes)
	{
		_jobs = jobs;
		_importer = importer;
		_log = log;
		_key = config["Internal:AccessKey"] ?? "";
		_scopes = scopes;
	}

	// one import per id at a time, ids that missed everywhere aren't retried for a while
	private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, Lazy<Task<(bool ok, List<string> log)>>> Running = new();
	private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, DateTime> Misses = new();
	private static readonly TimeSpan MissFor = TimeSpan.FromMinutes(10);

	private bool Open() => !string.IsNullOrEmpty(_key) && Request.Headers["X-Internal-Key"].ToString() == _key;
	private IActionResult Key() => StatusCode(403, new { errors = new[] { new { code = 0, message = "Invalid access key" } } });

	public class Body
	{
		public List<long>? assetIds { get; set; }
		public List<long>? bundleIds { get; set; }
		public bool list { get; set; } = true;
		public bool forSale { get; set; } = true;
		public int? price { get; set; }
		public bool overwrite { get; set; }
		public string? user { get; set; } // roblox user import instead
	}

	public class RedateBody { public long? fromId { get; set; } public int? logLines { get; set; } }

	private ImportJobs.Job? LastRedate() => _jobs.All.FirstOrDefault(j => j.Redate);

	private static object RedateState(ImportJobs.Job j, int lines)
	{
		List<string> log;
		lock (j.Log) log = j.Log.Skip(Math.Max(0, j.Log.Count - lines)).ToList();
		return new { id = j.Id, state = j.State, redated = j.Done, unchanged = j.Unchanged, failed = j.Failed, resumeBelow = j.RedateCursor, created = j.Created, finished = j.Finished, log };
	}

	/// <summary>
	/// Starts the re-date pass (every stored roblox import becomes roblox's newest version by 2021, other versions deleted).
	/// Local only: deploy/redate.py, never the panel. fromId resumes below that id.
	/// </summary>
	[HttpPost("/i1/import/redate")]
	public IActionResult RedateStart([FromBody] RedateBody? b)
	{
		if (!Open()) return Key();
		if (LastRedate() is { State: "Queued" or "Running" } running)
			return Conflict(new { errors = new[] { new { code = 1, message = "A re-date pass is already running (" + running.Id + ")." } } });
		var job = _jobs.StartRedate(0, b?.fromId is > 0 ? b.fromId : null);
		_log.LogWarning("re-date pass {Id} started from a local script{From}", job.Id, b?.fromId is > 0 ? ", below id " + b.fromId : "");
		return Ok(RedateState(job, 0));
	}

	/// <summary>
	/// The newest re-date pass: counts, where to resume, the last log lines.
	/// </summary>
	[HttpGet("/i1/import/redate")]
	public IActionResult RedateStatus([FromQuery] int? lines)
	{
		if (!Open()) return Key();
		var j = LastRedate();
		return j == null ? NotFound(new { errors = new[] { new { code = 0, message = "No re-date pass since admin started." } } }) : Ok(RedateState(j, Math.Clamp(lines ?? 40, 0, 2000)));
	}

	/// <summary>
	/// Stops the running re-date pass after the assets in flight.
	/// </summary>
	[HttpPost("/i1/import/redate/stop")]
	public IActionResult RedateStop()
	{
		if (!Open()) return Key();
		var j = LastRedate();
		return j != null && _jobs.Cancel(j.Id) ? Ok(RedateState(j, 5)) : Conflict(new { errors = new[] { new { code = 0, message = "No re-date pass is running." } } });
	}

	/// <summary>
	/// Starts an import job, poll /i1/import/{id} for the log.
	/// </summary>
	[HttpPost("/i1/import")]
	public IActionResult Start([FromBody] Body b)
	{
		if (!Open()) return Key();
		if (!string.IsNullOrWhiteSpace(b.user)) return Ok(new { id = _jobs.StartUser(b.user.Trim(), 0).Id });
		var job = _jobs.Start((b.assetIds ?? new()).Distinct().Take(200).ToList(),
			new RobloxImporter.Options { List = b.list, ForSale = b.forSale, Price = b.price, Overwrite = b.overwrite, Prerender = true },
			0, (b.bundleIds ?? new()).Distinct().Take(50).ToList());
		return Ok(new { id = job.Id });
	}

	/// <summary>
	/// Imports one asset and waits for it: wayback (up to Importer:WaybackTimestamp) first, then live roblox,
	/// 404 when both miss. AssetDelivery calls this when it doesn't have an asset.
	/// </summary>
	[HttpPost("/i1/import/asset/{assetId:long}")]
	public async Task<IActionResult> ImportOne(long assetId, [FromQuery] DateTimeOffset? cutoff, [FromQuery] bool? overwrite)
	{
		if (!Open()) return Key();
		if (cutoff != null) return await ImportDatedAsync(assetId, cutoff.Value, overwrite == true);
		if (Misses.TryGetValue(assetId, out var until) && until > DateTime.UtcNow)
			return NotFound(new { ok = false, log = new[] { assetId + ": missed recently" } });
		var run = Running.GetOrAdd(assetId, id => new Lazy<Task<(bool, List<string>)>>(() => RunOneAsync(_importer, _log, _scopes, id)));
		try
		{
			var (ok, log) = await run.Value;
			return ok ? Ok(new { ok, log }) : NotFound(new { ok, log });
		}
		finally { Running.TryRemove(new KeyValuePair<long, Lazy<Task<(bool, List<string>)>>>(assetId, run)); }
	}

	/// <summary>
	/// Imports roblox's newest version of an asset by the cutoff (live roblox only), replacing a stored copy when overwrite.
	/// Games pins its template places to what studio 0.461 shipped with this. One at a time per id, not cached as a miss.
	/// </summary>
	private async Task<IActionResult> ImportDatedAsync(long assetId, DateTimeOffset cutoff, bool overwrite)
	{
		var run = Running.GetOrAdd(-assetId, _ => new Lazy<Task<(bool, List<string>)>>(async () =>
		{
			var log = new List<string>();
			bool ok;
			var opt = new RobloxImporter.Options { List = false, ForSale = false, Recursive = false, RootUnlisted = true, Overwrite = overwrite, OverwriteRefs = false, Cutoff = cutoff };
			try { ok = await _importer.ImportAsync(assetId, opt, l => { lock (log) log.Add(l); }, CancellationToken.None); }
			catch (Exception e) { ok = false; log.Add(assetId + ": FAILED, " + e.Message); }
			_log.LogInformation("dated import {Id} by {Cutoff:yyyy-MM-dd}: {Result}", assetId, cutoff, string.Join(" | ", log));
			return (ok, log);
		}));
		try
		{
			var (ok, log) = await run.Value;
			return ok ? Ok(new { ok, log }) : NotFound(new { ok, log });
		}
		finally { Running.TryRemove(new KeyValuePair<long, Lazy<Task<(bool, List<string>)>>>(-assetId, run)); }
	}

	private static async Task<(bool, List<string>)> RunOneAsync(RobloxImporter importer, ILogger log_, IServiceScopeFactory scopes, long id)
	{
		var log = new List<string>();
		bool ok;
		// prefetch refs, client times out before wayback does
		IReadOnlyCollection<long> refs = Array.Empty<long>();
		var opt = new RobloxImporter.Options { List = false, ForSale = false, Recursive = false, RootUnlisted = true, OnRootRefs = r => refs = r.ToList() };
		try { ok = await importer.ImportAsync(id, opt, l => { lock (log) log.Add(l); }, CancellationToken.None); }
		catch (Exception e) { ok = false; log.Add(id + ": FAILED, " + e.Message); }
		if (!ok) Misses[id] = DateTime.UtcNow + MissFor;
		log_.LogInformation("on demand import {Id}: {Result}", id, string.Join(" | ", log));
		if (ok) Prefetch(log_, scopes, refs);
		return (ok, log);
	}

	private const int MaxPrefetch = 40;

	private static void Prefetch(ILogger log, IServiceScopeFactory scopes, IReadOnlyCollection<long> refs)
	{
		foreach (var r in refs.Take(MaxPrefetch))
		{
			if (Misses.TryGetValue(r, out var until) && until > DateTime.UtcNow) continue;
			var added = false;
			var run = Running.GetOrAdd(r, id => { added = true; return new Lazy<Task<(bool, List<string>)>>(() => PrefetchOneAsync(log, scopes, id)); });
			if (!added) continue;
			_ = run.Value.ContinueWith(_ => Running.TryRemove(new KeyValuePair<long, Lazy<Task<(bool, List<string>)>>>(r, run)), TaskScheduler.Default);
		}
	}

	private static async Task<(bool, List<string>)> PrefetchOneAsync(ILogger log, IServiceScopeFactory scopes, long id)
	{
		using var scope = scopes.CreateScope();
		var importer = scope.ServiceProvider.GetRequiredService<RobloxImporter>();
		var lines = new List<string>();
		bool ok;
		var opt = new RobloxImporter.Options { List = false, ForSale = false, Recursive = false, RootUnlisted = true };
		try { ok = await importer.ImportAsync(id, opt, l => { lock (lines) lines.Add(l); }, CancellationToken.None); }
		catch (Exception e) { ok = false; lines.Add(id + ": FAILED, " + e.Message); }
		if (!ok) Misses[id] = DateTime.UtcNow + MissFor;
		log.LogInformation("prefetch import {Id}: {Result}", id, string.Join(" | ", lines));
		return (ok, lines);
	}

	/// <summary>
	/// Job state and log.
	/// </summary>
	[HttpGet("/i1/import/{id}")]
	public IActionResult Get(string id)
	{
		if (!Open()) return Key();
		var j = _jobs.Get(id);
		if (j == null) return NotFound();
		List<string> log;
		lock (j.Log) log = j.Log.ToList();
		return Ok(new { id = j.Id, state = j.State, done = j.Done, failed = j.Failed, log });
	}
}
