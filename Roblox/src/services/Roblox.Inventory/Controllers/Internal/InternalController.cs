using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Inventory.Database;

namespace Roblox.Inventory.Controllers;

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

	public class GrantRequest
	{
		public long userId { get; set; }
		public long assetId { get; set; }
		public int assetTypeId { get; set; }
		public string? name { get; set; }
		public bool limited { get; set; }
		public bool once { get; set; } // store purchases: 409 instead of a second copy when the user already owns it
	}

	/// <summary>
	/// Grants an asset to a user.
	/// </summary>
	/// <response code="403">
	/// 0: Invalid access key
	/// </response>
	[HttpPost("/i1/ownerships")]
	public async Task<IActionResult> Grant([FromBody] GrantRequest request)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 }; // check key

		// one statement: the next serial and the "already owns it" check hold their locks until the row is in,
		// so parallel buys (snipers firing many requests at once) can't share a serial or both get a store copy
		var now = DateTime.UtcNow;
		var name = request.name ?? "";
		var once = request.once;
		var rows = await _db.Database.SqlQuery<Granted>($@"
INSERT INTO UserAssets (UserId, AssetId, AssetTypeId, Name, SerialNumber, IsLimited, Created, Updated)
OUTPUT INSERTED.Id AS UserAssetId, INSERTED.SerialNumber AS SerialNumber
SELECT {request.userId}, {request.assetId}, {request.assetTypeId}, {name},
	ISNULL((SELECT MAX(SerialNumber) FROM UserAssets WITH (UPDLOCK, HOLDLOCK) WHERE AssetId = {request.assetId}), 0) + 1,
	{request.limited}, {now}, {now}
WHERE {once} = 0 OR NOT EXISTS (SELECT 1 FROM UserAssets WITH (UPDLOCK, HOLDLOCK) WHERE UserId = {request.userId} AND AssetId = {request.assetId})")
			.ToListAsync();
		if (rows.Count == 0)
			return Conflict(new { errors = new[] { new { code = 1, message = "Already owned." } } });

		return Ok(new { userAssetId = rows[0].UserAssetId, serialNumber = rows[0].SerialNumber });
	}

	public class Granted
	{
		public long UserAssetId { get; set; }
		public long SerialNumber { get; set; }
	}

	/// <summary>
	/// Checks ownership.
	/// </summary>
	[HttpGet("/i1/ownerships/check")]
	public async Task<IActionResult> Check([FromQuery] long userId, [FromQuery] long assetId)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 }; // check key

		return Ok(new { owns = await _db.UserAssets.AnyAsync(x => x.UserId == userId && x.AssetId == assetId) });
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) &&
		string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	/// <summary>
	/// A user's copies of an asset (resale: what they can sell).
	/// </summary>
	[HttpGet("/i1/users/{userId}/assets/{assetId}/copies")]
	public async Task<IActionResult> Copies(long userId, long assetId)
	{
		if (!KeyOk()) return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };
		var rows = await _db.UserAssets.Where(x => x.UserId == userId && x.AssetId == assetId)
			.OrderBy(x => x.SerialNumber).Select(x => new { userAssetId = x.Id, serialNumber = x.SerialNumber, isLimited = x.IsLimited }).ToListAsync();
		return Ok(new { data = rows });
	}

	/// <summary>
	/// Total copies in circulation for an asset (limited stock for serial "of N").
	/// </summary>
	[HttpGet("/i1/assets/{assetId}/copy-count")]
	public async Task<IActionResult> CopyCount(long assetId)
	{
		if (!KeyOk()) return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };
		return Ok(new { count = await _db.UserAssets.CountAsync(x => x.AssetId == assetId) });
	}

	/// <summary>
	/// Copies by userAssetId (trades: who owns what right now).
	/// </summary>
	[HttpGet("/i1/user-assets")]
	public async Task<IActionResult> UserAssets([FromQuery] string? ids)
	{
		if (!KeyOk()) return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };
		var list = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
			.Select(x => long.TryParse(x, out var v) ? v : 0).Where(x => x > 0).Distinct().Take(100).ToList();
		var rows = await _db.UserAssets.AsNoTracking().Where(x => list.Contains(x.Id))
			.Select(x => new { userAssetId = x.Id, userId = x.UserId, assetId = x.AssetId, name = x.Name, serialNumber = x.SerialNumber, isLimited = x.IsLimited, assetTypeId = x.AssetTypeId })
			.ToListAsync();
		return Ok(new { data = rows });
	}

	public class TransferRequest
	{
		public long userAssetId { get; set; }
		public long fromUserId { get; set; }
		public long toUserId { get; set; }
	}

	/// <summary>
	/// Moves one copy between users (resale purchase). Only moves if the seller still holds it.
	/// </summary>
	[HttpPost("/i1/transfer")]
	public async Task<IActionResult> Transfer([FromBody] TransferRequest request)
	{
		if (!KeyOk()) return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };
		var now = DateTime.UtcNow;
		// atomic swap, a double sell can only move it once
		var moved = await _db.Database.ExecuteSqlInterpolatedAsync(
			$"UPDATE UserAssets SET UserId = {request.toUserId}, Updated = {now} WHERE Id = {request.userAssetId} AND UserId = {request.fromUserId}");
		if (moved == 0) return Conflict(new { errors = new[] { new { code = 1, message = "The seller no longer owns this copy." } } });
		var row = await _db.UserAssets.AsNoTracking().FirstAsync(x => x.Id == request.userAssetId);
		// seller loses it from their profile picks if it was their last copy
		if (!await _db.UserAssets.AnyAsync(x => x.UserId == request.fromUserId && x.AssetId == row.AssetId))
		{
			_db.UserCollections.RemoveRange(await _db.UserCollections.Where(x =>
				x.UserId == request.fromUserId && x.ItemType == "Asset" && x.ItemTargetId == row.AssetId).ToListAsync());
			await _db.SaveChangesAsync();
		}
		return Ok(new { userAssetId = row.Id, assetId = row.AssetId, serialNumber = row.SerialNumber, stillOwnsAnother = await _db.UserAssets.AnyAsync(x => x.UserId == request.fromUserId && x.AssetId == row.AssetId) });
	}
	public class AssetUpdateRequest
	{
		public string? name { get; set; }
		public int? assetTypeId { get; set; }
	}

	/// <summary>
	/// An asset changed its name or type (a gift opened, maybe as another kind of item): every copy's copied name and
	/// type follow. Safe to call again.
	/// </summary>
	[HttpPost("/i1/assets/{assetId}/update")]
	public async Task<IActionResult> AssetUpdate(long assetId, [FromBody] AssetUpdateRequest r)
	{
		if (!KeyOk()) return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };
		var now = DateTime.UtcNow;
		var n = 0;
		if (!string.IsNullOrWhiteSpace(r.name))
		{
			var name = r.name.Trim();
			n += await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE UserAssets SET Name = {name}, Updated = {now} WHERE AssetId = {assetId} AND Name <> {name}");
		}
		if (r.assetTypeId is > 0)
			n += await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE UserAssets SET AssetTypeId = {r.assetTypeId.Value}, Updated = {now} WHERE AssetId = {assetId} AND AssetTypeId <> {r.assetTypeId.Value}");
		return Ok(new { updated = n });
	}
}
