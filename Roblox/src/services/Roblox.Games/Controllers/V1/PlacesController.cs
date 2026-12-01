using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Games.Database;

namespace Roblox.Games.Controllers;

/// <summary>
/// Places inside a game (2021: a universe has its start place plus extra places) and place version history.
/// develop.roblox.com /v1|v2/places/{id} configuration, version list + revert like the 2021 "Version History" tab.
/// </summary>
[ApiController]
public class PlacesController : ControllerBase
{
	private const long MaxPlaceBytes = 100L * 1024 * 1024;
	private const int MaxPlacesPerGame = 200;
	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly GameAccess _access;

	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public PlacesController(AppDbContext db, AuthClient auth, GameAccess access, Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_filter = filter;
		_db = db;
		_auth = auth;
		_access = access;
	}

	private static IActionResult Err(int status, int code, string message) => new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };
	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;
	private static string Stamp(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

	private async Task<bool> CanManageAsync(long me, Database.Models.Universe u)
	{
		if (u.CreatorType == "User") return u.CreatorId == me;
		var (st, g) = await _access.CallAsync("groups", HttpMethod.Get, "/i1/groups/" + u.CreatorId + "?userId=" + me);
		using var _g = g;
		return st == 200 && g != null && g.RootElement.TryGetProperty("permissions", out var p) && p.ValueKind == JsonValueKind.Object
			&& p.TryGetProperty("ManageGroupGames", out var v) && v.ValueKind == JsonValueKind.True;
	}

	private async Task<(Database.Models.Universe? u, IActionResult? err)> ManagedUniverseAsync(long universeId)
	{
		var me = await MeAsync();
		if (me == null) return (null, Err(401, 0, "Authorization has been denied for this request."));
		var u = await _db.Universes.FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null) return (null, Err(404, 1, "The universe does not exist."));
		if (!await CanManageAsync(me.Value, u)) return (null, Err(403, 2, "You are not authorized to configure this universe."));
		return (u, null);
	}

	private async Task<(Database.Models.Place? p, Database.Models.Universe? u, IActionResult? err)> ManagedPlaceAsync(long placeId)
	{
		var p = await _db.Places.FirstOrDefaultAsync(x => x.Id == placeId);
		if (p == null) return (null, null, Err(404, 1, "The place does not exist."));
		var (u, err) = await ManagedUniverseAsync(p.UniverseId);
		return (p, u, err);
	}

	private static bool IsPlaceFile(byte[] b) =>
		(b.Length > 14 && System.Text.Encoding.ASCII.GetString(b, 0, 8) == "<roblox!") ||
		(b.Length > 8 && System.Text.Encoding.ASCII.GetString(b, 0, Math.Min(64, b.Length)).TrimStart().StartsWith("<roblox", StringComparison.Ordinal));

	// PlaceModelV2
	private static object Model(Database.Models.Place p, Database.Models.Universe u) => new
	{
		maxPlayerCount = p.MaxPlayers, socialSlotType = "Automatic", customSocialSlotsCount = 0, allowCopying = u.IsCopyingAllowed,
		currentSavedVersion = 0, isAllGenresAllowed = true, allowedGearTypes = Array.Empty<string>(), maxPlayersAllowed = 100,
		id = p.Id, universeId = p.UniverseId, name = p.Name, description = p.Description, isRootPlace = p.Id == u.RootPlaceId,
		created = Stamp(p.Created), updated = Stamp(p.Updated)
	};

	/// <summary>
	/// Places of a game as PlaceModelV2 (studio game settings Places page), start place first.
	/// </summary>
	[HttpGet("/v2/universes/{universeId:long}/places")]
	public async Task<IActionResult> ListV2(long universeId, [FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
	{
		var (u, err) = await ManagedUniverseAsync(universeId);
		if (err != null) return err;
		var take = Math.Clamp(limit ?? 10, 1, 100);
		var skip = int.TryParse(cursor, out var c) ? Math.Max(c, 0) : 0;
		var q = _db.Places.AsNoTracking().Where(p => p.UniverseId == u!.Id).OrderByDescending(p => p.Id == u!.RootPlaceId);
		var rows = await (string.Equals(sortOrder, "Desc", StringComparison.OrdinalIgnoreCase) ? q.ThenByDescending(p => p.Created) : q.ThenBy(p => p.Created))
			.Skip(skip).Take(take + 1).ToListAsync();
		return Ok(new
		{
			previousPageCursor = skip > 0 ? Math.Max(skip - take, 0).ToString() : null,
			nextPageCursor = rows.Count > take ? (skip + take).ToString() : null,
			data = rows.Take(take).Select(p => Model(p, u!))
		});
	}

	/// <summary>
	/// Adds a place to a game (multipart: name, description, file).
	/// </summary>
	[HttpPost("/v1/universes/{universeId:long}/places")]
	[RequestSizeLimit(MaxPlaceBytes + 1024 * 1024)]
	public async Task<IActionResult> Add(long universeId, [FromForm] string? name, [FromForm] string? description, [FromForm] IFormFile? file)
	{
		var (u, err) = await ManagedUniverseAsync(universeId);
		if (err != null) return err;
		name = (name ?? "").Trim();
		if (name.Length == 0 || name.Length > 50) return Err(400, 3, "Name is required (max 50 characters).");
		if (file == null || file.Length == 0) return Err(400, 4, "Choose a place file (.rbxl or .rbxlx).");
		if (file.Length > MaxPlaceBytes) return Err(400, 5, "The place file is too large.");
		if (await _db.Places.CountAsync(p => p.UniverseId == universeId) >= MaxPlacesPerGame) return Err(400, 6, "This game has the maximum number of places.");
		using var ms = new MemoryStream();
		await file.CopyToAsync(ms);
		var bytes = ms.ToArray();
		if (!IsPlaceFile(bytes)) return Err(400, 7, "That is not a Rophix place file.");
		var (st, doc) = await _access.CallAsync("assetdelivery", HttpMethod.Post, "/i1/assets", new
		{
			name, assetTypeId = 9, creatorId = u!.CreatorId, creatorType = u.CreatorType == "Group" ? 2 : 1,
			contentBase64 = Convert.ToBase64String(bytes), isUnlisted = true
		});
		using var _d = doc;
		if (st != 200 || doc == null) return Err(503, 0, "Upload failed, please try again.");
		var now = DateTime.UtcNow;
		var p = new Database.Models.Place
		{
			Id = doc.RootElement.GetProperty("assetId").GetInt64(), UniverseId = universeId, Name = name, Description = description ?? "",
			MaxPlayers = (await _db.Places.AsNoTracking().FirstOrDefaultAsync(x => x.Id == u.RootPlaceId))?.MaxPlayers ?? 10, Created = now, Updated = now
		};
		_db.Places.Add(p);
		u.Updated = now;
		await _db.SaveChangesAsync();
		return Ok(Model(p, u));
	}

	/// <summary>
	/// Removes a place from its game (not the start place). The place file stays as an asset.
	/// </summary>
	[HttpDelete("/v1/universes/{universeId:long}/places/{placeId:long}")]
	public async Task<IActionResult> Remove(long universeId, long placeId)
	{
		var (u, err) = await ManagedUniverseAsync(universeId);
		if (err != null) return err;
		if (placeId == u!.RootPlaceId) return Err(400, 8, "The start place can't be removed from its game.");
		var p = await _db.Places.FirstOrDefaultAsync(x => x.Id == placeId && x.UniverseId == universeId);
		if (p == null) return Err(404, 1, "The place does not exist.");
		_db.Places.Remove(p);
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	public class PlaceBody
	{
		public string? name { get; set; }
		public string? description { get; set; }
		public int? maxPlayerCount { get; set; }
	}

	/// <summary>
	/// Updates a place (name, description, max players). The start place keeps the game's name and description in step.
	/// </summary>
	[HttpPatch("/v1/places/{placeId:long}")]
	[HttpPatch("/v2/places/{placeId:long}")]
	[HttpPost("/v1/places/{placeId:long}")]
	public async Task<IActionResult> Update(long placeId, [FromBody] PlaceBody b)
	{
		var (p, u, err) = await ManagedPlaceAsync(placeId);
		if (err != null) return err;
		var root = p!.Id == u!.RootPlaceId;
		if (b.name != null)
		{
			var n = b.name.Trim();
			if (n.Length == 0 || n.Length > 50) return Err(400, 3, "Name must be 1 to 50 characters.");
			if (n != p.Name && await _filter.CheckNameAsync(n, 0, 3) is { } badName) return badName;
			p.Name = n;
			if (root) u.Name = n;
		}
		if (b.description != null)
		{
			if (b.description.Length > 1000) return Err(400, 4, "Description is too long.");
			var desc = await _filter.PublicAsync(b.description, 0);
			if (desc == null) return Roblox.TextFilter.Client.TextFilterClient.Down();
			p.Description = desc;
			if (root) u.Description = desc;
		}
		if (b.maxPlayerCount != null)
		{
			if (b.maxPlayerCount < 1 || b.maxPlayerCount > 100) return Err(400, 9, "Max players must be 1 to 100.");
			p.MaxPlayers = b.maxPlayerCount.Value;
		}
		p.Updated = u.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		if (b.name != null) { var (_, rn) = await _access.CallAsync("assetdelivery", HttpMethod.Patch, "/i1/assets/" + p.Id, new { name = p.Name }); rn?.Dispose(); }
		return Ok(Model(p, u));
	}

	/// <summary>
	/// A place's saved versions, newest first (Version History).
	/// </summary>
	[HttpGet("/v1/places/{placeId:long}/versions")]
	public async Task<IActionResult> Versions(long placeId)
	{
		var (p, _, err) = await ManagedPlaceAsync(placeId);
		if (err != null) return err;
		var (st, doc) = await _access.CallAsync("assetdelivery", HttpMethod.Get, "/i1/assets/" + p!.Id + "/versions");
		using var _d = doc;
		if (st != 200 || doc == null) return Err(503, 0, "Version history is unavailable right now.");
		var rows = doc.RootElement.GetProperty("data").EnumerateArray().Select(v => new
		{
			versionNumber = v.GetProperty("version").GetInt32(), assetVersionId = v.GetProperty("id").GetInt64(),
			size = v.GetProperty("size").GetInt64(), created = v.GetProperty("created").GetString(), hash = v.GetProperty("contentHash").GetString()
		}).OrderByDescending(v => v.versionNumber).ToList();
		var current = rows.Count > 0 ? rows[0].versionNumber : 0;
		return Ok(new { data = rows.Select(v => new { v.versionNumber, v.assetVersionId, v.size, v.created, isCurrent = v.versionNumber == current, matchesCurrent = rows.Count > 0 && v.hash == rows[0].hash }) });
	}

	public class RevertBody { public int versionNumber { get; set; } }

	/// <summary>
	/// Restores an older version (saved as a new version on top, nothing is lost).
	/// </summary>
	[HttpPost("/v1/places/{placeId:long}/revert")]
	public async Task<IActionResult> Revert(long placeId, [FromBody] RevertBody b)
	{
		var (p, u, err) = await ManagedPlaceAsync(placeId);
		if (err != null) return err;
		var (st, doc) = await _access.CallAsync("assetdelivery", HttpMethod.Post, "/i1/assets/" + p!.Id + "/revert", new { version = b.versionNumber });
		using var _d = doc;
		if (st == 404) return Err(404, 2, "That version does not exist.");
		if (st != 200 || doc == null) return Err(503, 0, "Revert failed, please try again.");
		p.Updated = u!.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		var (_, inv) = await _access.CallAsync("thumbnails", HttpMethod.Post, "/i1/cache/invalidate", new { userId = 0, placeId = p.Id });
		inv?.Dispose(); // icon/thumbnail redraw from the restored file
		return Ok(new { versionNumber = doc.RootElement.GetProperty("version").GetInt32(), revertedFrom = b.versionNumber });
	}
}
