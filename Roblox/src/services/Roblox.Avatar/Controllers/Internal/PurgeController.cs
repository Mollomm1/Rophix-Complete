using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Avatar.Database;

namespace Roblox.Avatar.Controllers.Internal;

// account deletion purge, usermoderation calls this once the hold period is over
[ApiController]
[Route("/i1")]
[ApiExplorerSettings(GroupName = "i1")]
public class PurgeController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly string _key;

	public PurgeController(AppDbContext db, IConfiguration config)
	{
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	/// <summary>
	/// Deletes a terminated user's data, keeps what login needs.
	/// </summary>
	[HttpPost("users/{userId}/purge")]
	public async Task<IActionResult> Purge(long userId)
	{
		if (string.IsNullOrEmpty(_key) || Request.Headers["X-Internal-Key"].ToString() != _key)
			return StatusCode(403, new { errors = new[] { new { code = 0, message = "Invalid access key" } } });
		var n = 0;
		var outfits = _db.Outfits.Where(x => x.UserId == userId).Select(x => x.Id);
		n += await _db.OutfitAssets.Where(x => outfits.Contains(x.OutfitId)).ExecuteDeleteAsync();
		n += await _db.Outfits.Where(x => x.UserId == userId).ExecuteDeleteAsync();
		n += await _db.WornAssets.Where(x => x.UserId == userId).ExecuteDeleteAsync();
		n += await _db.RecentItems.Where(x => x.UserId == userId).ExecuteDeleteAsync();
		n += await _db.Emotes.Where(x => x.UserId == userId).ExecuteDeleteAsync();
		n += await _db.Avatars.Where(x => x.UserId == userId).ExecuteDeleteAsync();
		return Ok(new { userId, rows = n });
	}

}
