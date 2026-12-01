using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Api.Security;
using Roblox.Authentication.Database;
using Roblox.Authentication.Database.Models;
using Roblox.Authentication.Services;

namespace Roblox.Authentication.Controllers.Internal.V1;

/// <summary>
/// Passwords for the admin panel. Imported users start with none (can't log in) until an admin claims the account.
/// </summary>
[ApiController]
[Route("/i1")]
[ApiExplorerSettings(GroupName = "i1")]
public class CredentialsController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly AuthTokenService _tokens;
	private readonly string _key;

	public CredentialsController(AppDbContext db, AuthTokenService tokens, IConfiguration config)
	{
		_db = db;
		_tokens = tokens;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) && string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);
	private static IActionResult Denied() => new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

	public class IdsBody { public long[]? userIds { get; set; } }

	/// <summary>
	/// Which of these users have a password (claimed accounts).
	/// </summary>
	[HttpPost("credentials/has-password")]
	public async Task<IActionResult> HasPassword([FromBody] IdsBody b)
	{
		if (!KeyOk()) return Denied();
		var ids = (b.userIds ?? Array.Empty<long>()).Take(200).ToList();
		var have = await _db.Credentials.Where(x => ids.Contains(x.UserId)).Select(x => x.UserId).ToListAsync();
		return Ok(new { data = ids.Select(id => new { userId = id, hasPassword = have.Contains(id) }) });
	}

	public class PasswordBody { public string? password { get; set; } }

	/// <summary>
	/// Sets (or replaces) a user's password.
	/// </summary>
	[HttpPost("credentials/{userId}/password")]
	public async Task<IActionResult> SetPassword(long userId, [FromBody] PasswordBody b)
	{
		if (!KeyOk()) return Denied();
		if (string.IsNullOrEmpty(b.password) || b.password.Length < 8)
			return BadRequest(new { errors = new[] { new { code = 7, message = "Password must be at least 8 characters." } } });
		var c = await _db.Credentials.FirstOrDefaultAsync(x => x.UserId == userId);
		if (c == null) _db.Credentials.Add(new UserCredentials { UserId = userId, PasswordHash = PasswordHasher.Hash(b.password) });
		else c.PasswordHash = PasswordHasher.Hash(b.password);
		await _db.SaveChangesAsync();
		await _tokens.RevokeAllExceptAsync(userId, null); // whoever held the account is signed out everywhere
		return Ok(new { });
	}
}
