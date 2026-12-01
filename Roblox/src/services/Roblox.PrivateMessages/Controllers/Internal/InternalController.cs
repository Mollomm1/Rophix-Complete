using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.PrivateMessages.Database;

namespace Roblox.PrivateMessages.Controllers;

[ApiController]
public class InternalController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly string _key;

	public InternalController(AppDbContext db, IConfiguration config)
	{
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	/// <summary>
	/// Counts unread messages.
	/// </summary>
	[HttpGet("/i1/unread-count")]
	public async Task<IActionResult> Unread([FromQuery] long userId)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 }; // check key

		return Ok(new { count = await _db.Messages.CountAsync(x =>
			x.RecipientId == userId && !x.IsRead && !x.RecipientArchived) });
	}
}
