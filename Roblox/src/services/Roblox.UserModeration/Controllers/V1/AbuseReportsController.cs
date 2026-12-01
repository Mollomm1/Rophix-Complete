using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.UserModeration.Database;
using Roblox.UserModeration.Database.Models;

namespace Roblox.UserModeration.Controllers.V1;

public static class AbuseReports
{
	// what the site's report pages can point at
	public static readonly string[] Types = { "User", "Asset", "Badge", "Message", "GameUpdate", "Group" };

	// the report form's subjects
	public static readonly string[] Categories =
	{
		"Swearing", "PersonalInfo", "Bullying", "Dating", "Exploiting", "AccountTheft",
		"InappropriateContent", "RealLifeThreats", "InaccurateMaturity", "Other"
	};

	public const int PerHour = 20;

	public static string? Type(string? s) => Types.FirstOrDefault(t => string.Equals(t, s?.Trim(), StringComparison.OrdinalIgnoreCase));
	public static string? Category(string? s) => Categories.FirstOrDefault(c => string.Equals(c, s?.Trim(), StringComparison.OrdinalIgnoreCase));

	public static string? Cut(string? s, int max)
	{
		s = s?.Trim();
		if (string.IsNullOrEmpty(s)) return null;
		return s.Length <= max ? s : s[..max];
	}

	/// <summary>
	/// Saves a report unless the reporter is over their hourly limit. A repeat of a report that's still open counts as done.
	/// </summary>
	public static async Task<string?> AddAsync(AppDbContext db, AbuseReport r)
	{
		var now = DateTime.UtcNow;
		r.Created = now;
		var hour = now.AddHours(-1);
		if (await db.AbuseReports.CountAsync(x => x.ReporterId == r.ReporterId && x.Created > hour) >= PerHour)
			return "You've sent a lot of reports. Try again later.";
		var day = now.AddDays(-1);
		if (await db.AbuseReports.AnyAsync(x => x.ReporterId == r.ReporterId && x.TargetType == r.TargetType && x.TargetId == r.TargetId
			&& x.Status == "Open" && x.Created > day && x.Source == r.Source))
			return null; // already waiting for a moderator
		db.AbuseReports.Add(r);
		await db.SaveChangesAsync();
		return null;
	}
}

