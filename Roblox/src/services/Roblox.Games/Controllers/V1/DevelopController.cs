using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Games.Database;
using Roblox.ServiceDiscovery;

namespace Roblox.Games.Controllers;

/// <summary>
/// develop.roblox.com universes/places (the gateway sends those paths here). 2021 made games from Studio publish,
/// until that lands a game is made from an uploaded .rbxl/.rbxlx.
/// </summary>
[ApiController]
public class DevelopController : ControllerBase
{
	private const long MaxPlaceBytes = 100L * 1024 * 1024;
	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public DevelopController(AppDbContext db, AuthClient auth, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_filter = filter;
		_db = db;
		_auth = auth;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static IActionResult Err(int status, int code, string message) => new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };
	private static IActionResult Denied() => Err(401, 0, "Authorization has been denied for this request.");
	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;
	private static string Stamp(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

	private async Task<JsonDocument?> CallAsync(string service, HttpMethod method, string path, object? body = null)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromMinutes(2);
			using var req = new HttpRequestMessage(method, "http://" + ep.Host + ":" + ep.Port + path);
			req.Headers.Add("X-Internal-Key", _key);
			if (body != null) req.Content = JsonContent.Create(body);
			using var res = await client.SendAsync(req);
			if (!res.IsSuccessStatusCode) return null;
			return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		}
		catch { return null; }
	}

	// you, or a group where your role has ManageGroupGames
	private async Task<bool> CanManageAsync(long me, string creatorType, long creatorId)
	{
		if (creatorType == "User") return creatorId == me;
		using var g = await CallAsync("groups", HttpMethod.Get, "/i1/groups/" + creatorId + "?userId=" + me);
		if (g == null || !g.RootElement.TryGetProperty("permissions", out var p) || p.ValueKind != JsonValueKind.Object) return false;
		return p.TryGetProperty("ManageGroupGames", out var v) && v.ValueKind == JsonValueKind.True;
	}

	private static bool IsPlaceFile(byte[] b) =>
		(b.Length > 14 && System.Text.Encoding.ASCII.GetString(b, 0, 8) == "<roblox!") ||
		(b.Length > 8 && System.Text.Encoding.ASCII.GetString(b, 0, Math.Min(64, b.Length)).TrimStart().StartsWith("<roblox", StringComparison.Ordinal));

	private async Task<long?> StorePlaceAsync(long? placeId, string name, string creatorType, long creatorId, byte[] content)
	{
		using var doc = await CallAsync("assetdelivery", HttpMethod.Post, "/i1/assets", new
		{
			assetId = placeId, name, assetTypeId = 9, creatorId, creatorType = creatorType == "Group" ? 2 : 1,
			contentBase64 = Convert.ToBase64String(content), isUnlisted = true, local = true
		});
		return doc?.RootElement.TryGetProperty("assetId", out var v) == true ? v.GetInt64() : null;
	}

	internal static async Task<object> UniverseRowAsync(Database.Models.Universe u, CreatorNames names) => new
	{
		id = u.Id, name = u.Name, description = u.Description, isArchived = false, rootPlaceId = u.RootPlaceId,
		isActive = u.IsActive, privacyType = u.IsActive ? "Public" : "Private",
		creatorType = u.CreatorType, creatorTargetId = u.CreatorId, creatorName = await names.GetAsync(u.CreatorId, u.CreatorType),
		created = Stamp(u.Created), updated = Stamp(u.Updated)
	};

	private CreatorNames Names() => HttpContext.RequestServices.GetRequiredService<CreatorNames>();

	private GameFactory Factory() => HttpContext.RequestServices.GetRequiredService<GameFactory>();

	/// <summary>
	/// Makes a game (multipart: name, description, groupId, and either file, an uploaded .rbxl/.rbxlx, or templatePlaceId,
	/// one of /v1/gametemplates; neither = the starter place).
	/// </summary>
	[HttpPost("/v1/universes/create")]
	[RequestSizeLimit(MaxPlaceBytes + 1024 * 1024)]
	public async Task<IActionResult> Create([FromForm] string? name, [FromForm] string? description, [FromForm] IFormFile? file, [FromForm] long? groupId, [FromForm] long? templatePlaceId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		name = (name ?? "").Trim();
		if (name.Length == 0 || name.Length > 50) return Err(400, 1, "Name is required (max 50 characters).");
		if (await _filter.CheckNameAsync(name, me.Value, 1) is { } badName) return badName;
		description = await _filter.PublicAsync(description ?? "", me.Value);
		if (description == null) return Roblox.TextFilter.Client.TextFilterClient.Down();
		var hasFile = file != null && file.Length > 0;
		GameTemplates.Template? template = null;
		if (!hasFile)
		{
			template = GameTemplates.ByPlace(templatePlaceId is > 0 ? templatePlaceId.Value : GameTemplates.StarterPlaceId);
			if (template == null) return Err(400, 6, "That template does not exist.");
		}
		else if (file!.Length > MaxPlaceBytes) return Err(400, 3, "The place file is too large.");
		var creatorType = groupId > 0 ? "Group" : "User";
		var creatorId = groupId > 0 ? groupId.Value : me.Value;
		if (!await CanManageAsync(me.Value, creatorType, creatorId)) return Err(403, 4, "You do not have permission to create games for this group.");
		byte[]? bytes;
		if (hasFile)
		{
			using var ms = new MemoryStream();
			await file!.CopyToAsync(ms);
			bytes = ms.ToArray();
			if (!IsPlaceFile(bytes)) return Err(400, 5, "That is not a Rophix place file.");
		}
		else if ((bytes = await Factory().TemplatePlaceAsync(template!.PlaceId)) == null) return Err(503, 0, "The template is not available right now, please try again.");

		var u = await Factory().NewGameAsync(name, description ?? "", creatorType, creatorId, bytes, template);
		if (u == null) return Err(503, 0, "Upload failed, please try again.");
		return Ok(new { universeId = u.Id, rootPlaceId = u.RootPlaceId });
	}

	public class LegacyCreateBody { public long? templatePlaceIdToUse { get; set; } public long? groupId { get; set; } }

	/// <summary>
	/// Studio's Publish to Roblox as a new game (2021 CreateGameRequest, json templatePlaceIdToUse): a private game from
	/// that template (starter place when unknown), answers UniverseId / RootPlaceId. Studio uploads its place over the root
	/// place and names the game through configuration right after.
	/// </summary>
	[HttpPost("/universes/create")]
	public async Task<IActionResult> CreateLegacy([FromBody] LegacyCreateBody? b, [FromQuery] long? groupId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var template = GameTemplates.ByPlace(b?.templatePlaceIdToUse ?? 0) ?? GameTemplates.Starter;
		var gid = b?.groupId ?? groupId;
		var creatorType = gid > 0 ? "Group" : "User";
		var creatorId = gid > 0 ? gid.Value : me.Value;
		if (!await CanManageAsync(me.Value, creatorType, creatorId)) return Err(403, 4, "You do not have permission to create games for this group.");
		var bytes = await Factory().TemplatePlaceAsync(template.PlaceId);
		if (bytes == null) return Err(503, 0, "The template is not available right now, please try again.");
		var u = await Factory().NewGameAsync("Untitled Game", "", creatorType, creatorId, bytes, template);
		if (u == null) return Err(503, 0, "Upload failed, please try again.");
		// studio reads these case sensitively, like get-universe-containing-place
		return new JsonResult(new { UniverseId = u.Id, RootPlaceId = u.RootPlaceId }, new JsonSerializerOptions());
	}

	/// <summary>
	/// Gets the authenticated user's games.
	/// </summary>
	[HttpGet("/v1/user/universes")]
	public async Task<IActionResult> MyUniverses([FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder, [FromQuery] bool includeCollaborations = false)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (!includeCollaborations) return await PageAsync(_db.Universes.Where(u => u.CreatorType == "User" && u.CreatorId == me), limit, cursor);
		// the site's creations list also shows games the user is a team create collaborator on (edit in studio only).
		// studio asks without the flag, its own list of shared games comes from the team create endpoints
		var shared = await _db.Editors.Where(e => e.UserId == me).Select(e => e.UniverseId).ToListAsync();
		return await PageAsync(_db.Universes.Where(u => (u.CreatorType == "User" && u.CreatorId == me) || (u.TeamCreateEnabled && shared.Contains(u.Id))), limit, cursor, me);
	}

	/// <summary>
	/// Gets a group's games (needs ManageGroupGames).
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/universes")]
	public async Task<IActionResult> GroupUniverses(long groupId, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (!await CanManageAsync(me.Value, "Group", groupId)) return Err(403, 4, "You do not have permission to manage this group's games.");
		return await PageAsync(_db.Universes.Where(u => u.CreatorType == "Group" && u.CreatorId == groupId), limit, cursor);
	}

	private async Task<IActionResult> PageAsync(IQueryable<Database.Models.Universe> q, int? limit, string? cursor, long? collaborator = null)
	{
		var take = limit is 10 or 25 or 50 or 100 ? limit.Value : 50;
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var rows = await q.Where(u => after == 0 || u.Id < after).OrderByDescending(u => u.Id).Take(take + 1).ToListAsync();
		var names = Names();
		var data = new List<object>();
		foreach (var u in rows.Take(take)) data.Add(await UniverseRowAsync(u, names));
		// rows the user only collaborates on (cannot configure): not theirs, and no managing role in the owning group
		var collaborations = new List<long>();
		if (collaborator is { } me)
			foreach (var u in rows.Take(take))
				if (!(u.CreatorType == "User" && u.CreatorId == me) && !await CanManageAsync(me, u.CreatorType, u.CreatorId)) collaborations.Add(u.Id);
		return Ok(new { previousPageCursor = (string?)null, nextPageCursor = rows.Count > take ? rows[take - 1].Id.ToString() : null, data, collaborationUniverseIds = collaborations });
	}

	/// <summary>
	/// Gets a universe.
	/// </summary>
	[HttpGet("/v1/universes/{universeId:long}")]
	public async Task<IActionResult> Universe(long universeId)
	{
		var u = await _db.Universes.FindAsync(universeId);
		if (u == null) return Err(404, 1, "The universe does not exist.");
		return Ok(await UniverseRowAsync(u, Names()));
	}

	/// <summary>
	/// Gets universes by ids.
	/// </summary>
	[HttpGet("/v1/universes/multiget")]
	public async Task<IActionResult> Multiget([FromQuery] long[] ids)
	{
		var rows = await _db.Universes.Where(u => ids.Contains(u.Id)).ToListAsync();
		var names = Names();
		var data = new List<object>();
		foreach (var u in rows) data.Add(await UniverseRowAsync(u, names));
		return Ok(new { data });
	}

	/// <summary>
	/// Gets the places in a universe.
	/// </summary>
	[HttpGet("/v1/universes/{universeId:long}/places")]
	public async Task<IActionResult> Places(long universeId)
	{
		var root = (await _db.Universes.AsNoTracking().FirstOrDefaultAsync(u => u.Id == universeId))?.RootPlaceId ?? 0;
		var rows = await _db.Places.Where(p => p.UniverseId == universeId).OrderBy(p => p.Created).ToListAsync();
		// start place first like the 2021 places list
		return Ok(new
		{
			previousPageCursor = (string?)null, nextPageCursor = (string?)null,
			data = rows.OrderByDescending(p => p.Id == root).Select(p => new { id = p.Id, universeId, name = p.Name, description = p.Description, isRootPlace = p.Id == root, maxPlayerCount = p.MaxPlayers, updated = Stamp(p.Updated) })
		});
	}

	private async Task<(Database.Models.Universe? u, IActionResult? err)> ManagedAsync(long universeId)
	{
		var me = await MeAsync();
		if (me == null) return (null, Denied());
		var u = await _db.Universes.FindAsync(universeId);
		if (u == null) return (null, Err(404, 1, "The universe does not exist."));
		if (!await CanManageAsync(me.Value, u.CreatorType, u.CreatorId)) return (null, Err(403, 2, "You are not authorized to configure this universe."));
		return (u, null);
	}

	/// <summary>
	/// Makes the game public.
	/// </summary>
	[HttpPost("/v1/universes/{universeId:long}/activate")]
	public async Task<IActionResult> Activate(long universeId)
	{
		var (u, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		u!.IsActive = true;
		u.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Makes the game private.
	/// </summary>
	[HttpPost("/v1/universes/{universeId:long}/deactivate")]
	public async Task<IActionResult> Deactivate(long universeId)
	{
		var (u, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		u!.IsActive = false;
		// only public games can sell access or private servers
		u.IsForSale = false;
		u.AllowPrivateServers = false;
		u.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	private static object Config(Database.Models.Universe u, int maxPlayers) => new
	{
		allowPrivateServers = u.AllowPrivateServers, privateServerPrice = u.AllowPrivateServers ? u.PrivateServerPrice : (long?)null, id = u.Id, name = u.Name, description = u.Description, rootPlaceId = u.RootPlaceId,
		universeAvatarType = u.AvatarType, universeScaleType = "AllScales", universeAnimationType = u.AnimationType,
		universeCollisionType = u.CollisionType, universeBodyType = "Standard", universeJointPositioningType = "Standard",
		// studio game settings avatar page
		universeAvatarMinScales = AvatarSettings.MinScales(AvatarSettings.ReadScales(u.AvatarScales)),
		universeAvatarMaxScales = AvatarSettings.MaxScales(AvatarSettings.ReadScales(u.AvatarScales)),
		universeAvatarAssetOverrides = AvatarSettings.ReadOverrides(u.AvatarOverrides),
		isArchived = false, isFriendsOnly = u.IsFriendsOnly, genre = u.Genre, playableDevices = new[] { "Computer" },
		isForSale = u.IsForSale, price = u.IsForSale ? u.Price : (long?)null, isStudioAccessToApisAllowed = u.StudioApiAccess, privacyType = GameAccess.Privacy(u),
		allowGear = u.AllowGear, allowedGearCategories = GameAccess.GearList(u), isCopyingAllowed = u.IsCopyingAllowed, maxPlayers,
		// the game server reads these on join; without IsThirdPartyTeleportAllowed it rejects the join as an invalid teleport
		permissions = new { IsThirdPartyTeleportAllowed = true, IsThirdPartyAssetAllowed = true, IsThirdPartyPurchaseAllowed = true },
		studioAccessToApisAllowed = u.StudioApiAccess
	};

	/// <summary>
	/// Open config read the game server fetches on join (v2). No owner gate.
	/// </summary>
	[HttpGet("/v2/universes/{universeId:long}/configuration")]
	public async Task<IActionResult> GetConfigV2(long universeId)
	{
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null) return Err(404, 1, "The universe does not exist.");
		var root = await _db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == u.RootPlaceId);
		return new JsonResult(Config(u, root?.MaxPlayers ?? 10), new System.Text.Json.JsonSerializerOptions());
	}

	/// <summary>
	/// Gets a universe's settings.
	/// </summary>
	[HttpGet("/v1/universes/{universeId:long}/configuration")]
	public async Task<IActionResult> GetConfig(long universeId)
	{
		var (u, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		var root = await _db.Places.FindAsync(u!.RootPlaceId);
		return Ok(Config(u, root?.MaxPlayers ?? 10));
	}

	public class ConfigBody
	{
		public string? name { get; set; }
		public string? description { get; set; }
		public string? universeAvatarType { get; set; }
		public string? genre { get; set; }
		public bool? allowGear { get; set; }
		public string[]? allowedGearCategories { get; set; } // empty = all gear
		public bool? isCopyingAllowed { get; set; }
		public int? maxPlayers { get; set; }
		public bool? isFriendsOnly { get; set; }
		public bool? isForSale { get; set; }
		public long? price { get; set; }
		public bool? allowPrivateServers { get; set; }
		public long? privateServerPrice { get; set; }
		public string? privacyType { get; set; } // Public, FriendsOnly, Private (sets isActive too)
		public string? universeAnimationType { get; set; } // PlayerChoice, Standard
		public string? universeCollisionType { get; set; } // OuterBox, InnerBox
		public System.Text.Json.JsonElement? universeAvatarMinScales { get; set; }
		public System.Text.Json.JsonElement? universeAvatarMaxScales { get; set; }
		public System.Text.Json.JsonElement? universeAvatarAssetOverrides { get; set; }
		public bool? studioAccessToApisAllowed { get; set; } // studio game settings, Security
		public bool? isStudioAccessToApisAllowed { get; set; }
	}

	private static readonly string[] AvatarTypes = { "MorphToR6", "MorphToR15", "PlayerChoice" };
	private static readonly string[] Genres = { "All", "Adventure", "Building", "Comedy", "Fighting", "FPS", "Horror", "Medieval", "Military", "Naval", "RPG", "SciFi", "Sports", "TownAndCity", "Western" };

	/// <summary>
	/// Updates universe settings (name and description also go to the root place, like 2021).
	/// </summary>
	[HttpPatch("/v1/universes/{universeId:long}/configuration")]
	[HttpPatch("/v2/universes/{universeId:long}/configuration")]
	public async Task<IActionResult> SetConfig(long universeId, [FromBody] ConfigBody b)
	{
		var (u, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		var root = await _db.Places.FindAsync(u!.RootPlaceId);
		var avatarRules = AvatarRules(u);
		if (b.name != null)
		{
			var n = b.name.Trim();
			if (n.Length == 0 || n.Length > 50) return Err(400, 3, "Name must be 1 to 50 characters.");
			if (n != u.Name && await _filter.CheckNameAsync(n, 0, 3) is { } badName) return badName;
			u.Name = n;
			if (root != null) root.Name = n;
		}
		if (b.description != null)
		{
			if (b.description.Length > 1000) return Err(400, 4, "Description is too long.");
			var desc = await _filter.PublicAsync(b.description, 0);
			if (desc == null) return Roblox.TextFilter.Client.TextFilterClient.Down();
			u.Description = desc;
			if (root != null) root.Description = desc;
		}
		if (b.universeAvatarType != null)
		{
			if (!AvatarTypes.Contains(b.universeAvatarType)) return Err(400, 5, "Invalid avatar type.");
			u.AvatarType = b.universeAvatarType;
		}
		if (b.genre != null)
		{
			if (!Genres.Contains(b.genre)) return Err(400, 6, "Invalid genre.");
			u.Genre = b.genre;
		}
		if (b.universeAnimationType != null)
		{
			if (b.universeAnimationType is not ("PlayerChoice" or "Standard")) return Err(400, 14, "Invalid animation type.");
			u.AnimationType = b.universeAnimationType;
		}
		if (b.universeCollisionType != null)
		{
			if (b.universeCollisionType is not ("OuterBox" or "InnerBox")) return Err(400, 15, "Invalid collision type.");
			u.CollisionType = b.universeCollisionType;
		}
		if (b.universeAvatarMinScales != null || b.universeAvatarMaxScales != null)
		{
			var (json, error) = AvatarSettings.UpdateScales(u.AvatarScales, b.universeAvatarMinScales, b.universeAvatarMaxScales);
			if (error != null) return Err(400, 24, error);
			u.AvatarScales = json!;
		}
		if (b.universeAvatarAssetOverrides is { } overrides)
		{
			var (json, error) = AvatarSettings.UpdateOverrides(u.AvatarOverrides, overrides);
			if (error != null) return Err(400, 25, error);
			u.AvatarOverrides = json!;
		}
		if (b.privacyType != null)
		{
			if (b.privacyType is not ("Public" or "FriendsOnly" or "Private")) return Err(400, 8, "Invalid privacy type.");
			u.IsActive = b.privacyType != "Private";
			u.IsFriendsOnly = b.privacyType == "FriendsOnly";
		}
		if (b.isFriendsOnly != null) u.IsFriendsOnly = b.isFriendsOnly.Value;
		if (b.price != null)
		{
			if (b.price < 25 || b.price > 1000) return Err(400, 9, "Paid access price must be between 25 and 1,000 Rophux.");
			u.Price = b.price.Value;
		}
		if (b.isForSale != null) u.IsForSale = b.isForSale.Value;
		// studio saves the paid access switch and its price as two separate requests, the switch alone starts at the minimum
		if (b.isForSale == true && b.price == null && u.Price < 25) u.Price = 25;
		if ((b.studioAccessToApisAllowed ?? b.isStudioAccessToApisAllowed) is { } apis) u.StudioApiAccess = apis;
		if (b.privateServerPrice != null)
		{
			if (b.privateServerPrice < 0 || b.privateServerPrice > 1_000_000) return Err(400, 10, "Invalid private server price.");
			u.PrivateServerPrice = b.privateServerPrice.Value;
		}
		if (b.allowPrivateServers != null) u.AllowPrivateServers = b.allowPrivateServers.Value;
		if ((u.IsForSale || u.AllowPrivateServers) && !GameAccess.IsPublic(u)) return Err(400, 11, GameAccess.PublicRule);
		if (u.IsForSale && u.AllowPrivateServers) return Err(400, 12, GameAccess.PaidAccessRule);
		if (u.IsForSale && u.Price < 25) return Err(400, 9, "Paid access price must be between 25 and 1,000 Rophux.");
		if (u.IsForSale) await HttpContext.RequestServices.GetRequiredService<GameAccess>().EnsurePaidProductAsync(u);
		if (b.allowGear != null) u.AllowGear = b.allowGear.Value;
		if (b.allowedGearCategories != null)
		{
			var bad = b.allowedGearCategories.FirstOrDefault(c => !GameAccess.GearCategories.Contains(c));
			if (bad != null) return Err(400, 13, "Invalid gear category.");
			// every category ticked is the same as all gear
			var picked = GameAccess.GearCategories.Where(c => b.allowedGearCategories.Contains(c)).ToList();
			u.AllowedGearCategories = picked.Count == GameAccess.GearCategories.Length ? "" : string.Join(",", picked);
			if (u.AllowGear && picked.Count == 0 && b.allowedGearCategories.Length > 0) u.AllowGear = false;
		}
		if (b.isCopyingAllowed != null) u.IsCopyingAllowed = b.isCopyingAllowed.Value;
		if (b.maxPlayers != null && root != null)
		{
			if (b.maxPlayers < 1 || b.maxPlayers > 100) return Err(400, 7, "Max players must be 1 to 100.");
			root.MaxPlayers = b.maxPlayers.Value;
		}
		u.Updated = DateTime.UtcNow;
		if (root != null) root.Updated = u.Updated;
		if (AvatarRules(u) != avatarRules)
		{
			// a game server reads the avatar rules (game-start-info) once when it starts, so one that is already up
			// keeps spawning the old rig. empty ones close now and the next join starts a server with the new rules,
			// servers with players keep theirs until they empty, like roblox
			var pool = HttpContext.RequestServices.GetRequiredService<GameServerPool>();
			var idle = await _db.Servers.Where(x => x.UniverseId == u.Id && x.Status != "Closed" && x.PrivateServerId >= 0 && x.Playing == 0).ToListAsync();
			foreach (var s in idle) await pool.ShutdownAsync(s);
		}
		await _db.SaveChangesAsync();
		return Ok(Config(u, root?.MaxPlayers ?? 10));
	}

	private static string AvatarRules(Database.Models.Universe u) =>
		string.Join("|", u.AvatarType, u.AnimationType, u.CollisionType, u.AvatarScales, u.AvatarOverrides);

	/// <summary>
	/// Private server settings and counts for a game.
	/// </summary>
	[HttpGet("/v1/universes/{universeId:long}/configuration/vip-servers")]
	public async Task<IActionResult> VipServerConfig(long universeId)
	{
		var (u, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		var now = DateTime.UtcNow;
		return Ok(new
		{
			isEnabled = u!.AllowPrivateServers, price = u.PrivateServerPrice,
			activeServersCount = await _db.PrivateServers.CountAsync(x => x.UniverseId == universeId && x.IsActive),
			activeSubscriptionsCount = await _db.PrivateServers.CountAsync(x => x.UniverseId == universeId && x.SubscriptionActive && x.Price > 0 && x.ExpiresAt > now)
		});
	}

	private async Task<string[]> GearTypesAsync(long universeId)
	{
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null || !u.AllowGear) return Array.Empty<string>();
		var list = GameAccess.GearList(u);
		return list.Length == 0 ? GameAccess.GearCategories : list;
	}

	/// <summary>
	/// Gets a place's configuration.
	/// </summary>
	[HttpGet("/v2/places/{placeId:long}")]
	public async Task<IActionResult> GetPlace(long placeId)
	{
		var p = await _db.Places.FindAsync(placeId);
		if (p == null) return Err(404, 1, "The place does not exist.");
		return Ok(new { maxPlayerCount = p.MaxPlayers, socialSlotType = "Automatic", customSocialSlotsCount = 0, allowCopying = false,
			currentSavedVersion = 0, isAllGenresAllowed = true, allowedGearTypes = await GearTypesAsync(p.UniverseId), maxPlayersAllowed = 100,
			id = p.Id, universeId = p.UniverseId, name = p.Name, description = p.Description,
			isRootPlace = await _db.Universes.AnyAsync(u => u.Id == p.UniverseId && u.RootPlaceId == p.Id), updated = Stamp(p.Updated) });
	}

	/// <summary>
	/// Uploads a new version of a place file (multipart: file).
	/// </summary>
	[HttpPost("/v1/places/{placeId:long}/upload")]
	[RequestSizeLimit(MaxPlaceBytes + 1024 * 1024)]
	public async Task<IActionResult> Upload(long placeId, [FromForm] IFormFile? file)
	{
		var p = await _db.Places.FindAsync(placeId);
		if (p == null) return Err(404, 1, "The place does not exist.");
		var (u, err) = await ManagedAsync(p.UniverseId);
		if (err != null) return err;
		if (file == null || file.Length == 0) return Err(400, 2, "Choose a place file (.rbxl or .rbxlx).");
		if (file.Length > MaxPlaceBytes) return Err(400, 3, "The place file is too large.");
		using var ms = new MemoryStream();
		await file.CopyToAsync(ms);
		var bytes = ms.ToArray();
		if (!IsPlaceFile(bytes)) return Err(400, 5, "That is not a Rophix place file.");
		if (await StorePlaceAsync(placeId, p.Name, u!.CreatorType, u.CreatorId, bytes) == null) return Err(503, 0, "Upload failed, please try again.");
		p.Updated = u.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		using var _ = await CallAsync("thumbnails", HttpMethod.Post, "/i1/cache/invalidate", new { userId = 0, placeId });
		return Ok(new { });
	}

	/// <summary>
	/// Studio Publish to Roblox / Save to Roblox on an existing place: the raw place file is the body
	/// (www ide/publish/UploadExistingAsset, legacy data Data/Upload.ashx). Answers the new version number.
	/// </summary>
	[HttpPost("/ide/publish/UploadExistingAsset")]
	[HttpPost("/Data/Upload.ashx")]
	[RequestSizeLimit(MaxPlaceBytes + 1024 * 1024)]
	public async Task<IActionResult> StudioPublish([FromQuery] long? assetId)
	{
		if (assetId is not > 0) return BadRequest("Missing assetId");
		var p = await _db.Places.FindAsync(assetId.Value);
		if (p == null) return BadRequest("Only places can be published from Studio"); // models/scripts go through uploadnewasset
		var (u, err) = await ManagedAsync(p.UniverseId);
		if (err != null) return err;
		using var ms = new MemoryStream();
		await Request.Body.CopyToAsync(ms);
		var bytes = ms.ToArray();
		if (bytes.Length > 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
		{
			using var gz = new System.IO.Compression.GZipStream(new MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress);
			using var raw = new MemoryStream();
			await gz.CopyToAsync(raw);
			bytes = raw.ToArray();
		}
		if (bytes.Length == 0 || bytes.Length > MaxPlaceBytes || !IsPlaceFile(bytes)) return BadRequest("That is not a Rophix place file.");
		using var doc = await CallAsync("assetdelivery", HttpMethod.Post, "/i1/assets", new
		{
			assetId = p.Id, name = p.Name, assetTypeId = 9, creatorId = u!.CreatorId, creatorType = u.CreatorType == "Group" ? 2 : 1,
			contentBase64 = Convert.ToBase64String(bytes), isUnlisted = true, local = true
		});
		if (doc == null || !doc.RootElement.TryGetProperty("version", out var ver)) return StatusCode(503, "Upload failed, please try again.");
		p.Updated = u.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		using var _ = await CallAsync("thumbnails", HttpMethod.Post, "/i1/cache/invalidate", new { userId = 0, placeId = p.Id });
		return Content(ver.GetInt32().ToString(), "text/plain");
	}

	/// <summary>
	/// Universe of a place (Studio asks before publishing and when opening a place).
	/// </summary>
	[HttpGet("/universes/get-universe-containing-place")]
	public async Task<IActionResult> UniverseContainingPlace([FromQuery] long placeId)
	{
		var p = await _db.Places.AsNoTracking().FirstOrDefaultAsync(x => x.Id == placeId);
		if (p == null) return NotFound(new { errors = new[] { new { code = 1, message = "The place does not exist." } } });
		// studio reads "UniverseId" case sensitively (camelCase gave it 0, the "universes/0" errors)
		return new JsonResult(new { UniverseId = p.UniverseId }, new System.Text.Json.JsonSerializerOptions());
	}

	/// <summary>
	/// Game info for a place, old api format (engine asks while running: studio api access, edit rights).
	/// </summary>
	[HttpGet("/universes/get-info")]
	public async Task<IActionResult> UniverseInfoLegacy([FromQuery] long placeId, [FromQuery] long? universeId)
	{
		var p = placeId > 0 ? await _db.Places.AsNoTracking().FirstOrDefaultAsync(x => x.Id == placeId) : null;
		var uid = universeId ?? p?.UniverseId ?? 0;
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == uid);
		if (u == null) return NotFound(new { errors = new[] { new { code = 1, message = "The universe does not exist." } } });
		var me = await MeAsync();
		var canEdit = me != null && await CanManageAsync(me.Value, u.CreatorType, u.CreatorId);
		return new JsonResult(new
		{
			Name = u.Name, Description = u.Description, RootPlace = u.RootPlaceId, UniverseId = u.Id,
			StudioAccessToApisAllowed = u.StudioApiAccess, CurrentUserHasEditPermissions = canEdit, ValidAssetTypes = Array.Empty<string>()
		}, new System.Text.Json.JsonSerializerOptions());
	}

	/// <summary>
	/// Places of a game, old api format (studio game explorer).
	/// </summary>
	[HttpGet("/universes/get-universe-places")]
	public async Task<IActionResult> UniversePlacesLegacy([FromQuery] long universeId, [FromQuery] int? page)
	{
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null) return NotFound(new { errors = new[] { new { code = 1, message = "The universe does not exist." } } });
		const int size = 50;
		var p = Math.Max(page ?? 1, 1);
		var rows = await _db.Places.AsNoTracking().Where(x => x.UniverseId == universeId).OrderByDescending(x => x.Id == u.RootPlaceId).ThenBy(x => x.Created)
			.Skip((p - 1) * size).Take(size + 1).ToListAsync();
		return new JsonResult(new
		{
			FinalPage = rows.Count <= size, RootPlace = u.RootPlaceId,
			Places = rows.Take(size).Select(x => new { PlaceId = x.Id, Name = x.Name }), PageSize = size
		}, new System.Text.Json.JsonSerializerOptions());
	}

	/// <summary>
	/// Asset aliases of a game (studio game explorer). Aliases aren't kept here.
	/// </summary>
	[HttpGet("/universes/get-aliases")]
	public IActionResult UniverseAliases([FromQuery] long universeId, [FromQuery] int? page) =>
		new JsonResult(new { FinalPage = true, Aliases = Array.Empty<object>(), PageSize = 50 }, new System.Text.Json.JsonSerializerOptions());
}
