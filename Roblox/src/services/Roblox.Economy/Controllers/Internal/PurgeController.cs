using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Economy.Database;

namespace Roblox.Economy.Controllers.Internal;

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
		var now = DateTime.UtcNow;
		n += await _db.ResaleListings.Where(x => x.SellerId == userId).ExecuteDeleteAsync();
		// other people keep their trade history, open ones just die
		n += await _db.Trades.Where(x => (x.SenderId == userId || x.ReceiverId == userId) && x.Status == "Open")
			.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Declined").SetProperty(x => x.Updated, now));
		n += await _db.Transactions.Where(x => x.UserId == userId).ExecuteDeleteAsync();
		n += await _db.Balances.Where(x => x.UserId == userId).ExecuteDeleteAsync();
		return Ok(new { userId, rows = n });
	}

}