/// <summary>
/// Report abuse from the site.
/// </summary>
[ApiController]
[Route("/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class AbuseReportsController : ControllerBase
{
	private readonly AuthClient _auth;
	private readonly AppDbContext _db;

	public AbuseReportsController(AuthClient auth, AppDbContext db)
	{
		_auth = auth;
		_db = db;
	}

	private static IActionResult Fail(int status, int code, string message) =>
		new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };

	public class ReportRequest
	{
		/// <summary>User, Asset, Badge, Message, GameUpdate or Group.</summary>
		public string? targetType { get; set; }
		public long targetId { get; set; }
		/// <summary>One of the report form's subjects (Swearing, Bullying, ... Other).</summary>
		public string? category { get; set; }
		public string? comment { get; set; }
	}

	/// <summary>
	/// Reports a user or something they made. Moderators see it in the admin panel.
	/// </summary>
	/// <response code="200">The report was received.</response>
	/// <response code="400">1: Invalid report target.<br />2: Please select a category.<br />3: You can't report yourself.</response>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	/// <response code="403">0: Token Validation Failed</response>
	/// <response code="429">4: Too many reports.</response>
	[HttpPost("abuse-reports")]
	public async Task<IActionResult> Report([FromBody] ReportRequest r)
	{
		var me = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		if (me == null) return Fail(401, 0, "Authorization has been denied for this request.");
		if (!string.IsNullOrEmpty(me.CsrfToken) && Request.Headers["X-CSRF-TOKEN"].ToString() != me.CsrfToken)
		{
			Response.Headers["x-csrf-token"] = me.CsrfToken;
			return Fail(403, 0, "Token Validation Failed");
		}
		var type = AbuseReports.Type(r.targetType);
		if (type == null || r.targetId <= 0) return Fail(400, 1, "Invalid report target.");
		var category = AbuseReports.Category(r.category);
		if (category == null) return Fail(400, 2, "Please select a category.");
		if (type == "User" && r.targetId == me.UserId) return Fail(400, 3, "You can't report yourself.");
		var err = await AbuseReports.AddAsync(_db, new AbuseReport
		{
			ReporterId = me.UserId,
			TargetType = type,
			TargetId = r.targetId,
			AbuserId = type == "User" ? r.targetId : null, // the panel works out the rest
			Category = category,
			Comment = AbuseReports.Cut(r.comment, 1000),
			Source = "Web"
		});
		return err == null ? Ok(new { }) : Fail(429, 4, err);
	}
}

/// <summary>
/// The 2021 client's in-game report menu (Players:ReportAbuse) posts here as XML:
/// &lt;report userID placeID gameJobID&gt;&lt;comment&gt;AbuserID:1;Swearing;text&lt;/comment&gt;&lt;messages&gt;&lt;message userID&gt;...
/// </summary>
[ApiExplorerSettings(IgnoreApi = true)]
public class InGameReportController : ControllerBase
{
	private static readonly Regex Abuser = new(@"^\s*AbuserID\s*:\s*(\d+)\s*;\s*([^;]*?)\s*;(.*)$", RegexOptions.Singleline | RegexOptions.IgnoreCase);

	private readonly AuthClient _auth;
	private readonly AppDbContext _db;
	private readonly ILogger<InGameReportController> _log;

	public InGameReportController(AuthClient auth, AppDbContext db, ILogger<InGameReportController> log)
	{
		_auth = auth;
		_db = db;
		_log = log;
	}

	private static long? Long(XElement e, string name) =>
		e.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, name, StringComparison.OrdinalIgnoreCase)) is { } a && long.TryParse(a.Value, out var v) && v > 0 ? v : null;

	private static string? Str(XElement e, string name) =>
		e.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, name, StringComparison.OrdinalIgnoreCase))?.Value;

	[HttpPost("/AbuseReport/InGameChatHandler.ashx")]
	[RequestSizeLimit(128 * 1024)]
	public async Task<IActionResult> Report()
	{
		string body;
		using (var sr = new StreamReader(Request.Body, Encoding.UTF8))
			body = await sr.ReadToEndAsync();

		XElement root;
		try
		{
			using var xr = XmlReader.Create(new StringReader(body), new XmlReaderSettings
			{
				DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 128 * 1024
			});
			root = XElement.Load(xr);
		}
		catch (Exception e)
		{
			_log.LogInformation("in-game report not readable: {Error}", e.Message);
			return BadRequest();
		}

		// the session when the client sent it; otherwise the id it claims, marked as such for the moderators
		var me = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		var reporter = me?.UserId ?? Long(root, "userID");
		if (reporter == null) return Unauthorized();

		var placeId = Long(root, "placeID");
		var comment = root.Elements().FirstOrDefault(x => x.Name.LocalName.Equals("comment", StringComparison.OrdinalIgnoreCase))?.Value ?? "";
		long? abuser = null;
		var category = "Other";
		var m = Abuser.Match(comment);
		if (m.Success)
		{
			if (long.TryParse(m.Groups[1].Value, out var a) && a > 0) abuser = a;
			if (m.Groups[2].Value.Length > 0) category = AbuseReports.Cut(m.Groups[2].Value, 32)!;
			comment = m.Groups[3].Value;
		}
		if (abuser == reporter) abuser = null;
		if (abuser == null && placeId == null) return BadRequest();

		var chat = new StringBuilder();
		foreach (var line in root.Descendants().Where(x => x.Name.LocalName.Equals("message", StringComparison.OrdinalIgnoreCase)))
		{
			var text = line.Value.Trim();
			if (text.Length == 0) continue;
			chat.Append(Long(line, "userID")?.ToString() ?? "?").Append(": ").Append(text.Replace('\n', ' ')).Append('\n');
			if (chat.Length > 4000) break;
		}

		var err = await AbuseReports.AddAsync(_db, new AbuseReport
		{
			ReporterId = reporter.Value,
			ReporterVerified = me != null,
			TargetType = abuser != null ? "User" : "Place",
			TargetId = abuser ?? placeId!.Value,
			AbuserId = abuser,
			Category = category,
			Comment = AbuseReports.Cut(comment, 1000),
			Source = "InGame",
			PlaceId = placeId,
			JobId = AbuseReports.Cut(Str(root, "gameJobID"), 64),
			ChatLog = AbuseReports.Cut(chat.ToString(), 4000)
		});
		if (err != null) return StatusCode(429);
		return Content("OK", "text/plain");
	}
}
