using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Users.Api.Internal;
using Roblox.Users.Database;
using Roblox.Users.Database.Models.Usernames;

namespace Roblox.Users.Controllers.Internal.V1;

// auth calls this after it took the password + robux for a username change
[ApiController]
[Route("/i1")]
[ApiExplorerSettings(GroupName = "i1")]
public class RenameController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly string _key;

	public RenameController(AppDbContext db, IConfiguration config)
	{
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	public class RenameRequest { public string? username { get; set; } }

	/// <summary>
	/// Renames a user, the old name goes into username history.
	/// </summary>
	[HttpPost("users/{userId}/rename")]
	public async Task<IActionResult> Rename(long userId, [FromBody] RenameRequest r)
	{
		if (!InternalAuth.KeyOk(Request, _key)) return InternalAuth.Denied();
		var name = (r.username ?? "").Trim();
		var user = await _db.Users.FindAsync(userId);
		if (user == null) return NotFound(new { errors = new[] { new { code = 3, message = "The user id is invalid." } } });
		if (await _db.Users.AnyAsync(x => x.Id != userId && x.Username == name))
			return BadRequest(new { errors = new[] { new { code = 10, message = "This username is already in use." } } });
		_db.UsernameChanges.Add(new UsernameChange { UserId = userId, Username = user.Username, ChangedAt = DateTime.UtcNow, Cause = "UsernameChange" });
		// display name followed the username unless they set one
		if (string.IsNullOrEmpty(user.DisplayName) || user.DisplayName == user.Username) user.DisplayName = name;
		user.Username = name;
		await _db.SaveChangesAsync();
		return Ok(new { userId, username = name });
	}

}
