using Dapper;
using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Game server logs: the -verbose output the arbiter writes per job (rophix-arbiter\RCC\{version}\jobs\gs-{job}.log,
/// spare processes gs-spare-{port}.log until a job takes them over).
/// </summary>
public class ServerLogsController : AdminBase
{
	private static readonly Regex NameRx = new(@"^gs-([0-9a-f]{32}|spare-\d+)\.log$", RegexOptions.Compiled);

	private readonly Sql _sql;
	private readonly IConfiguration _config;
	private readonly IWebHostEnvironment _env;

	public ServerLogsController(Sql sql, IConfiguration config, IWebHostEnvironment env)
	{
		_sql = sql;
		_config = config;
		_env = env;
	}

	private string ArbiterDir => _config["Arbiter:Dir"] ?? Path.GetFullPath(Path.Combine(_env.ContentRootPath, "..", "..", "..", "..", "..", "rophix-arbiter"));

	// every jobs folder an rcc version (or the old RCCService folder) has
	private IEnumerable<(string version, string dir)> JobDirs()
	{
		var rcc = Path.Combine(ArbiterDir, "RCC");
		if (Directory.Exists(rcc))
			foreach (var v in Directory.GetDirectories(rcc))
				if (Directory.Exists(Path.Combine(v, "jobs"))) yield return (Path.GetFileName(v), Path.Combine(v, "jobs"));
		var old = Path.Combine(ArbiterDir, "RCCService", "jobs");
		if (Directory.Exists(old)) yield return ("RCCService", old);
	}

	private string? Find(string name)
	{
		if (!NameRx.IsMatch(name)) return null;
		return JobDirs().Select(d => Path.Combine(d.dir, name)).Where(System.IO.File.Exists).OrderByDescending(System.IO.File.GetLastWriteTimeUtc).FirstOrDefault();
	}

	[HttpGet("serverlogs")]
	[Perm("system.logs")]
	public async Task<IActionResult> List([FromQuery] string? q, [FromQuery] bool spares = false, [FromQuery] int take = 200)
	{
		var files = JobDirs()
			.SelectMany(d => Directory.GetFiles(d.dir, "gs-*.log").Select(f => (d.version, info: new FileInfo(f))))
			.Where(x => NameRx.IsMatch(x.info.Name) && (spares || !x.info.Name.StartsWith("gs-spare-")))
			.OrderByDescending(x => x.info.LastWriteTimeUtc)
			.ToList();
		// job ids -> the server row (game, place, state, players)
		var ids = files.Select(f => NameRx.Match(f.info.Name).Groups[1].Value).Where(x => x.Length == 32).Select(x => Guid.ParseExact(x, "N")).ToList();
		var rows = (await _sql.TryQueryAsync("games", "SELECT s.Id, s.PlaceId, s.UniverseId, u.Name AS GameName, s.PrivateServerId, s.Status, s.Created, s.LastHeartbeat FROM Servers s LEFT JOIN Universes u ON u.Id = s.UniverseId WHERE s.Id IN (SELECT CAST(value AS uniqueidentifier) FROM OPENJSON(@j))",
			new { j = JsonSerializer.Serialize(ids) })).ToDictionary(r => (Guid)r.Id);
		var kw = (q ?? "").Trim();
		var data = files.Select(f =>
		{
			var key = NameRx.Match(f.info.Name).Groups[1].Value;
			dynamic? s = key.Length == 32 && rows.TryGetValue(Guid.ParseExact(key, "N"), out var r) ? r : null;
			return new
			{
				name = f.info.Name, version = f.version, size = f.info.Length, updated = f.info.LastWriteTimeUtc,
				jobId = key.Length == 32 ? Guid.ParseExact(key, "N").ToString() : null,
				spare = key.StartsWith("spare-"),
				placeId = (long?)s?.PlaceId, universeId = (long?)s?.UniverseId, gameName = (string?)s?.GameName,
				kind = s == null ? null : (long)s.PrivateServerId == -1 ? "TeamCreate" : (long)s.PrivateServerId == -2 ? "TeamTest" : (long)s.PrivateServerId > 0 ? "Private" : "Public",
				status = (string?)s?.Status, created = (DateTime?)s?.Created
			};
		})
		.Where(x => kw == "" || x.name.Contains(kw, StringComparison.OrdinalIgnoreCase) || (x.jobId ?? "").Contains(kw, StringComparison.OrdinalIgnoreCase)
			|| (x.gameName ?? "").Contains(kw, StringComparison.OrdinalIgnoreCase) || x.placeId?.ToString() == kw || x.universeId?.ToString() == kw)
		.Take(Math.Clamp(take, 1, 1000))
		.ToList();
		return Ok(new { total = files.Count, data });
	}

	/// <summary>
	/// The end of one log (or all of it as a download).
	/// </summary>
	[HttpGet("serverlogs/{name}")]
	[Perm("system.logs")]
	[AuditRead]
	public IActionResult Read(string name, [FromQuery] int lines = 500, [FromQuery] string? filter = null, [FromQuery] bool download = false)
	{
		var path = Find(name);
		if (path == null) return Missing("Log not found.");
		AuditTarget("serverlog", name);
		if (download)
		{
			var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			return File(fs, "text/plain", name);
		}
		lines = Math.Clamp(lines, 50, 20000);
		var info = new FileInfo(path);
		return Ok(new { name, size = info.Length, updated = info.LastWriteTimeUtc, lines = Tail(path, lines, filter) });
	}

	// rcc writes while we read: share the handle, only the last few MB
	private static List<string> Tail(string path, int max, string? filter)
	{
		using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		var take = Math.Min(fs.Length, 8L * 1024 * 1024);
		fs.Seek(-take, SeekOrigin.End);
		using var sr = new StreamReader(fs);
		var all = sr.ReadToEnd().Replace("\r\n", "\n").Split('\n');
		IEnumerable<string> rows = take < fs.Length ? all.Skip(1) : all;
		if (!string.IsNullOrWhiteSpace(filter)) rows = rows.Where(l => l.Contains(filter, StringComparison.OrdinalIgnoreCase));
		return rows.Where(l => l.Length > 0).TakeLast(max).Select(l => l.Length > 4000 ? l[..4000] : l).ToList();
	}
}
