using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.PrivateMessages.Database;
using Roblox.PrivateMessages.Database.Models;

namespace Roblox.PrivateMessages.Controllers;

// News tab on /my/messages, posted from the admin panel through /i1/announcements
[ApiController]
[ApiExplorerSettings(GroupName = "v1")]
public class AnnouncementsController : ControllerBase
{

	private const int ShownCount = 20; // 2021 news tab showed the latest few, no paging

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly string _key;

	public AnnouncementsController(AppDbContext db, AuthClient auth, IConfiguration config)
	{
		_db = db;
		_auth = auth;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	private bool KeyOk() => !string.IsNullOrEmpty(_key) && string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	private static object Details(Announcement a, bool read) => new
	{
		id = a.Id,
		isRead = read,
		sender = new { id = 0, name = "Roblox", displayName = "Roblox" }, // news came from Roblox, user 1 here is a real account so no id
		subject = a.Subject,
		body = a.Body,
		created = a.Created,
		updated = a.Updated
	};

	/// <summary>
	/// Return news notification for Private Message page
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpGet("/v1/announcements")]
	public async Task<IActionResult> Get()
	{
		var me = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		if (me == null) return Denied();
		var rows = await _db.Announcements.OrderByDescending(x => x.Id).Take(ShownCount).ToListAsync();
		var ids = rows.Select(r => r.Id).ToList();
		var read = (await _db.AnnouncementReads.Where(x => x.UserId == me.UserId && ids.Contains(x.AnnouncementId)).Select(x => x.AnnouncementId).ToListAsync()).ToHashSet();
		return Ok(new { collection = rows.Select(a => Details(a, read.Contains(a.Id))), totalCollectionSize = rows.Count });
	}

	/// <summary>
	/// How many unread announcements the News tab has (the tab and sidenav badges).
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpGet("/v1/announcements/metadata")]
	public async Task<IActionResult> Metadata()
	{
		var me = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		if (me == null) return Denied();
		var shown = _db.Announcements.OrderByDescending(x => x.Id).Take(ShownCount).Select(x => x.Id);
		var unread = await shown.CountAsync(id => !_db.AnnouncementReads.Any(r => r.UserId == me.UserId && r.AnnouncementId == id));
		return Ok(new { numOfAnnouncements = unread });
	}

	/// <summary>
	/// Marks a news item read when it's opened.
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpPost("/v1/announcements/{id}/mark-read")]
	public async Task<IActionResult> MarkRead(long id)
	{
		var me = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		if (me == null) return Denied();
		if (!await _db.Announcements.AnyAsync(x => x.Id == id)) return NotFound();
		if (!await _db.AnnouncementReads.AnyAsync(x => x.UserId == me.UserId && x.AnnouncementId == id))
		{
			_db.AnnouncementReads.Add(new AnnouncementRead { UserId = me.UserId, AnnouncementId = id, Created = DateTime.UtcNow });
			try { await _db.SaveChangesAsync(); } catch (DbUpdateException) { } // double click, already read
		}
		return Ok(new { });
	}

	public class PostBody { public long senderId { get; set; } public string? subject { get; set; } public string? body { get; set; } }

	[HttpGet("/i1/announcements")]
	public async Task<IActionResult> List()
	{
		if (!KeyOk()) return StatusCode(403);
		var rows = await _db.Announcements.OrderByDescending(x => x.Id).Take(100).ToListAsync();
		return Ok(new { data = rows.Select(a => new { id = a.Id, senderId = a.SenderId, subject = a.Subject, body = a.Body, created = a.Created }) });
	}

	[HttpPost("/i1/announcements")]
	public async Task<IActionResult> Post([FromBody] PostBody b)
	{
		if (!KeyOk()) return StatusCode(403);
		var subject = (b.subject ?? "").Trim();
		var body = (b.body ?? "").Trim();
		if (subject.Length == 0 || subject.Length > 100) return BadRequest(new { errors = new[] { new { code = 0, message = "Subject must be 1 to 100 characters." } } });
		if (body.Length == 0 || body.Length > 5000) return BadRequest(new { errors = new[] { new { code = 0, message = "Body must be 1 to 5000 characters." } } });
		var now = DateTime.UtcNow;
		var a = new Announcement { SenderId = b.senderId, Subject = subject, Body = body, Created = now, Updated = now };
		_db.Announcements.Add(a);
		await _db.SaveChangesAsync();
		return Ok(new { id = a.Id });
	}

	[HttpDelete("/i1/announcements/{id}")]
	public async Task<IActionResult> Delete(long id)
	{
		if (!KeyOk()) return StatusCode(403);
		await _db.AnnouncementReads.Where(x => x.AnnouncementId == id).ExecuteDeleteAsync();
		var n = await _db.Announcements.Where(x => x.Id == id).ExecuteDeleteAsync();
		return n == 0 ? NotFound() : Ok(new { });
	}

}
