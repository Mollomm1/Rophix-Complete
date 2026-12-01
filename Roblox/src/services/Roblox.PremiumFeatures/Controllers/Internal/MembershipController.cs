using Microsoft.AspNetCore.Mvc;
using Roblox.PremiumFeatures.Database;

namespace Roblox.PremiumFeatures.Controllers.Internal;

[ApiController]
[Route("/i1")]
[ApiExplorerSettings(GroupName = "i1")]
public class MembershipController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly string _key;

	public MembershipController(AppDbContext db, IConfiguration config)
	{
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	/// <summary>
	/// Membership row for a user, no session needed (roblox badges ask for it).
	/// </summary>
	[HttpGet("users/{userId}/membership")]
	public async Task<IActionResult> Get(long userId)
	{
		if (string.IsNullOrEmpty(_key) || Request.Headers["X-Internal-Key"].ToString() != _key)
			return StatusCode(403, new { errors = new[] { new { code = 0, message = "Invalid access key" } } });
		var m = await _db.Memberships.FindAsync(userId);
		return Ok(new { userId, isPremium = m?.IsPremium ?? false, hadMembership = m != null && (m.IsPremium || m.Since != null) });
	}

	public class SetBody { public bool isPremium { get; set; } }

	/// <summary>
	/// Turns Premium on or off (economy: a subscription bought at checkout started, lapsed or ended).
	/// </summary>
	[HttpPut("users/{userId}/membership")]
	public async Task<IActionResult> Set(long userId, [FromBody] SetBody b)
	{
		if (string.IsNullOrEmpty(_key) || Request.Headers["X-Internal-Key"].ToString() != _key)
			return StatusCode(403, new { errors = new[] { new { code = 0, message = "Invalid access key" } } });
		var m = await _db.Memberships.FindAsync(userId);
		if (m == null) { m = new Database.Models.Membership { UserId = userId }; _db.Memberships.Add(m); }
		if (b.isPremium && !m.IsPremium) m.Since = DateTime.UtcNow;
		m.IsPremium = b.isPremium;
		await _db.SaveChangesAsync();
		return Ok(new { userId, isPremium = m.IsPremium });
	}

}
