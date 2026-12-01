using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.PrivateMessages.Api.Models;
using Roblox.PrivateMessages.Database;
using Roblox.PrivateMessages.Database.Models;
using Roblox.Users.Client;

namespace Roblox.PrivateMessages.Controllers;
[ApiController]
[Route("/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class MessagesController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly UsersClient _users;

	private readonly Roblox.AccountSettings.Client.PrivacyClient _privacy;

	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public MessagesController(AppDbContext db, AuthClient auth, UsersClient users, Roblox.AccountSettings.Client.PrivacyClient privacy,
		Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_filter = filter;
		_privacy = privacy;
		_db = db;
		_auth = auth;
		_users = users;
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	private static IActionResult Fail(int code, string message, int status = 400) => new ObjectResult(
		new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private async Task<long?> MeAsync()
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]); // check session
		return check?.UserId;
	}

	private async Task<object> DetailsAsync(Message m)
	{
		InternalUser? sender = null, recipient = null;
		try { sender = await _users.GetByIdAsync(m.SenderId); } catch { }
		try { recipient = await _users.GetByIdAsync(m.RecipientId); } catch { }

		object Skinny(InternalUser? u, long id) => new
		{
			id,
			name = u?.Name ?? ("User" + id),
			displayName = u?.DisplayName ?? u?.Name ?? ("User" + id)
		};

		return new
		{
			id = m.Id,
			sender = Skinny(sender, m.SenderId),
			recipient = Skinny(recipient, m.RecipientId),
			subject = m.Subject,
			body = m.Body,
			created = m.Created,
			updated = m.Updated,
			isRead = m.IsRead,
			isSystemMessage = m.IsSystemMessage,
			isReportAbuseDisplayed = !m.IsSystemMessage
		};
	}

	private static IQueryable<Message> VisibleFor(IQueryable<Message> q, long me, string tab) => tab switch
	{
		"Sent" => q.Where(x => x.SenderId == me && !x.SenderArchived),
		"Archive" => q.Where(x => (x.RecipientId == me && x.RecipientArchived) || (x.SenderId == me && x.SenderArchived)),
		_ => q.Where(x => x.RecipientId == me && !x.RecipientArchived),
	};

	/// <summary>
	/// Gets a user's messages.
	/// </summary>
	[HttpGet("messages")]
	public async Task<IActionResult> GetMessages([FromQuery] int? pageNumber, [FromQuery] int? pageSize, [FromQuery] string? messageTab)
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		var page = pageNumber.GetValueOrDefault(1);
		if (page < 1) page = 1;
		var size = pageSize.GetValueOrDefault(20);
		if (size < 1) size = 20;
		if (size > 100) size = 100;

		var q = VisibleFor(_db.Messages.AsQueryable(), me.Value, messageTab ?? "Inbox");
		var total = await q.LongCountAsync();
		var rows = await q.OrderByDescending(x => x.Id).Skip((page - 1) * size).Take(size).ToListAsync();

		var collection = new List<object>();
		foreach (var m in rows) collection.Add(await DetailsAsync(m)); // hydrate users

		return Ok(new
		{
			collection,
			totalCollectionSize = total,
			totalPages = (int)Math.Ceiling(total / (double)size),
			pageNumber = page
		});
	}

	/// <summary>
	/// Gets a single message.
	/// </summary>
	[HttpGet("messages/{messageId}")]
	public async Task<IActionResult> GetMessage(long messageId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		var m = await _db.Messages.FindAsync(messageId);
		if (m == null || (m.SenderId != me && m.RecipientId != me))
			return NotFound(new { errors = new[] { new { code = 0, message = "Message not found." } } });

		return Ok(await DetailsAsync(m));
	}

	/// <summary>
	/// Sends a message.
	/// </summary>
	[HttpPost("messages/send")]
	public async Task<IActionResult> Send([FromBody] SendMessageRequest request)
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		if (request.recipientId == null || request.recipientId < 1)
			return Fail(0, "A valid recipient is required.");
		if (string.IsNullOrWhiteSpace(request.subject) || string.IsNullOrWhiteSpace(request.body))
			return Fail(0, "Subject and body are required.");

		InternalUser? recipient = null;
		try { recipient = await _users.GetByIdAsync(request.recipientId.Value); } // check user
		catch { }
		if (recipient == null) return Fail(0, "A valid recipient is required.");
		if (recipient.Id == me) return Fail(0, "You cannot message yourself.");
		// recipient's "who can message me" + blocks
		if (!(await _privacy.CheckAsync("privateMessage", me.Value, recipient.Id)).allowed) return Fail(0, "This user's privacy settings do not allow you to message them.");

		// stored filtered, the strict version (no age on hand for the recipient)
		var subject = await _filter.PublicAsync(request.subject, me.Value);
		var body = await _filter.PublicAsync(request.body, me.Value);
		if (subject == null || body == null) return Fail(0, Roblox.TextFilter.Client.TextFilterClient.Unavailable);

		var m = new Message
		{
			SenderId = me.Value,
			RecipientId = recipient.Id,
			Subject = subject,
			Body = body,
			Created = DateTime.UtcNow,
			Updated = DateTime.UtcNow
		};
		_db.Messages.Add(m);
		await _db.SaveChangesAsync();

		return Ok(new { success = true, shortMessage = "", message = "" });
	}

	private async Task<IActionResult> Batch(BatchMessagesRequest request, Func<Message, long, bool> apply)
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		var ids = request.messageIds ?? Array.Empty<long>();
		if (ids.Length > 100) return Fail(5, "Too many ids in a batch request.");

		foreach (var id in ids.Distinct())
		{
			var m = await _db.Messages.FindAsync(id);
			if (m == null || (m.SenderId != me && m.RecipientId != me)) continue; // skip foreign
			if (!apply(m, me.Value)) continue;
			m.Updated = DateTime.UtcNow;
		}
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	[HttpPost("messages/archive")]
	public Task<IActionResult> Archive([FromBody] BatchMessagesRequest request) => Batch(request, (m, me) =>
	{
		if (m.RecipientId == me) m.RecipientArchived = true; else m.SenderArchived = true;
		return true;
	});

	[HttpPost("messages/unarchive")]
	public Task<IActionResult> Unarchive([FromBody] BatchMessagesRequest request) => Batch(request, (m, me) =>
	{
		if (m.RecipientId == me) m.RecipientArchived = false; else m.SenderArchived = false;
		return true;
	});

	[HttpPost("messages/mark-read")]
	public Task<IActionResult> MarkRead([FromBody] BatchMessagesRequest request) => Batch(request, (m, me) =>
	{
		if (m.RecipientId != me) return false;
		m.IsRead = true;
		return true;
	});

	[HttpPost("messages/mark-unread")]
	public Task<IActionResult> MarkUnread([FromBody] BatchMessagesRequest request) => Batch(request, (m, me) =>
	{
		if (m.RecipientId != me) return false;
		m.IsRead = false;
		return true;
	});

	/// <summary>
	/// Gets the unread message count.
	/// </summary>
	[HttpGet("messages/unread/count")]
	public async Task<IActionResult> UnreadCount()
	{
		var me = await MeAsync();
		if (me == null) return Denied();

		var count = await _db.Messages.LongCountAsync(x => x.RecipientId == me && !x.RecipientArchived && !x.IsRead);
		return Ok(new { count });
	}

}
