using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Games.Database;

namespace Roblox.Games.Controllers.Internal;

[ApiController]
public class InternalController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly GameAccess _access;
	private readonly string _key;

	public InternalController(AppDbContext db, GameAccess access, IConfiguration config)
	{
		_db = db;
		_access = access;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) &&
		string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	private IActionResult Key() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

	/// <summary>
	/// Gets a universe with its root place.
	/// </summary>
	/// <response code="403">0: Invalid access key</response>
	/// <response code="404">1: The universe does not exist.</response>
	[HttpGet("/i1/universes/{universeId}")]
	public async Task<IActionResult> Universe(long universeId)
	{
		if (!KeyOk()) return Key();
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null && GameTemplates.ByUniverse(universeId) is { } t)
		{
			// roblox's template games (studio new tab, create page): their art under roblox's image ids, imported on first draw
			return Ok(new { id = t.UniverseId, name = t.Name, rootPlaceId = t.PlaceId, creatorId = GameTemplates.CreatorId, creatorType = "User", isActive = false,
				iconImageId = t.IconImageId, thumbnailImageIds = t.ThumbnailImageIds, visits = 0L, isTemplate = true });
		}
		if (u == null) return NotFound(new { errors = new[] { new { code = 1, message = "The universe does not exist." } } });
		// thumbnails: custom icon + ordered thumbnail images (videos aren't images)
		var thumbs = await _db.Media.AsNoTracking().Where(x => x.UniverseId == universeId && x.AssetTypeId == 1)
			.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).Select(x => x.ImageId).ToListAsync();
		// 2017-2022 premade default art where the game has none of its own (thumbnails draws these instead of a place render)
		var (defIcon, defThumb) = await HttpContext.RequestServices.GetRequiredService<DefaultArt>().ForAsync(u.Id);
		return Ok(new { id = u.Id, name = u.Name, rootPlaceId = u.RootPlaceId, creatorId = u.CreatorId, creatorType = u.CreatorType, isActive = u.IsActive, iconImageId = u.IconImageId, thumbnailImageIds = thumbs, visits = u.Visits,
			defaultIconImageId = defIcon, defaultThumbnailImageId = defThumb });
	}

	/// <summary>
	/// Gets a place and its universe.
	/// </summary>
	/// <response code="403">0: Invalid access key</response>
	/// <response code="404">1: The place does not exist.</response>
	[HttpGet("/i1/places/{placeId}")]
	public async Task<IActionResult> Place(long placeId)
	{
		if (!KeyOk()) return Key();
		var p = await _db.Places.AsNoTracking().FirstOrDefaultAsync(x => x.Id == placeId);
		if (p == null) return NotFound(new { errors = new[] { new { code = 1, message = "The place does not exist." } } });
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == p.UniverseId);
		var defIcon = u != null ? (await HttpContext.RequestServices.GetRequiredService<DefaultArt>().ForAsync(u.Id)).icon : 0;
		return Ok(new { id = p.Id, name = p.Name, universeId = p.UniverseId, isRootPlace = u != null && u.RootPlaceId == p.Id, iconImageId = u?.IconImageId ?? 0, defaultIconImageId = defIcon });
	}

	/// <summary>
	/// A place's game avatar settings (studio game settings > avatar), avatar-fetch applies them to characters.
	/// </summary>
	/// <response code="403">0: Invalid access key</response>
	/// <response code="404">1: The place does not exist.</response>
	[HttpGet("/i1/places/{placeId:long}/avatar-settings")]
	public async Task<IActionResult> AvatarSettingsFor(long placeId)
	{
		if (!KeyOk()) return Key();
		var p = await _db.Places.AsNoTracking().FirstOrDefaultAsync(x => x.Id == placeId);
		var u = p == null ? null : await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == p.UniverseId);
		if (u == null) return NotFound(new { errors = new[] { new { code = 1, message = "The place does not exist." } } });
		var scales = AvatarSettings.ReadScales(u.AvatarScales);
		return Ok(new
		{
			avatarType = u.AvatarType, animationType = u.AnimationType, collisionType = u.CollisionType,
			minScales = scales.Min, maxScales = scales.Max,
			overrides = AvatarSettings.ReadOverrides(u.AvatarOverrides).Where(o => !o.isPlayerChoice && o.assetID > 0),
			// gear in game: avatar-fetch only hands worn gear to the game server when this is on (empty categories = all)
			allowGear = u.AllowGear, allowedGearCategories = GameAccess.GearList(u)
		});
	}

	/// <summary>
	/// Whether a user can manage a place's game: the owner, or a group role with ManageGroupGames.
	/// Game servers ask this (canmanage) before sending server output and running dev console commands.
	/// </summary>
	/// <response code="403">0: Invalid access key</response>
	/// <response code="404">1: The place does not exist.</response>
	[HttpGet("/i1/places/{placeId:long}/canmanage/{userId:long}")]
	public async Task<IActionResult> CanManage(long placeId, long userId)
	{
		if (!KeyOk()) return Key();
		var p = await _db.Places.AsNoTracking().FirstOrDefaultAsync(x => x.Id == placeId);
		var u = p == null ? null : await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == p.UniverseId);
		if (u == null) return NotFound(new { errors = new[] { new { code = 1, message = "The place does not exist." } } });
		// canEdit adds team create collaborators (chat's team create conversation uses it)
		return Ok(new
		{
			canManage = userId > 0 && await _access.CanManageAsync(userId, u),
			canEdit = userId > 0 && await _access.CanEditAsync(userId, u),
			universeId = u.Id, placeName = p!.Name
		});
	}

	/// <summary>
	/// Total visits of the games a user made (not group games), for the Homestead / Bricksmith badges.
	/// </summary>
	[HttpGet("/i1/users/{userId:long}/place-visits")]
	public async Task<IActionResult> PlaceVisits(long userId)
	{
		if (!KeyOk()) return Key();
		var visits = await _db.Universes.AsNoTracking().Where(x => x.CreatorType == "User" && x.CreatorId == userId).SumAsync(x => (long?)x.Visits) ?? 0;
		return Ok(new { userId, visits });
	}
}
