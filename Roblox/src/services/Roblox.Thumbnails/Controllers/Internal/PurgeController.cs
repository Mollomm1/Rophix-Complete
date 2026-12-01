using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Thumbnails.Database;

namespace Roblox.Thumbnails.Controllers.Internal;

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
		// avatar renders only, outfits and assets are keyed by their own ids
		var kinds = new[] { "Avatar", "Closeup", "Avatar3d", "TryOn", "AnimatedManifest", "TryOnBundle" };
		n += await _db.Renders.Where(x => x.TargetId == userId && kinds.Contains(x.Kind)).ExecuteDeleteAsync();
		foreach (var k in kinds)
		{
			var prefix = k + ":" + userId + ":";
			n += await _db.Pending.Where(x => x.Key.StartsWith(prefix)).ExecuteDeleteAsync();
		}
		return Ok(new { userId, rows = n });
	}

}
