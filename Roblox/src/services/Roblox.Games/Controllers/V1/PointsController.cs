using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Games.Database;

namespace Roblox.Games.Controllers;

/// <summary>
/// PointsService (player points): points.roblox.com v1 (FFlagPointsServiceNewEndpoints) plus the legacy www/api pair.
/// Writes are game server only (rcc accesskey), reads are open like 2021.
/// </summary>
[ApiController]
public class PointsController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly IConfiguration _config;

	public PointsController(AppDbContext db, IConfiguration config)
	{
		_db = db;
		_config = config;
	}

	private static IActionResult Err(int status, int code, string message) => new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private bool FromRcc()
	{
		var want = _config["Rcc:AccessKey"] ?? "";
		var got = Request.Headers["accesskey"].ToString();
		return want.Length >= 32 && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(got), Encoding.UTF8.GetBytes(want));
	}

	private Task<long> ScoreAsync(long universeId, long userId) =>
		_db.Points.Where(x => x.UniverseId == universeId && x.UserId == userId).Select(x => x.Points).FirstOrDefaultAsync();

	private async Task<long> AwardAsync(long universeId, long userId, long amount)
	{
		var row = await _db.Points.FirstOrDefaultAsync(x => x.UniverseId == universeId && x.UserId == userId);
		if (row == null) { row = new Database.Models.PlayerPoints { UniverseId = universeId, UserId = userId }; _db.Points.Add(row); }
		row.Points = Math.Max(0, row.Points + amount); // negative awards take points away, never below 0
		row.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return row.Points;
	}

	private async Task<long?> UniverseOfPlaceAsync(long placeId) =>
		await _db.Places.AsNoTracking().Where(p => p.Id == placeId).Select(p => (long?)p.UniverseId).FirstOrDefaultAsync();

	/// <summary>
	/// A user's all time points in a game.
	/// </summary>
	[HttpGet("/v1/universes/{universeId:long}/users/{userId:long}/all-time")]
	public async Task<IActionResult> AllTime(long universeId, long userId) =>
		Ok(new { allTimeScore = await ScoreAsync(universeId, userId) });

	public class AwardBody { public long amount { get; set; } }

	/// <summary>
	/// Awards points (PointsService:AwardPoints). Game servers only.
	/// </summary>
	[HttpPost("/v1/universes/{universeId:long}/users/{userId:long}")] // matches the trailing slash rcc sends too
	public async Task<IActionResult> Award(long universeId, long userId, [FromQuery] long? amount)
	{
		if (!FromRcc()) return Err(403, 0, "Authorization has been denied for this request.");
		var amt = amount ?? 0;
		if (amt == 0)
		{
			// rcc sends amount in the body, form or json
			try
			{
				if (Request.HasFormContentType) long.TryParse(Request.Form["amount"], out amt);
				else
				{
					var body = await System.Text.Json.JsonSerializer.DeserializeAsync<AwardBody>(Request.Body, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
					amt = body?.amount ?? 0;
				}
			}
			catch { }
		}
		if (!await _db.Universes.AnyAsync(u => u.Id == universeId)) return Err(404, 1, "The universe is invalid.");
		return Ok(new { allTimeScore = await AwardAsync(universeId, userId, amt) });
	}

	/// <summary>
	/// Legacy award (www /points/award-points?userId=&amp;amount=&amp;placeId=).
	/// </summary>
	[HttpPost("/points/award-points")]
	public async Task<IActionResult> AwardLegacy([FromQuery] long userId, [FromQuery] long amount, [FromQuery] long placeId)
	{
		if (!FromRcc()) return Err(403, 0, "Authorization has been denied for this request.");
		var uni = await UniverseOfPlaceAsync(placeId);
		if (uni == null) return Err(404, 1, "The place is invalid.");
		var inGame = await AwardAsync(uni.Value, userId, amount);
		var total = await _db.Points.Where(x => x.UserId == userId).SumAsync(x => x.Points);
		return Ok(new { success = true, userBalanceInGame = inGame, userTotalBalance = total, pointsAwarded = amount });
	}

	/// <summary>
	/// Legacy balance (www /points/get-point-balance?userId=&amp;placeId=).
	/// </summary>
	[HttpGet("/points/get-point-balance")]
	public async Task<IActionResult> BalanceLegacy([FromQuery] long userId, [FromQuery] long? placeId)
	{
		long balance;
		if (placeId is > 0)
		{
			var uni = await UniverseOfPlaceAsync(placeId.Value);
			balance = uni == null ? 0 : await ScoreAsync(uni.Value, userId);
		}
		else balance = await _db.Points.Where(x => x.UserId == userId).SumAsync(x => x.Points);
		return Ok(new { success = true, pointBalance = balance });
	}
}
