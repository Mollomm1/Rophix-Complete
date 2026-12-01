using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Catalog.Database;

namespace Roblox.Catalog.Controllers.Internal;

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
		n += await _db.Favorites.Where(x => x.UserId == userId).ExecuteDeleteAsync();
		n += await _db.BundlePurchases.Where(x => x.UserId == userId).ExecuteDeleteAsync();
		// their creations stay for whoever owns a copy, just not sold anymore
		n += await _db.Items.IgnoreQueryFilters().Where(x => x.CreatorId == userId && x.CreatorType != 1).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsForSale, false));
		n += await _db.Bundles.Where(x => x.CreatorId == userId && x.CreatorType != 1).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsForSale, false));
		return Ok(new { userId, rows = n });
	}

}
