using System.Collections.Concurrent;

namespace Roblox.Admin.Services;

/// <summary>
/// Runs imports in the background so the panel can poll a log, wayback can take minutes.
/// One job at a time so we dont get rate limited into the ground.
/// </summary>
public class ImportJobs
{

	public class Job
	{
		public string Id { get; init; } = Guid.NewGuid().ToString("N")[..12];
		public List<long> AssetIds { get; init; } = new();
		public List<long> BundleIds { get; init; } = new();
		public string? UserQuery { get; init; } // roblox user import
		public string? GameQuery { get; init; } // roblox game import
		public bool Redate { get; init; } // every stored roblox import back to its newest version by 2021
		public long? RedateFrom { get; init; } // resume below this id (ids go newest first)
		public long? RedateCursor { get; set; } // lowest id handed out so far, resume from here after a restart
		public int Unchanged { get; set; }
		internal long GameOwnerId { get; init; }
		internal string GameOwnerType { get; init; } = "User";
		public string State { get; set; } = "Queued"; // Queued, Running, Done, Cancelled
		public int Done { get; set; }
		public int Failed { get; set; }
		public DateTime Created { get; init; } = DateTime.UtcNow;
		public DateTime? Finished { get; set; }
		public long StartedBy { get; init; }
		public List<string> Log { get; } = new();
		internal RobloxImporter.Options Options { get; init; } = new();
		internal CancellationTokenSource Cts { get; } = new();
	}

	private readonly ConcurrentDictionary<string, Job> _jobs = new();
	private readonly SemaphoreSlim _one = new(1, 1);
	private readonly IServiceScopeFactory _scopes;

	public ImportJobs(IServiceScopeFactory scopes) => _scopes = scopes;

	public IEnumerable<Job> All => _jobs.Values.OrderByDescending(j => j.Created);
	public Job? Get(string id) => _jobs.TryGetValue(id, out var j) ? j : null;

	public Job Start(List<long> ids, RobloxImporter.Options opt, long userId, List<long>? bundleIds = null)
	{
		var job = new Job { AssetIds = ids, BundleIds = bundleIds ?? new(), Options = opt, StartedBy = userId };
		_jobs[job.Id] = job;
		// keep the last 50 jobs
		foreach (var old in _jobs.Values.OrderByDescending(j => j.Created).Skip(50)) _jobs.TryRemove(old.Id, out _);
		_ = Task.Run(() => RunAsync(job));
		return job;
	}

	public Job StartUser(string query, long adminId)
	{
		var job = new Job { UserQuery = query, StartedBy = adminId };
		_jobs[job.Id] = job;
		foreach (var old in _jobs.Values.OrderByDescending(j => j.Created).Skip(50)) _jobs.TryRemove(old.Id, out _);
		_ = Task.Run(() => RunAsync(job));
		return job;
	}

	public Job StartGame(string query, long ownerId, string ownerType, long adminId)
	{
		var job = new Job { GameQuery = query, GameOwnerId = ownerId, GameOwnerType = ownerType, StartedBy = adminId };
		_jobs[job.Id] = job;
		foreach (var old in _jobs.Values.OrderByDescending(j => j.Created).Skip(50)) _jobs.TryRemove(old.Id, out _);
		_ = Task.Run(() => RunAsync(job));
		return job;
	}

	public Job StartRedate(long adminId, long? fromId)
	{
		var job = new Job { Redate = true, RedateFrom = fromId, StartedBy = adminId };
		_jobs[job.Id] = job;
		foreach (var old in _jobs.Values.OrderByDescending(j => j.Created).Skip(50)) _jobs.TryRemove(old.Id, out _);
		_ = Task.Run(() => RunAsync(job));
		return job;
	}


