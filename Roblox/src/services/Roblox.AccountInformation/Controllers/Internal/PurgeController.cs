using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.AccountInformation.Database;

namespace Roblox.AccountInformation.Controllers.Internal;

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
		// birthdate + gender are registry info, only the profile text goes
		n += await _db.AccountInfos.Where(x => x.UserId == userId).ExecuteUpdateAsync(s => s.SetProperty(x => x.Description, "").SetProperty(x => x.Facebook, "").SetProperty(x => x.Twitter, "").SetProperty(x => x.Youtube, "").SetProperty(x => x.Twitch, ""));
		n += await _db.RobloxBadgeGrants.Where(x => x.UserId == userId).ExecuteDeleteAsync();
		return Ok(new { userId, rows = n });
	}

}
