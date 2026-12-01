using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Avatar.Database;
using System.Text.Json;

namespace Roblox.Avatar.Controllers;

[ApiController]
public class AvatarV3Controller : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;

	public AvatarV3Controller(AppDbContext db, AuthClient auth)
	{
		_db = db;
		_auth = auth;
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	private static IActionResult Missing() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "The avatar is invalid." } } }) { StatusCode = 404 };

	private async Task<long?> MeAsync()
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]); // check session
		return check?.UserId;
	}

	private async Task<object> OutfitDetailsAsync(Database.Models.Outfit o)
	{
		var items = await _db.OutfitAssets.Where(x => x.OutfitId == o.Id).ToListAsync();
		var colors = JsonSerializer.Deserialize<Dictionary<string, int>>(o.BodyColorsJson)
			?? new Dictionary<string, int>();
		var scale = JsonSerializer.Deserialize<Dictionary<string, double>>(o.ScaleJson)
			?? new Dictionary<string, double>();
		return new
		{
			id = o.Id,
			name = o.Name,
			assets = items.Select(x => new
			{
				id = x.AssetId,
				name = x.Name,
				assetType = new { id = x.AssetTypeId, name = "" }
			}).ToList(),
			bodyColors = colors,
			scale = scale,
			playerAvatarType = o.PlayerAvatarType,
			isEditable = o.IsEditable
		};
	}

	/// <summary>
	/// Gets outfit details.
	/// </summary>
	[HttpGet("/v3/outfits/{userOutfitId}/details")]
	public async Task<IActionResult> OutfitDetails(long userOutfitId)
	{
		var o = await _db.Outfits.FindAsync(userOutfitId);
		if (o == null) return Missing();
		return Ok(await OutfitDetailsAsync(o));
	}

	/// <summary>
	/// Creates an outfit.
	/// </summary>
	[HttpPost("/v3/outfits/create")]
	public async Task<IActionResult> CreateOutfit([FromBody] JsonElement body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var o = new Database.Models.Outfit
		{
			UserId = me.Value,
			Name = body.TryGetProperty("name", out var n) ? n.GetString() ?? "Outfit" : "Outfit",
			IsEditable = true,
			BodyColorsJson = body.TryGetProperty("bodyColors", out var bc) ? bc.GetRawText() : "{}",
			ScaleJson = body.TryGetProperty("scale", out var sc) ? sc.GetRawText() : "{}",
			PlayerAvatarType = body.TryGetProperty("playerAvatarType", out var t) && t.GetString() == "R6" ? "R6" : "R15",
			Created = DateTime.UtcNow,
			Updated = DateTime.UtcNow
		};
		_db.Outfits.Add(o);
		await _db.SaveChangesAsync();
		return Ok(await OutfitDetailsAsync(o));
	}

	/// <summary>
	/// Updates an outfit.
	/// </summary>
	[HttpPost("/v3/outfits/{userOutfitId}/update")]
	public async Task<IActionResult> UpdateOutfit(long userOutfitId, [FromBody] JsonElement body) =>
		await PatchOutfit(userOutfitId, body);

	/// <summary>
	/// Patches an outfit.
	/// </summary>
	[HttpPatch("/v3/outfits/{userOutfitId}")]
	public async Task<IActionResult> PatchOutfit(long userOutfitId, [FromBody] JsonElement body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var o = await _db.Outfits.FindAsync(userOutfitId);
		if (o == null || o.UserId != me.Value || !o.IsEditable) return Missing();
		if (body.TryGetProperty("name", out var n)) o.Name = n.GetString() ?? o.Name;
		if (body.TryGetProperty("bodyColors", out var bc)) o.BodyColorsJson = bc.GetRawText();
		if (body.TryGetProperty("scale", out var sc)) o.ScaleJson = sc.GetRawText();
		if (body.TryGetProperty("playerAvatarType", out var t) && (t.GetString() == "R6" || t.GetString() == "R15"))
			o.PlayerAvatarType = t.GetString()!;
		o.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(await OutfitDetailsAsync(o));
	}
}
