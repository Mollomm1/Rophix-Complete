using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Roblox.Admin.Services;

/// <summary>
/// setup.rophix.lol deploys (rophix-setup\cdn, written by publish.py): versions per product, switching the
/// current one, and publishing an uploaded build zip.
/// </summary>
public class Deployments
{
	public record Product(string Key, string VersionFile, string AppPackage, string Exe, string Bootstrapper);

	public static readonly Product[] Products =
	{
		new("player", "version", "RobloxApp.zip", "RobloxPlayerBeta.exe", "RophixPlayerLauncher.exe"),
		new("studio", "versionQTStudio", "RobloxStudio.zip", "RobloxStudioBeta.exe", "RophixStudioLauncherBeta.exe"),
		new("rcc", "versionRCCService", "RCCService.zip", "RCCService.exe", "RophixRCCServiceBootstrapper.exe"),
	};

	public string SetupDir { get; }
	public string Cdn => Path.Combine(SetupDir, "cdn");
	private readonly string _python;
	private readonly ILogger<Deployments> _log;

	public Deployments(IConfiguration config, IWebHostEnvironment env, ILogger<Deployments> log)
	{
		_log = log;
		SetupDir = config["Deploy:SetupDir"] ?? Path.GetFullPath(Path.Combine(env.ContentRootPath, "..", "..", "..", "..", "..", "rophix-setup"));
		_python = config["Deploy:Python"] ?? "py";
	}

	public static Product? Find(string key) => Products.FirstOrDefault(p => p.Key == key);

	public string? Current(Product p)
	{
		var f = Path.Combine(Cdn, p.VersionFile);
		return File.Exists(f) ? File.ReadAllText(f).Trim() : null;
	}

	public record VersionInfo(string Version, DateTime Published, long Size, int Packages, int Files, string? FileVersion, bool Current, bool HasBootstrapper);

	// every version of a product still on the cdn, newest first. the app package names which product it is
	public List<VersionInfo> Versions(Product p)
	{
		var list = new List<VersionInfo>();
		if (!Directory.Exists(Cdn)) return list;
		var cur = Current(p);
		var history = FileVersions();
		foreach (var m in Directory.GetFiles(Cdn, "version-*-rbxPkgManifest.txt"))
		{
			var name = Path.GetFileName(m);
			var ver = name[..^"-rbxPkgManifest.txt".Length];
			var lines = File.ReadAllLines(m).Select(l => l.Trim()).Where(l => l != "").ToList();
			var pkgs = new List<(string name, long size)>();
			for (var i = 1; i + 3 < lines.Count; i += 4)
				pkgs.Add((lines[i], long.TryParse(lines[i + 2], out var s) ? s : 0));
			if (!pkgs.Any(x => x.name == p.AppPackage)) continue;
			var fileManifest = Path.Combine(Cdn, ver + "-rbxManifest.txt");
			var files = File.Exists(fileManifest) ? File.ReadAllLines(fileManifest).Count(l => l.Trim() != "") / 2 : 0;
			list.Add(new VersionInfo(ver, File.GetLastWriteTimeUtc(m), pkgs.Sum(x => x.size), pkgs.Count, files, history.GetValueOrDefault(ver), ver == cur,
				File.Exists(Path.Combine(Cdn, ver + "-" + p.Bootstrapper))));
		}
		return list.OrderByDescending(v => v.Published).ToList();
	}

	// DeployHistory.txt: "New WindowsPlayer version-x at ..., file version: 0, 479, 0, 422568...Done!"
	private Dictionary<string, string> FileVersions()
	{
		var map = new Dictionary<string, string>();
		var f = Path.Combine(Cdn, "DeployHistory.txt");
		if (!File.Exists(f)) return map;
		var rx = new System.Text.RegularExpressions.Regex(@"^New \S+ (version-[0-9a-f]+) at .*?, file version: (.+?)\.\.\.Done!");
		foreach (var line in File.ReadAllLines(f))
		{
			var m = rx.Match(line.Trim());
			if (m.Success) map[m.Groups[1].Value] = m.Groups[2].Value;
		}
		return map;
	}

	public string? SetCurrent(Product p, string version)
	{
		if (!System.Text.RegularExpressions.Regex.IsMatch(version, "^version-[0-9a-f]{16}$")) return "Unknown version.";
		if (!Versions(p).Any(v => v.Version == version)) return "That version is not on the setup server.";
		var target = Path.Combine(Cdn, p.VersionFile);
		File.WriteAllText(target + ".tmp", version);
		File.Move(target + ".tmp", target, true);
		// the site download is the bootstrapper of the current version
		var boot = Path.Combine(Cdn, version + "-" + p.Bootstrapper);
		if (File.Exists(boot)) File.Copy(boot, Path.Combine(Cdn, p.Bootstrapper), true);
		return null;
	}

