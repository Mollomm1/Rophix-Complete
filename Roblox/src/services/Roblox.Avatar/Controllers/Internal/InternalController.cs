using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Avatar.Database;
using System.Text.Json;

namespace Roblox.Avatar.Controllers;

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

	/// <summary>
	/// Ensures a default avatar.
	/// </summary>
	/// <response code="403">
	/// 0: Invalid access key
	/// </response>
	[HttpPost("/i1/avatars/ensure")]
	public async Task<IActionResult> Ensure([FromBody] JsonElement body)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return Key(); // check key

		var userId = body.TryGetProperty("userId", out var u) ? u.GetInt64() : 0;
		if (userId == 0) return BadRequest(new { errors = new[] { new { code = 0, message = "userId required." } } });
		if (await _db.Avatars.FindAsync(userId) == null)
		{
			_db.Avatars.Add(new Database.Models.UserAvatar { UserId = userId });
			try { await _db.SaveChangesAsync(); }
			catch (DbUpdateException)
			{
				if (!await _db.Avatars.AsNoTracking().AnyAsync(x => x.UserId == userId)) throw;
				// someone else made it first, fine
			}
		}
		return Ok(new { });
	}

	public class SetBody
	{
		public string? playerAvatarType { get; set; }
		public Dictionary<string, int>? bodyColors { get; set; }
		public Dictionary<string, double>? scales { get; set; }
		public List<SetAsset>? assets { get; set; }
	}
	public class SetAsset { public long id { get; set; } public int typeId { get; set; } public string? name { get; set; } }

	/// <summary>
	/// Replaces a user's whole avatar (admin user importer). Caller makes sure they own the assets.
	/// </summary>
	[HttpPost("/i1/avatars/{userId}/set")]
	public async Task<IActionResult> Set(long userId, [FromBody] SetBody b)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return Key(); // check key

		var a = await _db.Avatars.FindAsync(userId);
		if (a == null) { a = new Database.Models.UserAvatar { UserId = userId }; _db.Avatars.Add(a); }
		if (b.playerAvatarType is "R6" or "R15") a.PlayerAvatarType = b.playerAvatarType;
		int C(string k, int d) => b.bodyColors != null && b.bodyColors.TryGetValue(k, out var v) ? v : d;
		a.HeadColorId = C("headColorId", a.HeadColorId); a.TorsoColorId = C("torsoColorId", a.TorsoColorId);
		a.RightArmColorId = C("rightArmColorId", a.RightArmColorId); a.LeftArmColorId = C("leftArmColorId", a.LeftArmColorId);
		a.RightLegColorId = C("rightLegColorId", a.RightLegColorId); a.LeftLegColorId = C("leftLegColorId", a.LeftLegColorId);
		double S(string k, double d) => b.scales != null && b.scales.TryGetValue(k, out var v) ? v : d;
		a.Height = S("height", a.Height); a.Width = S("width", a.Width); a.Head = S("head", a.Head);
		a.Depth = S("depth", a.Depth); a.Proportion = S("proportion", a.Proportion); a.BodyType = S("bodyType", a.BodyType);
		if (b.assets != null)
		{
			_db.WornAssets.RemoveRange(_db.WornAssets.Where(x => x.UserId == userId));
			foreach (var s in b.assets.GroupBy(x => x.id).Select(g => g.First()))
				_db.WornAssets.Add(new Database.Models.WornAsset { UserId = userId, AssetId = s.id, AssetTypeId = s.typeId, Name = s.name ?? "" });
		}
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Gets worn asset ids.
	/// </summary>
	[HttpGet("/i1/avatars/{userId}/wearing")]
	public async Task<IActionResult> Wearing(long userId)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return Key(); // check key

		var ids = await _db.WornAssets.Where(x => x.UserId == userId)
			.Select(x => x.AssetId).ToListAsync();
		return Ok(new { assetIds = ids });
	}

	/// <summary>
	/// Takes an asset off a user (they sold their last copy). Caller drops the thumbs.
	/// </summary>
	[HttpPost("/i1/avatars/{userId}/take-off/{assetId}")]
	public async Task<IActionResult> TakeOff(long userId, long assetId)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return Key(); // check key

		var rows = await _db.WornAssets.Where(x => x.UserId == userId && x.AssetId == assetId).ToListAsync();
		_db.WornAssets.RemoveRange(rows);
		await _db.SaveChangesAsync();
		return Ok(new { removed = rows.Count });
	}
	public class GiftOpenedBody
	{
		public long assetId { get; set; }
		public string? name { get; set; } // the gift's new name, null when it keeps its name
		public int? assetTypeId { get; set; } // the gift's new type (a gear opening into a hat), null when unchanged
	}

	/// <summary>
	/// A gift opened (a new version of an asset people wear): the name and type copied into worn items, outfits, recent
	/// lists and emote slots follow, and the answer lists who wears it and the outfits with it, for the thumbnail redraws.
	/// Safe to call again.
	/// </summary>
	[HttpPost("/i1/gifts/opened")]
	public async Task<IActionResult> GiftOpened([FromBody] GiftOpenedBody b)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return Key(); // check key
		if (b.assetId <= 0) return BadRequest(new { errors = new[] { new { code = 1, message = "Bad asset." } } });
		if (!string.IsNullOrWhiteSpace(b.name))
		{
			var name = b.name.Trim();
			await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE WornAssets SET Name = {name} WHERE AssetId = {b.assetId}");
			await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE OutfitAssets SET Name = {name} WHERE AssetId = {b.assetId}");
			await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE RecentItems SET Name = {name} WHERE AssetId = {b.assetId}");
			await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Emotes SET Name = {name} WHERE AssetId = {b.assetId}");
		}
		if (b.assetTypeId is > 0)
		{
			var type = b.assetTypeId.Value;
			var list = AvatarController.ListTypeOf(type);
			await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE WornAssets SET AssetTypeId = {type} WHERE AssetId = {b.assetId}");
			await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE OutfitAssets SET AssetTypeId = {type} WHERE AssetId = {b.assetId}");
			await _db.Database.ExecuteSqlInterpolatedAsync($"UPDATE RecentItems SET AssetTypeId = {type}, ListType = {list} WHERE AssetId = {b.assetId}");
		}
		var users = await _db.WornAssets.AsNoTracking().Where(x => x.AssetId == b.assetId).Select(x => x.UserId).Distinct().ToListAsync();
		var outfits = await _db.OutfitAssets.AsNoTracking().Where(x => x.AssetId == b.assetId).Select(x => x.OutfitId).Distinct().ToListAsync();
		return Ok(new { userIds = users, outfitIds = outfits });
	}
}