	private async Task RedateAsync(Job job, Action<string> log)
	{
		var ct = job.Cts.Token;
		var opt = new RobloxImporter.Options
		{
			// root only: refetch it at its 2021 version, pull in pieces that version needs and we lack, leave the catalog alone
			List = false, ForSale = false, Overwrite = true, OverwriteRefs = false, Recursive = true, LiveOnly = true, Prerender = true
		};
		using var scope = _scopes.CreateScope();
		var internalApi = scope.ServiceProvider.GetRequiredService<Internal>();
		var queue = System.Threading.Channels.Channel.CreateBounded<(long id, int type)>(200);
		var seen = 0;
		var producer = Task.Run(async () =>
		{
			try
			{
				long? after = job.RedateFrom;
				while (!ct.IsCancellationRequested)
				{
					var page = await internalApi.GetAsync("assetdelivery", "/i1/assets/search?take=120" + (after != null ? "&after=" + after : ""));
					if (!page.Ok || page.Body is not { } body) { log("FAILED to list assets (" + page.Status + "), stopping"); break; }
					var rows = body.GetProperty("data").EnumerateArray().ToList();
					foreach (var r in rows)
					{
						var id = r.GetProperty("id").GetInt64();
						after = id;
						if (r.GetProperty("isLocal").GetBoolean()) continue;
						var type = r.GetProperty("assetTypeId").GetInt32();
						if (RobloxImporter.Unversioned.Contains(type)) continue; // what's stored is the only version there is
						seen++;
						await queue.Writer.WriteAsync((id, type), ct);
					}
					if (!body.GetProperty("more").GetBoolean() || rows.Count == 0) break;
				}
			}
			catch (OperationCanceledException) { }
			finally { queue.Writer.TryComplete(); }
		});
		// a few at once: each asset is ~10 small header requests to roblox before the one download
		var workers = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
		{
			using var ws = _scopes.CreateScope();
			var importer = ws.ServiceProvider.GetRequiredService<RobloxImporter>();
			try
			{
				await foreach (var (id, type) in queue.Reader.ReadAllAsync(ct))
				{
					lock (job) if (job.RedateCursor == null || id < job.RedateCursor) job.RedateCursor = id;
					var lines = new List<string>();
					var same = false;
					void Line(string l) { lines.Add(l); if (l.Contains(": unchanged, already ")) same = true; }
					bool ok;
					try { ok = await importer.ImportAsync(id, opt, Line, ct) && importer.LastMissing == 0; }
					catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
					catch (Exception e) { ok = false; Line(id + ": FAILED, " + e.GetType().Name + " " + e.Message); }
					lock (job)
					{
						if (!ok) job.Failed++;
						else if (same) job.Unchanged++;
						else job.Done++;
					}
					// unchanged ones would bury the log, only what moved or failed is kept
					if (!ok || !same) foreach (var l in lines) log(l);
					var n = job.Done + job.Failed + job.Unchanged;
					if (n % 250 == 0) log("progress: " + n + " checked, " + job.Done + " re-dated, " + job.Unchanged + " already right, " + job.Failed + " failed; resume below id " + job.RedateCursor);
				}
			}
			catch (OperationCanceledException) { }
		})).ToList();
		await Task.WhenAll(workers.Append(producer));
		log("checked " + seen + " versioned roblox imports" + (job.RedateCursor != null ? ", lowest id " + job.RedateCursor : ""));
	}

	public bool Cancel(string id)
	{
		if (!_jobs.TryGetValue(id, out var j) || j.State is "Done" or "Cancelled" || j.Cts.IsCancellationRequested) return false;
		lock (j.Log) j.Log.Add(DateTime.UtcNow.ToString("HH:mm:ss") + " cancelling...");
		j.Cts.Cancel();
		return true;
	}

	private async Task RunAsync(Job job)
	{
		void Log(string line)
		{
			lock (job.Log)
			{
				job.Log.Add(DateTime.UtcNow.ToString("HH:mm:ss") + " " + line);
				if (job.Log.Count > 6000) job.Log.RemoveRange(0, 1000); // a re-date pass runs for hours
			}
		}
		try { await _one.WaitAsync(job.Cts.Token); }
		catch (OperationCanceledException)
		{
			// cancelled while queued behind another job
			job.State = "Cancelled";
			job.Finished = DateTime.UtcNow;
			Log("cancelled before it started");
			return;
		}
		try
		{
			job.State = "Running";
			using var scope = _scopes.CreateScope();
			var importer = scope.ServiceProvider.GetRequiredService<RobloxImporter>();
			if (job.UserQuery != null && !job.Cts.IsCancellationRequested)
			{
				Log("importing roblox user " + job.UserQuery);
				try
				{
					if (await scope.ServiceProvider.GetRequiredService<RobloxUserImporter>().ImportAsync(job.UserQuery, Log, job.Cts.Token)) job.Done++;
					else job.Failed++;
				}
				catch (OperationCanceledException) when (job.Cts.IsCancellationRequested) { }
				catch (Exception e) { job.Failed++; Log("FAILED, " + e.GetType().Name + " " + e.Message); }
			}
			if (job.Redate && !job.Cts.IsCancellationRequested)
			{
				Log("re-dating roblox imports to their newest version by 2021" + (job.RedateFrom != null ? ", below id " + job.RedateFrom : ""));
				await RedateAsync(job, Log);
			}
			if (job.GameQuery != null && !job.Cts.IsCancellationRequested)
			{
				Log("importing roblox game " + job.GameQuery);
				try
				{
					if (await scope.ServiceProvider.GetRequiredService<RobloxGameImporter>().ImportAsync(job.GameQuery, job.GameOwnerId, job.GameOwnerType, Log, job.Cts.Token)) job.Done++;
					else job.Failed++;
				}
				catch (OperationCanceledException) when (job.Cts.IsCancellationRequested) { }
				catch (Exception e) { job.Failed++; Log("FAILED, " + e.GetType().Name + " " + e.Message); }
			}
			foreach (var id in job.AssetIds)
			{
				if (job.Cts.IsCancellationRequested) break;
				Log("importing " + id);
				try
				{
					// in, but with pieces missing (it'd render broken) counts as failed so it gets looked at
					if (await importer.ImportAsync(id, job.Options, Log, job.Cts.Token) && importer.LastMissing == 0) job.Done++;
					else job.Failed++;
				}
				catch (OperationCanceledException) when (job.Cts.IsCancellationRequested) { break; }
				catch (Exception e)
				{
					job.Failed++;
					Log(id + ": FAILED, " + e.GetType().Name + " " + e.Message);
				}
			}
			foreach (var id in job.BundleIds)
			{
				if (job.Cts.IsCancellationRequested) break;
				Log("importing bundle " + id);
				try
				{
					if (await importer.ImportBundleAsync(id, job.Options, Log, job.Cts.Token) && importer.LastMissing == 0) job.Done++;
					else job.Failed++;
				}
				catch (OperationCanceledException) when (job.Cts.IsCancellationRequested) { break; }
				catch (Exception e)
				{
					job.Failed++;
					Log("bundle " + id + ": FAILED, " + e.GetType().Name + " " + e.Message);
				}
			}
			job.State = job.Cts.IsCancellationRequested ? "Cancelled" : "Done";
			Log(job.State.ToLowerInvariant() + ": " + job.Done + " ok, " + job.Failed + " failed");
		}
		finally
		{
			job.Finished = DateTime.UtcNow;
			_one.Release();
		}
	}
}
