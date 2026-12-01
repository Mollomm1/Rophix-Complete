using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Badges.Database;

namespace Roblox.Badges.Controllers;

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

	private IActionResult Key() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

	public class CreateBadgeRequest
	{
		public string? name { get; set; }
		public string? description { get; set; }
		public long iconImageId { get; set; }
		public long creatorId { get; set; }
		public int creatorType { get; set; }
		public long universeId { get; set; }
	}

	/// <summary>
	/// Creates a badge.
	/// </summary>
	/// <response code="403">
	/// 0: Invalid access key
	/// </response>
	[HttpPost("/i1/badges")]
	public async Task<IActionResult> Create([FromBody] CreateBadgeRequest request)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return Key(); // check key

		var now = DateTime.UtcNow;
		var b = new Database.Models.Badge
		{
			Name = request.name ?? "",
			Description = request.description ?? "",
			Enabled = true,
			IconImageId = request.iconImageId,
			CreatorId = request.creatorId,
			CreatorType = request.creatorType,
			UniverseId = request.universeId,
			Created = now,
			Updated = now
		};
		_db.Badges.Add(b);
		await _db.SaveChangesAsync();
		return Ok(new { badgeId = b.Id });
	}

	public class GrantBadgeRequest
	{
		public long userId { get; set; }
		public long badgeId { get; set; }
	}

	/// <summary>
	/// Grants a badge.
	/// </summary>
	/// <response code="403">
	/// 0: Invalid access key
	/// </response>
	[HttpPost("/i1/awards")]
	public async Task<IActionResult> Grant([FromBody] GrantBadgeRequest request)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return Key(); // check key

		var b = await _db.Badges.FindAsync(request.badgeId);
		if (b == null || !b.Enabled) return NotFound(new { errors = new[] { new { code = 0, message = "The badge is invalid." } } });
		var has = await _db.BadgeAwards.AnyAsync(x => x.UserId == request.userId && x.BadgeId == request.badgeId);
		if (!has)
		{
			_db.BadgeAwards.Add(new Database.Models.BadgeAward
			{
				UserId = request.userId, BadgeId = request.badgeId, Awarded = DateTime.UtcNow
			});
			b.AwardCount++;
			await _db.SaveChangesAsync();
		}
		return Ok(new { badgeId = b.Id, name = b.Name });
	}
}
