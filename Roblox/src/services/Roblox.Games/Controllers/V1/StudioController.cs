using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Games.Database;
using Roblox.Users.Client;

namespace Roblox.Games.Controllers;

/// <summary>
/// What 2021 Studio needs from develop/www: the start page game lists, its cloud blobs, team create
/// (settings, collaborators, sessions and their saves) and the game server dev console check.
/// </summary>
[ApiController]
public class StudioController : ControllerBase
{
	private const int MaxEditors = 100;
	private const int MaxStudioData = 256 * 1024;
	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly UsersClient _users;
	private readonly GameAccess _access;
	private readonly CreatorNames _names;
	private readonly ILogger<StudioController> _log;

	public StudioController(AppDbContext db, AuthClient auth, UsersClient users, GameAccess access, CreatorNames names, ILogger<StudioController> log)
	{
		_db = db;
		_auth = auth;
		_users = users;
		_access = access;
		_names = names;
		_log = log;
	}

	private static IActionResult Err(int status, int code, string message) => new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };
	private static IActionResult Denied() => Err(401, 0, "Authorization has been denied for this request.");
	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;

	private async Task<(Database.Models.Universe? u, long me, IActionResult? err)> ManagedAsync(long universeId)
	{
		var me = await MeAsync();
		if (me == null) return (null, 0, Denied());
		var u = await _db.Universes.FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null) return (null, 0, Err(404, 1, "The universe does not exist."));
		if (!await _access.CanManageAsync(me.Value, u)) return (null, 0, Err(403, 2, "You are not authorized to configure this universe."));
		return (u, me.Value, null);
	}

	private async Task<object> UserRowAsync(long id)
	{
		InternalUser? u = null;
		try { u = await _users.GetByIdAsync(id); } catch { }
		var name = u?.Name ?? "";
		return new { userId = id, username = name, displayName = string.IsNullOrEmpty(u?.DisplayName) ? name : u.DisplayName, buildersClubMembershipType = "None" };
	}

	// ---- start page lists ----

	/// <summary>
	/// Studio start page game lists. q: "creator:User" (my games), "creator:Group groups:N", "creator:Team" (shared with me),
	/// optionally followed by search words.
	/// </summary>
	[HttpGet("/v1/search/universes")]
	public async Task<IActionResult> Search([FromQuery] string? q, [FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sort)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		string? creator = null;
		var groups = new List<long>();
		var words = new List<string>();
		foreach (var part in (q ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
		{
			if (part.StartsWith("creator:", StringComparison.OrdinalIgnoreCase)) creator = part[8..];
			else if (part.StartsWith("groups:", StringComparison.OrdinalIgnoreCase))
				groups.AddRange(part[7..].Split(',').Select(x => long.TryParse(x, out var g) ? g : 0).Where(g => g > 0));
			else if (!part.Contains(':')) words.Add(part);
		}

		IQueryable<Database.Models.Universe> query;
		if (string.Equals(creator, "Group", StringComparison.OrdinalIgnoreCase))
		{
			// only groups where the role can manage games
			var allowed = new List<long>();
			foreach (var g in groups.Distinct().Take(50))
				if (await _access.CanManageAsync(me.Value, new Database.Models.Universe { CreatorType = "Group", CreatorId = g })) allowed.Add(g);
			query = _db.Universes.Where(u => u.CreatorType == "Group" && allowed.Contains(u.CreatorId));
		}
		else if (string.Equals(creator, "Team", StringComparison.OrdinalIgnoreCase))
		{
			var shared = _db.Editors.Where(e => e.UserId == me).Select(e => e.UniverseId);
			query = _db.Universes.Where(u => shared.Contains(u.Id) && !(u.CreatorType == "User" && u.CreatorId == me));
		}
		else query = _db.Universes.Where(u => u.CreatorType == "User" && u.CreatorId == me);
		foreach (var w in words) query = query.Where(u => u.Name.Contains(w));

		query = (sort ?? "").TrimStart('-').ToLowerInvariant() switch
		{
			"lastupdated" => sort!.StartsWith('-') ? query.OrderByDescending(u => u.Updated) : query.OrderBy(u => u.Updated),
			"name" => sort!.StartsWith('-') ? query.OrderByDescending(u => u.Name) : query.OrderBy(u => u.Name),
			_ => sort != null && !sort.StartsWith('-') ? query.OrderBy(u => u.Id) : query.OrderByDescending(u => u.Id) // GameCreated
		};
		var take = Math.Clamp(limit ?? 25, 1, 100);
		var skip = int.TryParse(cursor, out var c) ? Math.Max(c, 0) : 0;
		var rows = await query.Skip(skip).Take(take + 1).ToListAsync();
		var data = new List<object>();
		foreach (var u in rows.Take(take)) data.Add(await DevelopController.UniverseRowAsync(u, _names));
		return Ok(new
		{
			previousPageCursor = skip > 0 ? Math.Max(skip - take, 0).ToString() : null,
			nextPageCursor = rows.Count > take ? (skip + take).ToString() : null,
			data
		});
	}

	/// <summary>
	/// New place templates (Studio's New tab, the create page): roblox's 2021 list under roblox's ids.
	/// </summary>
	[HttpGet("/v1/gametemplates")]
	public IActionResult Templates([FromQuery] int? limit) =>
		Ok(new { data = GameTemplates.All.Take(Math.Clamp(limit ?? 100, 1, 100)).Select(GameTemplates.Row) });

	// ---- studio cloud blobs ----

	/// <summary>
	/// Studio's per user data (installed plugins, beta features), stored as the raw string it sent.
	/// </summary>
	[HttpGet("/v1/user/studiodata")]
	public async Task<IActionResult> GetStudioData([FromQuery] string? clientKey)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var row = await _db.StudioData.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == me && x.ClientKey == (clientKey ?? ""));
		return Content(row?.Value ?? "", "application/json");
	}

	[HttpPost("/v1/user/studiodata")]
	public async Task<IActionResult> SetStudioData([FromQuery] string? clientKey)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (string.IsNullOrEmpty(clientKey) || clientKey.Length > 100) return Err(400, 1, "Invalid client key.");
		using var reader = new StreamReader(Request.Body);
		var value = await reader.ReadToEndAsync();
		if (value.Length > MaxStudioData) return Err(400, 2, "The data is too large.");
		var row = await _db.StudioData.FirstOrDefaultAsync(x => x.UserId == me && x.ClientKey == clientKey);
		if (row == null) _db.StudioData.Add(row = new Database.Models.StudioData { UserId = me.Value, ClientKey = clientKey });
		row.Value = value;
		row.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	// ---- packages ----

	/// <summary>
	/// Package symbolic links (studio asks when opening a place). Packages aren't a thing here yet.
	/// </summary>
	[HttpGet("/v1/places/{placeId:long}/symbolic-links")]
	[HttpGet("/v1/universes/{universeId:long}/symbolic-links")]
	[HttpGet("/v1/places/{placeId:long}/assets/{assetId:long}/symbolic-links")]
	public IActionResult SymbolicLinks() => Ok(new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = Array.Empty<object>() });

	// ---- plugin permissions ----

	private const string PluginKey = "plugin-permissions:";

	/// <summary>
	/// What the user allowed each plugin (script injection, http domains), apis studio-user-settings.
	/// Kept as studio sent it, one studiodata row per plugin.
	/// </summary>
	[HttpGet("/studio-user-settings/plugin-permissions")]
	public async Task<IActionResult> PluginPermissions([FromQuery] long? exclusiveStartId, [FromQuery] int? pageSize)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var rows = await _db.StudioData.AsNoTracking().Where(x => x.UserId == me && x.ClientKey.StartsWith(PluginKey) && x.Id > (exclusiveStartId ?? 0))
			.OrderBy(x => x.Id).Take(Math.Clamp(pageSize ?? 10, 1, 100)).ToListAsync();
		var list = new List<JsonElement>();
		foreach (var r in rows)
			try { list.Add(JsonDocument.Parse(r.Value).RootElement.Clone()); } catch { }
		return new JsonResult(list);
	}

	[HttpGet("/studio-user-settings/plugin-permissions/types")]
	public IActionResult PluginPermissionTypes() => new JsonResult(Array.Empty<object>());

	[HttpPut("/studio-user-settings/plugin-permissions/{pluginId:long}")]
	[HttpPost("/studio-user-settings/plugin-permissions/{pluginId:long}")]
	[HttpPatch("/studio-user-settings/plugin-permissions/{pluginId:long}")]
	public async Task<IActionResult> SetPluginPermissions(long pluginId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		using var reader = new StreamReader(Request.Body);
		var raw = await reader.ReadToEndAsync();
		if (raw.Length > 64 * 1024) return Err(400, 2, "The data is too large.");
		var obj = new Dictionary<string, JsonElement>();
		try { obj = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(raw) ?? obj; } catch { return Err(400, 1, "Invalid permissions."); }
		obj["pluginId"] = JsonSerializer.SerializeToElement(pluginId);
		var key = PluginKey + pluginId;
		var row = await _db.StudioData.FirstOrDefaultAsync(x => x.UserId == me && x.ClientKey == key);
		if (row == null) _db.StudioData.Add(row = new Database.Models.StudioData { UserId = me.Value, ClientKey = key });
		row.Value = JsonSerializer.Serialize(obj);
		row.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	[HttpDelete("/studio-user-settings/plugin-permissions/{pluginId:long}")]
	public async Task<IActionResult> RemovePluginPermissions(long pluginId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var key = PluginKey + pluginId;
		await _db.StudioData.Where(x => x.UserId == me && x.ClientKey == key).ExecuteDeleteAsync();
		return Ok(new { });
	}

	// ---- game server dev console ----

	/// <summary>
	/// Game servers ask this before showing a player the server side of the dev console (log + command bar).
	/// The place comes from rcc's Roblox-Place-Id header.
	/// </summary>
	[HttpGet("/v1/user/{userId:long}/is-admin-developer-console-enabled")]
	public async Task<IActionResult> DevConsoleEnabled(long userId, [FromQuery] long? placeId)
	{
		var pid = placeId ?? (long.TryParse(Request.Headers["Roblox-Place-Id"].ToString(), out var h) ? h : 0);
		var p = pid > 0 ? await _db.Places.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pid) : null;
		var u = p == null ? null : await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == p.UniverseId);
		var ok = u != null && userId > 0 && await _access.CanEditAsync(userId, u);
		return Ok(new { isAdminDeveloperConsoleEnabled = ok });
	}

	// ---- team create settings ----

	/// <summary>
	/// Team create on/off.
	/// </summary>
	[HttpGet("/v1/universes/{universeId:long}/teamcreate")]
	public async Task<IActionResult> GetTeamCreate(long universeId)
	{
		var (u, _, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		return Ok(new { isEnabled = u!.TeamCreateEnabled });
	}

	// studio's native http sends these json bodies without a json content type, so [FromBody] answered 415
	private async Task<JsonElement> RawJsonAsync()
	{
		using var reader = new StreamReader(Request.Body);
		var text = await reader.ReadToEndAsync();
		try { return string.IsNullOrWhiteSpace(text) ? default : JsonDocument.Parse(text).RootElement.Clone(); } catch { return default; }
	}

	private static bool? Bool(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ValueKind switch
		{
			JsonValueKind.True => true, JsonValueKind.False => false,
			JsonValueKind.String => bool.TryParse(v.GetString(), out var s) ? s : null, _ => null
		} : null;

	private static long Long(JsonElement e, string name) =>
		e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
			? v.ValueKind == JsonValueKind.Number ? v.GetInt64() : long.TryParse(v.GetString(), out var l) ? l : 0 : 0;

	[HttpPatch("/v1/universes/{universeId:long}/teamcreate")]
	[HttpPost("/v1/universes/{universeId:long}/teamcreate")]
	public async Task<IActionResult> SetTeamCreate(long universeId, [FromQuery] bool? isEnabled)
	{
		var (u, _, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		var on = Bool(await RawJsonAsync(), "isEnabled") ?? isEnabled;
		if (on == null) return Err(400, 3, "isEnabled is required.");
		_log.LogInformation("team create {State} for universe {Universe}", on.Value ? "on" : "off", universeId);
		u!.TeamCreateEnabled = on.Value;
		u.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Whether a place opens as a team create session (www/api /universes/{id}/cloudeditenabled).
	/// </summary>
	[HttpGet("/universes/{universeId:long}/cloudeditenabled")]
	public async Task<IActionResult> CloudEditEnabled(long universeId)
	{
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == universeId);
		return Ok(new { enabled = u?.TeamCreateEnabled ?? false });
	}

	/// <summary>
	/// What the signed in user may do with a game.
	/// </summary>
	[HttpGet("/v1/universes/{universeId:long}/permissions")]
	[HttpGet("/v1/universes/{universeId:long}/context-permission")]
	public async Task<IActionResult> MyPermissions(long universeId)
	{
		var me = await MeAsync();
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null) return Err(404, 1, "The universe does not exist.");
		var manage = me != null && await _access.CanManageAsync(me.Value, u);
		var edit = me != null && (manage || await _db.Editors.AnyAsync(e => e.UniverseId == u.Id && e.UserId == me));
		return Ok(new { canManage = manage, canCloudEdit = edit });
	}

	// ---- collaborators ----

	/// <summary>
	/// Team create collaborators of a game.
	/// </summary>
	[HttpGet("/v1/universes/{universeId:long}/teamcreate/memberships")]
	public async Task<IActionResult> Memberships(long universeId)
	{
		var (u, _, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		var ids = await _db.Editors.AsNoTracking().Where(e => e.UniverseId == u!.Id).OrderBy(e => e.Id).Select(e => e.UserId).ToListAsync();
		var data = new List<object>();
		foreach (var id in ids) data.Add(await UserRowAsync(id));
		return Ok(new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data });
	}

	[HttpPost("/v1/universes/{universeId:long}/teamcreate/memberships")]
	public async Task<IActionResult> AddMember(long universeId, [FromQuery] long? userId)
	{
		var (u, _, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		var target = Long(await RawJsonAsync(), "userId") is var l && l > 0 ? l : userId ?? 0;
		var e = await AddEditorAsync(u!, target);
		return e ?? Ok(new { });
	}

	[HttpDelete("/v1/universes/{universeId:long}/teamcreate/memberships")]
	public async Task<IActionResult> RemoveMember(long universeId, [FromQuery] long? userId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var u = await _db.Universes.FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null) return Err(404, 1, "The universe does not exist.");
		var target = Long(await RawJsonAsync(), "userId") is var l && l > 0 ? l : userId ?? 0;
		// managers remove anyone, a collaborator can leave (studio's "leave team create")
		if (target != me && !await _access.CanManageAsync(me.Value, u)) return Err(403, 2, "You are not authorized to configure this universe.");
		await _db.Editors.Where(x => x.UniverseId == u.Id && x.UserId == target).ExecuteDeleteAsync();
		return Ok(new { });
	}

	private async Task<IActionResult?> AddEditorAsync(Database.Models.Universe u, long userId)
	{
		if (userId <= 0) return Err(400, 3, "The user is invalid.");
		if (u.CreatorType == "User" && u.CreatorId == userId) return null; // owner already edits
		InternalUser? user = null;
		try { user = await _users.GetByIdAsync(userId); } catch { }
		if (user == null) return Err(400, 3, "The user is invalid.");
		if (await _db.Editors.AnyAsync(e => e.UniverseId == u.Id && e.UserId == userId)) return null;
		if (await _db.Editors.CountAsync(e => e.UniverseId == u.Id) >= MaxEditors) return Err(400, 4, "This game has too many collaborators.");
		_db.Editors.Add(new Database.Models.UniverseEditor { UniverseId = u.Id, UserId = userId, Created = DateTime.UtcNow });
		await _db.SaveChangesAsync();
		return null;
	}

	/// <summary>
	/// Games the signed in user collaborates on.
	/// </summary>
	[HttpGet("/v1/user/teamcreate/memberships")]
	public async Task<IActionResult> MyMemberships()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var shared = _db.Editors.Where(e => e.UserId == me).Select(e => e.UniverseId);
		var rows = await _db.Universes.AsNoTracking().Where(u => shared.Contains(u.Id)).OrderByDescending(u => u.Id).Take(100).ToListAsync();
		var data = new List<object>();
		foreach (var u in rows) data.Add(await DevelopController.UniverseRowAsync(u, _names));
		return Ok(new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data });
	}

	/// <summary>
	/// Game settings > Permissions (v2): collaborators with Edit.
	/// </summary>
	[HttpGet("/v2/universes/{universeId:long}/permissions")]
	public async Task<IActionResult> Permissions(long universeId)
	{
		var (u, _, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		var ids = await _db.Editors.AsNoTracking().Where(e => e.UniverseId == u!.Id).OrderBy(e => e.Id).Select(e => e.UserId).ToListAsync();
		var data = new List<object>();
		foreach (var id in ids)
		{
			InternalUser? user = null;
			try { user = await _users.GetByIdAsync(id); } catch { }
			data.Add(new { subjectType = "User", subjectId = id, userId = id, userName = user?.Name ?? "", action = "Edit", allowedPermissions = "Play,Edit", universeId = u!.Id });
		}
		return Ok(new { data });
	}

	// studio sends [{ subjectType, subjectId, action }], action/subjectType as names or enum numbers
	private static List<(long id, bool edit)> ReadPermissions(JsonElement body)
	{
		var list = new List<(long, bool)>();
		var items = body.ValueKind == JsonValueKind.Array ? body
			: body.ValueKind == JsonValueKind.Object && body.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array ? d : default;
		if (items.ValueKind != JsonValueKind.Array) return list;
		foreach (var p in items.EnumerateArray())
		{
			if (p.TryGetProperty("subjectType", out var st) && (st.ValueKind == JsonValueKind.String ? st.GetString() != "User" : st.ValueKind == JsonValueKind.Number && st.GetInt32() != 1))
				continue; // group role permissions aren't a thing here, group games go by ManageGroupGames
			if (!p.TryGetProperty("subjectId", out var sid) || sid.ValueKind != JsonValueKind.Number) continue;
			var edit = !p.TryGetProperty("action", out var a)
				|| (a.ValueKind == JsonValueKind.String ? string.Equals(a.GetString(), "Edit", StringComparison.OrdinalIgnoreCase) : a.ValueKind == JsonValueKind.Number && a.GetInt32() == 2);
			list.Add((sid.GetInt64(), edit));
		}
		return list;
	}

	// studio sends every step separately (Play and Edit entries for the same user), only Edit makes a collaborator
	[HttpPost("/v2/universes/{universeId:long}/permissions_batched")]
	public async Task<IActionResult> AddPermissions(long universeId, [FromBody] JsonElement body)
	{
		var (u, _, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		foreach (var (id, edit) in ReadPermissions(body))
		{
			if (!edit) continue; // Play: anyone who can see the game already plays it
			var e = await AddEditorAsync(u!, id);
			if (e != null) return e;
		}
		return Ok(new { });
	}

	// dropping Edit (downgrade to Play) or the user altogether both end the collaboration
	[HttpDelete("/v2/universes/{universeId:long}/permissions_batched")]
	public async Task<IActionResult> RemovePermissions(long universeId, [FromBody] JsonElement body)
	{
		var (u, _, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		var ids = ReadPermissions(body).Select(x => x.id).Distinct().ToList();
		await _db.Editors.Where(x => x.UniverseId == u!.Id && ids.Contains(x.UserId)).ExecuteDeleteAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Game settings > Options > Shut Down All Servers: every running game server of the game
	/// (team create sessions stay up, they save on their own).
	/// </summary>
	[HttpPost("/v2/universes/{universeId:long}/shutdown")]
	[HttpPost("/v1/universes/{universeId:long}/shutdown")]
	public async Task<IActionResult> Shutdown(long universeId, [FromServices] GameServerPool pool)
	{
		var (u, _, err) = await ManagedAsync(universeId);
		if (err != null) return err;
		var servers = await _db.Servers.Where(s => s.UniverseId == u!.Id && s.Status != "Closed" && s.PrivateServerId != Database.Models.GameServer.CloudEdit).ToListAsync();
		await Task.WhenAll(servers.Select(s => pool.ShutdownAsync(s)));
		await _db.SaveChangesAsync();
		_log.LogInformation("shut down {Count} servers of universe {Universe}", servers.Count, u!.Id);
		return Ok(new { });
	}

	// ---- sessions ----

	/// <summary>
	/// Who is in a place's team create session right now.
	/// </summary>
	[HttpGet("/v1/places/{placeId:long}/teamcreate/active_session/members")]
	public async Task<IActionResult> ActiveMembers(long placeId)
	{
		var s = await _db.Servers.AsNoTracking()
			.Where(x => x.PlaceId == placeId && x.PrivateServerId == Database.Models.GameServer.CloudEdit && x.Status == "Running")
			.OrderByDescending(x => x.Created).FirstOrDefaultAsync();
		var data = new List<object>();
		if (s != null)
			foreach (var id in s.PlayerIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse))
			{
				InternalUser? user = null;
				try { user = await _users.GetByIdAsync(id); } catch { }
				data.Add(new { id, name = user?.Name ?? "", displayName = string.IsNullOrEmpty(user?.DisplayName) ? user?.Name ?? "" : user.DisplayName });
			}
		return Ok(new { data });
	}

	/// <summary>
	/// A team create server saving its place (autosave, Studio's save, last editor leaving). Only the running
	/// cloud edit job of that place can save (Roblox-Game-Id / Roblox-Place-Id headers rcc sends).
	/// </summary>
	[HttpPost("/ide/publish/UploadFromCloudEdit")]
	[RequestSizeLimit(100L * 1024 * 1024 + 1024 * 1024)]
	public async Task<IActionResult> UploadFromCloudEdit([FromQuery] long? assetId)
	{
		if (!Guid.TryParse(Request.Headers["Roblox-Game-Id"].ToString(), out var jobId)) return Err(403, 0, "Unknown game server.");
		var server = await _db.Servers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == jobId && x.PrivateServerId == Database.Models.GameServer.CloudEdit && x.Status != "Closed");
		if (server == null) return Err(403, 0, "Unknown game server.");
		var placeId = assetId ?? (long.TryParse(Request.Headers["Roblox-Place-Id"].ToString(), out var h) ? h : server.PlaceId);
		if (placeId != server.PlaceId) return Err(400, 1, "That place isn't this session's.");
		var p = await _db.Places.FirstOrDefaultAsync(x => x.Id == placeId);
		var u = p == null ? null : await _db.Universes.FirstOrDefaultAsync(x => x.Id == p.UniverseId);
		if (p == null || u == null) return Err(404, 1, "The place does not exist.");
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
		if (bytes.Length < 16) return Err(400, 2, "Empty place.");
		var (st, doc) = await _access.CallAsync("assetdelivery", HttpMethod.Post, "/i1/assets", new
		{
			assetId = p.Id, name = p.Name, assetTypeId = 9, creatorId = u.CreatorId, creatorType = u.CreatorType == "Group" ? 2 : 1,
			contentBase64 = Convert.ToBase64String(bytes), isUnlisted = true, local = true
		});
		using var _d = doc;
		if (st != 200 || doc == null) return Err(503, 0, "Save failed.");
		p.Updated = u.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		var version = doc.RootElement.TryGetProperty("version", out var v) ? v.GetInt32() : 0;
		_log.LogInformation("team create save place {Place} job {Job} version {Version} ({Size} bytes)", p.Id, jobId, version, bytes.Length);
		return Ok(new { success = true, version });
	}
}
