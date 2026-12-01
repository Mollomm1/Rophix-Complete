using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Games.Database;

namespace Roblox.Games.Controllers.Internal;

/// <summary>
/// Admin panel actions on games and running servers (internal key only).
/// </summary>
[ApiController]
public class AdminController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly GameServerPool _pool;
	private readonly ILogger<AdminController> _log;
	private readonly string _key;

	public AdminController(AppDbContext db, GameServerPool pool, IConfiguration config, ILogger<AdminController> log)
	{
		_db = db;
		_pool = pool;
		_log = log;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) &&
		string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	private static IActionResult Key() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

	private static IActionResult Gone() => new NotFoundObjectResult(
		new { errors = new[] { new { code = 1, message = "The server does not exist or already shut down." } } });

	/// <summary>
	/// Shuts one server down with the developer shutdown dialog.
	/// </summary>
	[HttpPost("/i1/admin/servers/{jobId:guid}/shutdown")]
	public async Task<IActionResult> Shutdown(Guid jobId)
	{
		if (!KeyOk()) return Key();
		var s = await _db.Servers.FirstOrDefaultAsync(x => x.Id == jobId && x.Status != "Closed");
		if (s == null) return Gone();
		await _pool.ShutdownAsync(s);
		await _db.SaveChangesAsync();
		_log.LogInformation("admin shut down server {Id}", jobId);
		return Ok(new { });
	}

	/// <summary>
	/// Shuts every open server of a universe down.
	/// </summary>
	[HttpPost("/i1/admin/universes/{universeId:long}/shutdown")]
	public async Task<IActionResult> ShutdownUniverse(long universeId)
	{
		if (!KeyOk()) return Key();
		var rows = await _db.Servers.Where(x => x.UniverseId == universeId && x.Status != "Closed").ToListAsync();
		foreach (var s in rows) await _pool.ShutdownAsync(s);
		await _db.SaveChangesAsync();
		return Ok(new { servers = rows.Count });
	}

	public class KickBody { public long userId { get; set; } public string? message { get; set; } }

	/// <summary>
	/// Kicks one player (or everyone with userId 0) with a message.
	/// </summary>
	[HttpPost("/i1/admin/servers/{jobId:guid}/kick")]
	public async Task<IActionResult> Kick(Guid jobId, [FromBody] KickBody b)
	{
		if (!KeyOk()) return Key();
		if (!await _db.Servers.AnyAsync(x => x.Id == jobId && x.Status == "Running")) return Gone();
		var msg = string.IsNullOrWhiteSpace(b.message) ? "You were kicked by a moderator." : b.message.Trim();
		var ok = await _pool.KickAsync(jobId, b.userId, msg);
		return ok ? Ok(new { }) : StatusCode(502, new { errors = new[] { new { code = 2, message = "The game server did not answer." } } });
	}

	public class ExecuteBody { public string? script { get; set; } }

	/// <summary>
	/// Runs lua in a game server's job.
	/// </summary>
	[HttpPost("/i1/admin/servers/{jobId:guid}/execute")]
	public async Task<IActionResult> Execute(Guid jobId, [FromBody] ExecuteBody b)
	{
		if (!KeyOk()) return Key();
		if (string.IsNullOrWhiteSpace(b.script)) return BadRequest(new { errors = new[] { new { code = 3, message = "Script is empty." } } });
		if (!await _db.Servers.AnyAsync(x => x.Id == jobId && x.Status == "Running")) return Gone();
		var ok = await _pool.ExecuteAsync(jobId, b.script);
		_log.LogInformation("admin executed {Len} chars on server {Id}: {Ok}", b.script.Length, jobId, ok);
		return Ok(new { ok });
	}

	public class UniverseBody
	{
		public string? name { get; set; }
		public string? description { get; set; }
		public bool? isActive { get; set; }
		public bool? isFriendsOnly { get; set; }
		public bool? allowPrivateServers { get; set; }
		public bool? isForSale { get; set; }
	}

	/// <summary>
	/// Edits a universe's basics (moderation: make private, rename, strip paid access).
	/// </summary>
	[HttpPatch("/i1/admin/universes/{universeId:long}")]
	public async Task<IActionResult> Patch(long universeId, [FromBody] UniverseBody b)
	{
		if (!KeyOk()) return Key();
		var u = await _db.Universes.FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null) return NotFound(new { errors = new[] { new { code = 1, message = "The universe does not exist." } } });
		if (!string.IsNullOrWhiteSpace(b.name)) u.Name = b.name.Trim();
		if (b.description != null) u.Description = b.description;
		if (b.isActive != null) u.IsActive = b.isActive.Value;
		if (b.isFriendsOnly != null) u.IsFriendsOnly = b.isFriendsOnly.Value;
		if (b.allowPrivateServers != null) u.AllowPrivateServers = b.allowPrivateServers.Value;
		if (b.isForSale != null) u.IsForSale = b.isForSale.Value;
		// private games can't sell access or private servers (same rule as the configure page)
		if (!u.IsActive) { u.IsForSale = false; u.AllowPrivateServers = false; }
		u.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { id = u.Id, name = u.Name, isActive = u.IsActive, isFriendsOnly = u.IsFriendsOnly, allowPrivateServers = u.AllowPrivateServers, isForSale = u.IsForSale });
	}
}
