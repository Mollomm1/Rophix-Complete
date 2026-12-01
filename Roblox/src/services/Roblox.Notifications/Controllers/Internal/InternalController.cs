using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Notifications.Database;
using Roblox.Notifications.Services;

namespace Roblox.Notifications.Controllers.Internal;

// other services drop stream entries here
[ApiController]
public class InternalController : ControllerBase
{
	private static readonly HashSet<string> Types = new() { "FriendRequestReceived", "FriendRequestAccepted", "GroupJoinRequestAccepted" };
	private readonly AppDbContext _db;
	private readonly Realtime _rt;
	private readonly string _key;

	public InternalController(AppDbContext db, Realtime rt, IConfiguration config)
	{
		_db = db;
		_rt = rt;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) &&
		string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	private IActionResult Key() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

	public class AddBody
	{
		public long userId { get; set; }
		public string? sourceType { get; set; }
		public long refId { get; set; }
		public JsonElement metadata { get; set; }
	}

	/// <summary>
	/// Adds a stream entry. One entry per user+type+ref, a repeat moves it to the top.
	/// </summary>
	/// <response code="403">0: Invalid access key</response>
	[HttpPost("/i1/notifications")]
	public async Task<IActionResult> Add([FromBody] AddBody b)
	{
		if (!KeyOk()) return Key();
		if (b.userId <= 0 || b.sourceType == null || !Types.Contains(b.sourceType))
			return BadRequest(new { errors = new[] { new { code = 1, message = "Invalid notification." } } });
		var old = await _db.Notifications.Where(n => n.UserId == b.userId && n.SourceType == b.sourceType && n.RefId == b.refId).ToListAsync();
		_db.Notifications.RemoveRange(old);
		var row = new Database.Models.StreamNotification
		{
			PublicId = Guid.NewGuid().ToString(), UserId = b.userId, SourceType = b.sourceType, RefId = b.refId,
			MetadataJson = "[" + Pascal(b.metadata) + "]",
			EventDate = DateTime.UtcNow
		};
		_db.Notifications.Add(row);
		await _db.SaveChangesAsync();
		await _rt.StreamAsync(b.userId, "NewNotification", row.PublicId);
		return Ok(new { id = row.PublicId });
	}

	// callers serialize camelCase, 2021 metadata keys are PascalCase (SenderUserId)
	private static string Pascal(JsonElement e)
	{
		if (e.ValueKind != JsonValueKind.Object) return "{}";
		var d = new Dictionary<string, JsonElement>();
		foreach (var p in e.EnumerateObject())
			d[p.Name.Length > 0 ? char.ToUpperInvariant(p.Name[0]) + p.Name[1..] : p.Name] = p.Value;
		return JsonSerializer.Serialize(d);
	}

	public class RefBody
	{
		public long userId { get; set; }
		public string? sourceType { get; set; }
		public long refId { get; set; }
	}

	/// <summary>
	/// Flags a friend request entry as accepted (IsAccepted in its metadata).
	/// </summary>
	/// <response code="403">0: Invalid access key</response>
	[HttpPost("/i1/notifications/accepted")]
	public async Task<IActionResult> Accepted([FromBody] RefBody b)
	{
		if (!KeyOk()) return Key();
		var rows = await _db.Notifications.Where(n => n.UserId == b.userId && n.SourceType == "FriendRequestReceived" && n.RefId == b.refId).ToListAsync();
		foreach (var n in rows)
		{
			var list = JsonSerializer.Deserialize<List<Dictionary<string, JsonElement>>>(n.MetadataJson) ?? new();
			foreach (var m in list) m["IsAccepted"] = JsonSerializer.SerializeToElement(true);
			n.MetadataJson = JsonSerializer.Serialize(list);
		}
		await _db.SaveChangesAsync();
		return Ok(new { updated = rows.Count });
	}

	/// <summary>
	/// Removes entries (request declined or cancelled).
	/// </summary>
	/// <response code="403">0: Invalid access key</response>
	[HttpPost("/i1/notifications/revoke")]
	public async Task<IActionResult> Revoke([FromBody] RefBody b)
	{
		if (!KeyOk()) return Key();
		var rows = await _db.Notifications.Where(n => n.UserId == b.userId && n.SourceType == b.sourceType && n.RefId == b.refId).ToListAsync();
		_db.Notifications.RemoveRange(rows);
		await _db.SaveChangesAsync();
		foreach (var n in rows) await _rt.StreamAsync(b.userId, "NotificationRevoked", n.PublicId);
		return Ok(new { removed = rows.Count });
	}
}