	public string? DeleteVersion(Product p, string version)
	{
		if (!System.Text.RegularExpressions.Regex.IsMatch(version, "^version-[0-9a-f]{16}$")) return "Unknown version.";
		if (Current(p) == version) return "The current version can't be deleted.";
		if (!Versions(p).Any(v => v.Version == version)) return "That version is not on the setup server.";
		foreach (var f in Directory.GetFiles(Cdn, version + "-*")) File.Delete(f);
		return null;
	}

	// --- publish jobs

	public class Job
	{
		public string Id { get; init; } = Guid.NewGuid().ToString("N")[..12];
		public string Product { get; init; } = "";
		public string FileName { get; init; } = "";
		public long StartedBy { get; init; }
		public DateTime Created { get; init; } = DateTime.UtcNow;
		public DateTime? Finished { get; set; }
		public string State { get; set; } = "Running"; // Running, Done, Failed
		public string? Version { get; set; }
		public string? ExeMd5 { get; set; }
		public List<string> Log { get; } = new();
		public void Add(string s) { lock (Log) Log.Add(DateTime.UtcNow.ToString("HH:mm:ss") + "  " + s); }
	}

	private readonly ConcurrentDictionary<string, Job> _jobs = new();
	private readonly SemaphoreSlim _one = new(1, 1);
	public IEnumerable<Job> Jobs => _jobs.Values.OrderByDescending(j => j.Created);
	public Job? Get(string id) => _jobs.TryGetValue(id, out var j) ? j : null;

	// zip already saved to disk; unpack, find the folder holding the exe, publish.py --src it
	public Job Start(Product p, string zipPath, string fileName, long adminId, bool force)
	{
		var job = new Job { Product = p.Key, FileName = fileName, StartedBy = adminId };
		_jobs[job.Id] = job;
		foreach (var old in _jobs.Values.OrderByDescending(j => j.Created).Skip(20)) _jobs.TryRemove(old.Id, out _);
		_ = Task.Run(() => RunAsync(job, p, zipPath, force));
		return job;
	}

	private async Task RunAsync(Job job, Product p, string zipPath, bool force)
	{
		await _one.WaitAsync();
		var dir = Path.Combine(SetupDir, "staging", p.Key + "-" + job.Id);
		try
		{
			job.Add("Unpacking " + job.FileName);
			ZipFile.ExtractToDirectory(zipPath, dir, true);
			var exe = Directory.GetFiles(dir, p.Exe, SearchOption.AllDirectories).OrderBy(x => x.Length).FirstOrDefault();
			if (exe == null) throw new InvalidOperationException(p.Exe + " is not in the zip.");
			var root = Path.GetDirectoryName(exe)!;
			job.Add("Build folder: " + Path.GetRelativePath(dir, root).Replace('\\', '/'));
			using (var md5 = MD5.Create())
			using (var s = File.OpenRead(exe))
				job.ExeMd5 = Convert.ToHexString(md5.ComputeHash(s)).ToLowerInvariant();
			job.Add(p.Exe + " md5 " + job.ExeMd5);
			var psi = new ProcessStartInfo(_python)
			{
				WorkingDirectory = SetupDir,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				UseShellExecute = false,
				CreateNoWindow = true
			};
			foreach (var a in new[] { "-I", Path.Combine(SetupDir, "publish.py"), p.Key, "--src", root }) psi.ArgumentList.Add(a);
			if (force) psi.ArgumentList.Add("--force");
			using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start publish.py.");
			var outTask = Task.Run(async () => { string? l; while ((l = await proc.StandardOutput.ReadLineAsync()) != null) job.Add(l); });
			var errTask = Task.Run(async () => { string? l; while ((l = await proc.StandardError.ReadLineAsync()) != null) job.Add(l); });
			await proc.WaitForExitAsync();
			await Task.WhenAll(outTask, errTask);
			if (proc.ExitCode != 0) throw new InvalidOperationException("publish.py exited with " + proc.ExitCode + ".");
			job.Version = Current(p);
			job.State = "Done";
			job.Add("Current version " + job.Version);
		}
		catch (Exception e)
		{
			job.State = "Failed";
			job.Add("Failed: " + e.Message);
			_log.LogError(e, "deploy {Product} failed", p.Key);
		}
		finally
		{
			job.Finished = DateTime.UtcNow;
			try { Directory.Delete(dir, true); } catch { }
			try { File.Delete(zipPath); } catch { }
			_one.Release();
		}
	}
}
