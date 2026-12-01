using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.UserModeration.Controllers.V1;
using Roblox.UserModeration.Database;
using Roblox.UserModeration.Database.Models;

namespace Roblox.UserModeration.Controllers.Internal;

/// <summary>
/// Player launcher anticheat detections (games forwards them). Each one becomes an abuse report from "nobody"
/// (reporter 0, source Launcher, category Exploiting) so moderators see them in the admin Reports page; like any
/// report it never punishes anyone by itself. The same finding for the same user while it's still open is kept once.
/// </summary>
[ApiController]
[Route("/i1")]
[ApiExplorerSettings(GroupName = "i1")]
public class AnticheatController : ControllerBase
{
	public const string Source = "Launcher"; // AbuseReport.Source is 8 chars max

	private readonly AppDbContext _db;
	private readonly string _key;

	public AnticheatController(AppDbContext db, IConfiguration config)
	{
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) && Request.Headers["X-Internal-Key"].ToString() == _key;

	public class DetectionRequest
	{
		public long userId { get; set; }
		/// <summary>debugger, blocked_module, unsigned_module, cheat_process, private_exec, files_modified, ...</summary>
		public string? kind { get; set; }
		public string? detail { get; set; }
		/// <summary>kill: the launcher closed the client. report: it only told us.</summary>
		public string? action { get; set; }
		public long? placeId { get; set; }
		public string? jobId { get; set; }
		public string? launcherVersion { get; set; }
	}

	/// <summary>
	/// Files a launcher anticheat detection as an open abuse report about the user.
	/// </summary>
	[HttpPost("anticheat-detections")]
	public async Task<IActionResult> Detection([FromBody] DetectionRequest r)
	{
		if (!KeyOk()) return StatusCode(403, new { errors = new[] { new { code = 0, message = "Invalid access key" } } });
		if (r.userId <= 0) return BadRequest(new { errors = new[] { new { code = 1, message = "Invalid user." } } });
		var kind = AbuseReports.Cut(r.kind, 32) ?? "unknown";
		var action = r.action == "kill" ? "closed the client" : "reported only";
		var comment = AbuseReports.Cut($"Anticheat: {kind} ({action}). {r.detail}" + (string.IsNullOrEmpty(r.launcherVersion) ? "" : $" [launcher {r.launcherVersion}]"), 1000)!;
		var day = DateTime.UtcNow.AddDays(-1);
		// a client that keeps getting caught on every launch is one finding, not a page of them
		if (await _db.AbuseReports.AnyAsync(x => x.Source == Source && x.AbuserId == r.userId && x.Status == "Open" && x.Created > day && x.Comment == comment))
			return Ok(new { duplicate = true });
		var report = new AbuseReport
		{
			ReporterId = 0,
			ReporterVerified = true,
			TargetType = "User",
			TargetId = r.userId,
			AbuserId = r.userId,
			Category = "Exploiting",
			Comment = comment,
			Source = Source,
			PlaceId = r.placeId is > 0 ? r.placeId : null,
			JobId = AbuseReports.Cut(r.jobId, 64),
			Created = DateTime.UtcNow,
		};
		_db.AbuseReports.Add(report);
		await _db.SaveChangesAsync();
		return Ok(new { id = report.Id });
	}
}
