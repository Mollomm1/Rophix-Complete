using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Groups.Database;
using Roblox.ServiceDiscovery;
using Roblox.Users.Client;

namespace Roblox.Groups.Controllers;

/// <summary>
/// groups.roblox.com v1, 2021 shapes. Every action checks the caller's role permissions (GroupPerms), owner can do all.
/// </summary>
[ApiController]
public class GroupsController : ControllerBase
{
	private const int NameMax = 50, DescriptionMax = 1000, ShoutMax = 255, PostMax = 500, RoleNameMax = 100, RoleLimit = 40;
	private const long GroupCost = 100, RoleCost = 25;
	private const int IconMaxMb = 20;
	private const int GroupLimit = 100;

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly UsersClient _users;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public GroupsController(AppDbContext db, AuthClient auth, UsersClient users, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config,
		Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_filter = filter;
		_db = db;
		_auth = auth;
		_users = users;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static IActionResult Err(int status, int code, string message) => new ObjectResult(
		new { errors = new[] { new { code, message } } }) { StatusCode = status };
	private static IActionResult Denied() => Err(401, 0, "Authorization has been denied for this request.");

	private static IActionResult FilterDown() => Err(503, 0, Roblox.TextFilter.Client.TextFilterClient.Unavailable);

	// names are refused when the filter would hash them, everything else is saved filtered (the strict version, groups are public)
	private async Task<IActionResult?> NameCheckAsync(string name, long me)
	{
		var ok = await _filter.NameOkAsync(name, me);
		if (ok == null) return FilterDown();
		return ok.Value ? null : Err(400, 2, Roblox.TextFilter.Client.TextFilterClient.NotAppropriate);
	}
	private static IActionResult Missing(string what = "The group is invalid or does not exist.") => Err(400, 1, what);
	private static IActionResult NoPerm(string what = "You don't have permission to perform this action.") => Err(403, 4, what);

	private static string Stamp(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
	private static int Take(int? limit) => limit switch { 10 or 25 or 50 or 100 => limit.Value, _ => 10 };

	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;

	// UserModel
	private async Task<object> UserAsync(long userId)
	{
		string name = "Unknown", display = "Unknown";
		try
		{
			var u = await _users.GetByIdAsync(userId);
			if (u != null) { name = u.Name; display = string.IsNullOrEmpty(u.DisplayName) ? u.Name : u.DisplayName; }
		}
		catch { } // users unreachable
		return new { buildersClubMembershipType = "None", userId, username = name, displayName = display };
	}

	private async Task<object> RoleRowAsync(Database.Models.GroupRole r) => new
	{
		id = r.Id, name = r.Name, description = r.Description, rank = r.Rank,
		memberCount = r.Rank == 0 ? 0 : await _db.GroupMembers.CountAsync(x => x.RoleId == r.Id)
	};

	// GroupDetailResponse
	private async Task<object> GroupRowAsync(Database.Models.Group g) => new
	{
		id = g.Id,
		name = g.Name,
		description = g.Description,
		owner = g.OwnerId == 0 ? null : await UserAsync(g.OwnerId),
		shout = string.IsNullOrEmpty(g.Shout) || g.ShoutPosterId == 0 ? null : new
		{
			body = g.Shout,
			poster = await UserAsync(g.ShoutPosterId),
			created = Stamp(g.ShoutCreated ?? g.Updated),
			updated = Stamp(g.ShoutUpdated ?? g.Updated)
		},
		memberCount = await _db.GroupMembers.CountAsync(x => x.GroupId == g.Id),
		isBuildersClubOnly = false,
		publicEntryAllowed = !g.IsApprovalRequired,
		isLocked = g.IsLocked
	};

	// rank 0 role every group has, what non members get
	private async Task<Database.Models.GroupRole> GuestRoleAsync(long groupId)
	{
		var guest = await _db.GroupRoles.FirstOrDefaultAsync(x => x.GroupId == groupId && x.Rank == 0);
		if (guest != null) return guest;
		guest = new Database.Models.GroupRole { GroupId = groupId, Name = "Guest", Description = "A non-group member.", Rank = 0 };
		_db.GroupRoles.Add(guest);
		await _db.SaveChangesAsync();
		return guest;
	}

	private record Ctx(Database.Models.Group Group, Database.Models.GroupMember? Member, Database.Models.GroupRole Role, Dictionary<string, bool> Perms, bool Owner)
	{
		public bool Can(string p) => Perms.TryGetValue(p, out var v) && v;
		public int Rank => Owner ? 255 : Role.Rank;
	}

	private async Task<Ctx?> CtxAsync(long groupId, long? me)
	{
		var g = await _db.Groups.FindAsync(groupId);
		if (g == null) return null;
		var m = me == null ? null : await _db.GroupMembers.FirstOrDefaultAsync(x => x.GroupId == groupId && x.UserId == me.Value);
		var role = m == null ? null : await _db.GroupRoles.FindAsync(m.RoleId);
		role ??= await GuestRoleAsync(groupId);
		var owner = me != null && g.OwnerId == me.Value && m != null;
		return new Ctx(g, m, role, GroupPerms.For(role, owner), owner);
	}

	private async Task LogAsync(long groupId, long actorId, string action, long targetId, object? details = null)
	{
		_db.AuditLog.Add(new Database.Models.AuditEntry
		{
			GroupId = groupId, ActorId = actorId, ActionType = action, TargetId = targetId, Created = DateTime.UtcNow,
			DetailsJson = JsonSerializer.Serialize(details ?? new { })
		});
		await _db.SaveChangesAsync();
	}

	private async Task<JsonDocument?> CallAsync(string service, HttpMethod method, string path, object? body = null)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(60);
			using var req = new HttpRequestMessage(method, "http://" + ep.Host + ":" + ep.Port + path);
			req.Headers.Add("X-Internal-Key", _key);
			if (body != null) req.Content = JsonContent.Create(body);
			using var res = await client.SendAsync(req);
			if (!res.IsSuccessStatusCode) return null;
			return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		}
		catch { return null; }
	}

	private static bool IsImage(byte[] b)
	{
		if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return true;
		if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return true;
		return b.Length > 2 && b[0] == 0x42 && b[1] == 0x4D;
	}

	// stores the emblem as a group owned image asset
	private async Task<long?> StoreIconAsync(long groupId, string groupName, IFormFile file)
	{
		using var ms = new MemoryStream();
		await file.CopyToAsync(ms);
		using var doc = await CallAsync("assetdelivery", HttpMethod.Post, "/i1/assets", new
		{
			name = groupName, assetTypeId = 1, creatorId = groupId, creatorType = 2, contentBase64 = Convert.ToBase64String(ms.ToArray())
		});
		return doc?.RootElement.TryGetProperty("assetId", out var v) == true ? v.GetInt64() : null;
	}

	private async Task<IActionResult?> CheckIconAsync(IFormFile? file)
	{
		if (file == null || file.Length == 0) return Err(400, 12, "Missing group icon.");
		if (file.Length > IconMaxMb * 1024L * 1024L) return Err(400, 13, "The uploaded file is too large.");
		using var ms = new MemoryStream();
		await file.OpenReadStream().CopyToAsync(ms);
		return IsImage(ms.ToArray()) ? null : Err(400, 14, "Invalid file type for group icon.");
	}

	/// <summary>
	/// Gets group information.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}")]
	public async Task<IActionResult> Group(long groupId)
	{
		var g = await _db.Groups.FindAsync(groupId);
		if (g == null) return Missing();
		return Ok(await GroupRowAsync(g));
	}

	/// <summary>
	/// Gets a list of the roles in a group, guest included.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/roles")]
	public async Task<IActionResult> Roles(long groupId)
	{
		if (!await _db.Groups.AnyAsync(x => x.Id == groupId)) return Missing();
		await GuestRoleAsync(groupId);
		var rows = await _db.GroupRoles.Where(x => x.GroupId == groupId).OrderBy(x => x.Rank).ToListAsync();
		var data = new List<object>();
		foreach (var r in rows) data.Add(await RoleRowAsync(r));
		return Ok(new { groupId, roles = data });
	}

	/// <summary>
	/// Gets the members in a role.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/roles/{roleSetId}/users")]
	public async Task<IActionResult> RoleUsers(long groupId, long roleSetId, [FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
	{
		if (!await _db.GroupRoles.AnyAsync(x => x.Id == roleSetId && x.GroupId == groupId)) return Err(400, 2, "The roleset is invalid or does not exist.");
		var take = Take(limit);
		var desc = string.Equals(sortOrder, "Desc", StringComparison.OrdinalIgnoreCase);
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var q = _db.GroupMembers.Where(x => x.GroupId == groupId && x.RoleId == roleSetId);
		q = desc ? q.Where(x => after == 0 || x.Id < after).OrderByDescending(x => x.Id) : q.Where(x => x.Id > after).OrderBy(x => x.Id);
		var rows = await q.Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var data = new List<object>();
		foreach (var m in page) data.Add(await UserAsync(m.UserId));
		return Ok(new
		{
			previousPageCursor = after > 0 ? "-" + after : null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data
		});
	}

	/// <summary>
	/// Gets a list of users in a group.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/users")]
	public async Task<IActionResult> Users(long groupId, [FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
	{
		if (!await _db.Groups.AnyAsync(x => x.Id == groupId)) return Missing();
		var take = Take(limit);
		var desc = string.Equals(sortOrder, "Desc", StringComparison.OrdinalIgnoreCase);
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var q = _db.GroupMembers.Where(x => x.GroupId == groupId);
		q = desc ? q.Where(x => after == 0 || x.Id < after).OrderByDescending(x => x.Id) : q.Where(x => x.Id > after).OrderBy(x => x.Id);
		var rows = await q.Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var data = new List<object>();
		foreach (var m in page)
		{
			var role = await _db.GroupRoles.FindAsync(m.RoleId);
			data.Add(new { user = await UserAsync(m.UserId), role = role == null ? null : await RoleRowAsync(role) });
		}
		return Ok(new
		{
			previousPageCursor = after > 0 ? "-" + after : null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data
		});
	}

	/// <summary>
	/// Joins a group (or sends a join request when approval is required).
	/// </summary>
	[HttpPost("/v1/groups/{groupId}/users")]
	public async Task<IActionResult> Join(long groupId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var g = await _db.Groups.FindAsync(groupId);
		if (g == null) return Missing();
		if (g.IsLocked) return Err(403, 18, "The group is locked.");
		if (await _db.GroupMembers.AnyAsync(x => x.GroupId == groupId && x.UserId == me.Value))
			return Err(409, 7, "You are already a member of this group.");
		if (await _db.GroupMembers.CountAsync(x => x.UserId == me.Value) >= GroupLimit)
			return Err(403, 6, "You are already in the maximum number of groups.");
		if (g.IsApprovalRequired)
		{
			if (!await _db.JoinRequests.AnyAsync(x => x.GroupId == groupId && x.UserId == me.Value))
			{
				_db.JoinRequests.Add(new Database.Models.JoinRequest { GroupId = groupId, UserId = me.Value, Created = DateTime.UtcNow });
				await _db.SaveChangesAsync();
			}
			return Ok(new { });
		}
		var role = await _db.GroupRoles.Where(x => x.GroupId == groupId && x.Rank > 0).OrderBy(x => x.Rank).FirstOrDefaultAsync();
		if (role == null) return Missing();
		_db.GroupMembers.Add(new Database.Models.GroupMember { GroupId = groupId, UserId = me.Value, RoleId = role.Id, Created = DateTime.UtcNow });
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Removes a user from a group (leave, or kick with RemoveMembers on a lower rank).
	/// </summary>
	[HttpDelete("/v1/groups/{groupId}/users/{userId}")]
	public async Task<IActionResult> RemoveUser(long groupId, long userId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		var target = await _db.GroupMembers.FirstOrDefaultAsync(x => x.GroupId == groupId && x.UserId == userId);
		if (target == null) return Err(400, 3, "The user is invalid or does not exist.");
		if (me.Value != userId)
		{
			var trole = await _db.GroupRoles.FindAsync(target.RoleId);
			if (!ctx.Can("RemoveMembers") || (trole?.Rank ?? 0) >= ctx.Rank) return NoPerm();
		}
		_db.GroupMembers.Remove(target);
		// owner leaving leaves the group ownerless, anyone can claim it then
		if (ctx.Group.OwnerId == userId) ctx.Group.OwnerId = 0;
		await _db.SaveChangesAsync();
		if (me.Value != userId) await LogAsync(groupId, me.Value, "RemoveMember", userId);
		return Ok(new { });
	}

	public class RoleChange { public long roleId { get; set; } }

	/// <summary>
	/// Updates a user's role (ChangeRank, both ranks below yours).
	/// </summary>
	[HttpPatch("/v1/groups/{groupId}/users/{userId}")]
	public async Task<IActionResult> SetRole(long groupId, long userId, [FromBody] RoleChange body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Can("ChangeRank")) return NoPerm();
		var m = await _db.GroupMembers.FirstOrDefaultAsync(x => x.GroupId == groupId && x.UserId == userId);
		if (m == null) return Err(400, 3, "The user is invalid or does not exist.");
		if (userId == me.Value) return Err(403, 3, "You cannot change your own role.");
		var cur = await _db.GroupRoles.FindAsync(m.RoleId);
		var role = await _db.GroupRoles.FirstOrDefaultAsync(x => x.Id == body.roleId && x.GroupId == groupId);
		if (role == null || role.Rank == 0) return Err(400, 2, "The roleset is invalid or does not exist.");
		if ((cur?.Rank ?? 0) >= ctx.Rank || role.Rank >= ctx.Rank) return NoPerm();
		m.RoleId = role.Id;
		await _db.SaveChangesAsync();
		await LogAsync(groupId, me.Value, "ChangeRank", userId, new { OldRoleSetName = cur?.Name, NewRoleSetName = role.Name });
		return Ok(new { });
	}

	/// <summary>
	/// Gets group membership information in the context of the authenticated user (guest when logged out).
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/membership")]
	public async Task<IActionResult> Membership(long groupId)
	{
		var me = await MeAsync();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		var p = ctx.Perms;
		var canConfigure = ctx.Member != null && (ctx.Owner || new[]
		{
			"ChangeRank", "InviteMembers", "RemoveMembers", "ManageRelationships", "ViewAuditLogs", "SpendGroupFunds", "ManageClan", "AdvertiseGroup"
		}.Any(ctx.Can));
		return Ok(new
		{
			groupId,
			isPrimary = ctx.Member?.IsPrimary ?? false,
			isPendingJoin = me != null && await _db.JoinRequests.AnyAsync(x => x.GroupId == groupId && x.UserId == me.Value),
			userRole = new { user = me == null ? null : await UserAsync(me.Value), role = await RoleRowAsync(ctx.Role) },
			permissions = GroupPerms.Model(p),
			areGroupGamesVisible = ctx.Group.AreGroupGamesVisible,
			areGroupFundsVisible = ctx.Group.AreGroupFundsVisible,
			areEnemiesAllowed = ctx.Group.AreEnemiesAllowed,
			canConfigure
		});
	}

	private async Task<object> RequestRowAsync(Database.Models.JoinRequest r) => new
	{
		requester = await UserAsync(r.UserId),
		created = Stamp(r.Created)
	};

	/// <summary>
	/// Gets a page of group join requests (InviteMembers).
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/join-requests")]
	public async Task<IActionResult> JoinRequests(long groupId, [FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Can("InviteMembers")) return NoPerm();
		var take = Take(limit);
		var desc = string.Equals(sortOrder, "Desc", StringComparison.OrdinalIgnoreCase);
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var q = _db.JoinRequests.Where(x => x.GroupId == groupId);
		q = desc ? q.Where(x => after == 0 || x.Id < after).OrderByDescending(x => x.Id) : q.Where(x => x.Id > after).OrderBy(x => x.Id);
		var rows = await q.Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var data = new List<object>();
		foreach (var r in page) data.Add(await RequestRowAsync(r));
		return Ok(new
		{
			previousPageCursor = after > 0 ? "-" + after : null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data
		});
	}

	/// <summary>
	/// Gets a group join request by user id.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/join-requests/users/{userId}")]
	public async Task<IActionResult> JoinRequest(long groupId, long userId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Can("InviteMembers") && me.Value != userId) return NoPerm();
		var r = await _db.JoinRequests.FirstOrDefaultAsync(x => x.GroupId == groupId && x.UserId == userId);
		return r == null ? Ok((object?)null) : Ok(await RequestRowAsync(r));
	}

	public class UserIdsBody { public long[]? UserIds { get; set; } }

	/// <summary>
	/// Batch accepts group join requests.
	/// </summary>
	[HttpPost("/v1/groups/{groupId}/join-requests")]
	public async Task<IActionResult> AcceptRequests(long groupId, [FromBody] UserIdsBody body)
	{
		foreach (var u in body.UserIds ?? Array.Empty<long>())
		{
			var r = await HandleRequest(groupId, u, true);
			if (r is ObjectResult o && o.StatusCode is 401 or 403) return r;
		}
		return Ok(new { });
	}

	/// <summary>
	/// Batch declines group join requests.
	/// </summary>
	[HttpDelete("/v1/groups/{groupId}/join-requests")]
	public async Task<IActionResult> DeclineRequests(long groupId, [FromBody] UserIdsBody body)
	{
		foreach (var u in body.UserIds ?? Array.Empty<long>())
		{
			var r = await HandleRequest(groupId, u, false);
			if (r is ObjectResult o && o.StatusCode is 401 or 403) return r;
		}
		return Ok(new { });
	}

	/// <summary>
	/// Accepts a group join request.
	/// </summary>
	[HttpPost("/v1/groups/{groupId}/join-requests/users/{userId}")]
	public Task<IActionResult> AcceptRequest(long groupId, long userId) => HandleRequest(groupId, userId, true);

	/// <summary>
	/// Declines a group join request (the requester may cancel their own).
	/// </summary>
	[HttpDelete("/v1/groups/{groupId}/join-requests/users/{userId}")]
	public Task<IActionResult> DeclineRequest(long groupId, long userId) => HandleRequest(groupId, userId, false);

	private async Task<IActionResult> HandleRequest(long groupId, long userId, bool accept)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		var own = !accept && me.Value == userId; // cancel request
		if (!own && !ctx.Can("InviteMembers")) return NoPerm();
		var req = await _db.JoinRequests.FirstOrDefaultAsync(x => x.GroupId == groupId && x.UserId == userId);
		if (req == null) return Err(400, 3, "The group join request is invalid.");
		_db.JoinRequests.Remove(req);
		if (accept)
		{
			var role = await _db.GroupRoles.Where(x => x.GroupId == groupId && x.Rank > 0).OrderBy(x => x.Rank).FirstOrDefaultAsync();
			if (role != null && !await _db.GroupMembers.AnyAsync(x => x.GroupId == groupId && x.UserId == userId))
				_db.GroupMembers.Add(new Database.Models.GroupMember { GroupId = groupId, UserId = userId, RoleId = role.Id, Created = DateTime.UtcNow });
		}
		await _db.SaveChangesAsync();
		if (!own) await LogAsync(groupId, me.Value, accept ? "AcceptJoinRequest" : "DeclineJoinRequest", userId);
		if (accept)
		{
			// "Your request to join X has been accepted." in the requester's notification stream
			using var _ = await CallAsync("notifications", HttpMethod.Post, "/i1/notifications", new
			{
				userId, sourceType = "GroupJoinRequestAccepted", refId = groupId,
				metadata = new { AccepterGroupId = groupId, AccepterGroupName = ctx.Group.Name }
			});
		}
		return Ok(new { });
	}

	/// <summary>
	/// Gets the group's settings.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/settings")]
	public async Task<IActionResult> Settings(long groupId)
	{
		var g = await _db.Groups.FindAsync(groupId);
		if (g == null) return Missing();
		return Ok(new
		{
			isApprovalRequired = g.IsApprovalRequired,
			isBuildersClubRequired = false,
			areEnemiesAllowed = g.AreEnemiesAllowed,
			areGroupFundsVisible = g.AreGroupFundsVisible,
			areGroupGamesVisible = g.AreGroupGamesVisible,
			isGroupNameChangeEnabled = true
		});
	}

	public class SettingsBody
	{
		public bool? isApprovalRequired { get; set; }
		public bool? areEnemiesAllowed { get; set; }
		public bool? areGroupFundsVisible { get; set; }
		public bool? areGroupGamesVisible { get; set; }
	}

	/// <summary>
	/// Updates the group's settings. Owner only.
	/// </summary>
	[HttpPatch("/v1/groups/{groupId}/settings")]
	public async Task<IActionResult> UpdateSettings(long groupId, [FromBody] SettingsBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Owner) return NoPerm();
		var g = ctx.Group;
		if (body.isApprovalRequired != null) g.IsApprovalRequired = body.isApprovalRequired.Value;
		if (body.areEnemiesAllowed != null) g.AreEnemiesAllowed = body.areEnemiesAllowed.Value;
		if (body.areGroupFundsVisible != null) g.AreGroupFundsVisible = body.areGroupFundsVisible.Value;
		if (body.areGroupGamesVisible != null) g.AreGroupGamesVisible = body.areGroupGamesVisible.Value;
		g.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	public class NameBody { public string? name { get; set; } }

	/// <summary>
	/// Updates the group's name. Owner only.
	/// </summary>
	[HttpPatch("/v1/groups/{groupId}/name")]
	public async Task<IActionResult> Rename(long groupId, [FromBody] NameBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Owner) return NoPerm();
		var name = (body.name ?? "").Trim();
		if (name.Length == 0 || name.Length > NameMax) return Err(400, 2, "The name is invalid.");
		if (await NameCheckAsync(name, me.Value) is { } badName) return badName;
		if (await _db.Groups.AnyAsync(x => x.Name == name && x.Id != groupId)) return Err(400, 3, "The name has been taken.");
		_db.NameHistory.Add(new Database.Models.NameHistory { GroupId = groupId, Name = ctx.Group.Name, Created = DateTime.UtcNow });
		ctx.Group.Name = name;
		ctx.Group.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		await LogAsync(groupId, me.Value, "Rename", 0, new { NewName = name });
		return Ok(new { newName = name });
	}

	public class DescBody { public string? description { get; set; } }

	/// <summary>
	/// Updates the group's description. Owner only.
	/// </summary>
	[HttpPatch("/v1/groups/{groupId}/description")]
	public async Task<IActionResult> SetDescription(long groupId, [FromBody] DescBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Owner) return NoPerm();
		var d = body.description ?? "";
		if (d.Length > DescriptionMax) return Err(400, 29, "Your group description was too long.");
		var filtered = await _filter.PublicAsync(d, me.Value);
		if (filtered == null) return FilterDown();
		d = filtered;
		ctx.Group.Description = d;
		ctx.Group.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		await LogAsync(groupId, me.Value, "ChangeDescription", 0, new { NewDescription = d });
		return Ok(new { newDescription = d });
	}

	public class ShoutBody { public string? message { get; set; } }

	/// <summary>
	/// Sets group status (the shout). PostToStatus.
	/// </summary>
	[HttpPatch("/v1/groups/{groupId}/status")]
	public async Task<IActionResult> Shout(long groupId, [FromBody] ShoutBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (ctx.Member == null || !ctx.Can("PostToStatus")) return NoPerm();
		var msg = (body.message ?? "").Trim();
		if (msg.Length > ShoutMax) return Err(400, 7, "The status is too long.");
		var filtered = await _filter.PublicAsync(msg, me.Value);
		if (filtered == null) return FilterDown();
		msg = filtered;
		var g = ctx.Group;
		var now = DateTime.UtcNow;
		g.Shout = msg;
		g.ShoutPosterId = me.Value;
		g.ShoutCreated ??= now;
		g.ShoutUpdated = now;
		g.Updated = now;
		await _db.SaveChangesAsync();
		await LogAsync(groupId, me.Value, "PostStatus", 0, new { Text = msg });
		var row = await GroupRowAsync(g);
		return Ok(row.GetType().GetProperty("shout")!.GetValue(row));
	}

	/// <summary>
	/// Gets the group's name history.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/name-history")]
	public async Task<IActionResult> NameHistory(long groupId, [FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
	{
		if (!await _db.Groups.AnyAsync(x => x.Id == groupId)) return Missing();
		var take = Take(limit);
		var rows = await _db.NameHistory.Where(x => x.GroupId == groupId).OrderByDescending(x => x.Id).Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		return Ok(new
		{
			previousPageCursor = (string?)null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data = page.Select(x => new { name = x.Name, created = Stamp(x.Created) }).ToList()
		});
	}

	// stored fields plus the target user's name for user actions
	private async Task<Dictionary<string, object?>> DescriptionAsync(Database.Models.AuditEntry x)
	{
		var d = new Dictionary<string, object?>();
		try
		{
			using var doc = JsonDocument.Parse(string.IsNullOrEmpty(x.DetailsJson) ? "{}" : x.DetailsJson);
			foreach (var p in doc.RootElement.EnumerateObject()) d[p.Name] = p.Value.Clone();
		}
		catch { }
		if (x.TargetId > 0 && !x.ActionType.Contains("Ally") && !x.ActionType.Contains("Enemy") && !x.ActionType.StartsWith("UpdateRoleset"))
		{
			d["TargetId"] = x.TargetId;
			d["TargetName"] = ((dynamic)await UserAsync(x.TargetId)).username;
		}
		return d;
	}

	/// <summary>
	/// Gets the group's audit log. ViewAuditLogs.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/audit-log")]
	public async Task<IActionResult> Audit(long groupId, [FromQuery] string? actionType, [FromQuery] long? userId,
		[FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (ctx.Member == null || !ctx.Can("ViewAuditLogs")) return NoPerm();
		var take = Take(limit);
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var q = _db.AuditLog.Where(x => x.GroupId == groupId && (after == 0 || x.Id < after));
		if (!string.IsNullOrEmpty(actionType) && actionType != "All") q = q.Where(x => x.ActionType == actionType);
		if (userId != null) q = q.Where(x => x.ActorId == userId.Value);
		var rows = await q.OrderByDescending(x => x.Id).Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var data = new List<object>();
		foreach (var x in page)
		{
			var am = await _db.GroupMembers.FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == x.ActorId);
			var ar = am == null ? null : await _db.GroupRoles.FindAsync(am.RoleId);
			data.Add(new
			{
				actor = new { user = await UserAsync(x.ActorId), role = ar == null ? null : await RoleRowAsync(ar) },
				actionType = x.ActionType,
				description = await DescriptionAsync(x),
				created = Stamp(x.Created)
			});
		}
		return Ok(new
		{
			previousPageCursor = after > 0 ? "-" + after : null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data
		});
	}

	/// <summary>
	/// Gets a list of group wall posts. ViewWall.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/wall/posts")]
	[HttpGet("/v2/groups/{groupId}/wall/posts")]
	public async Task<IActionResult> Wall(long groupId, [FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
	{
		var ctx = await CtxAsync(groupId, await MeAsync());
		if (ctx == null) return Missing();
		if (!ctx.Can("ViewWall")) return NoPerm("You do not have permission to access this group wall.");
		var take = Take(limit);
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var rows = await _db.WallPosts.Where(x => x.GroupId == groupId && (after == 0 || x.Id < after))
			.OrderByDescending(x => x.Id).Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var data = new List<object>();
		foreach (var p in page)
		{
			var pm = await _db.GroupMembers.FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == p.UserId);
			var pr = pm == null ? null : await _db.GroupRoles.FindAsync(pm.RoleId);
			data.Add(new
			{
				id = p.Id,
				poster = new { user = await UserAsync(p.UserId), role = pr == null ? null : await RoleRowAsync(pr) },
				body = p.Body,
				created = Stamp(p.Created),
				updated = Stamp(p.Created)
			});
		}
		return Ok(new
		{
			previousPageCursor = after > 0 ? "-" + after : null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data
		});
	}

	public class WallBody { public string? body { get; set; } }

	/// <summary>
	/// Creates a post on a group wall. PostToWall.
	/// </summary>
	[HttpPost("/v1/groups/{groupId}/wall/posts")]
	[HttpPost("/v2/groups/{groupId}/wall/posts")]
	public async Task<IActionResult> PostWall(long groupId, [FromBody] WallBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (ctx.Member == null || !ctx.Can("PostToWall")) return NoPerm("You do not have permission to access this group wall.");
		var text = (body.body ?? "").Trim();
		if (text.Length == 0) return Err(400, 2, "Missing post body.");
		if (text.Length > PostMax) return Err(400, 2, "Post body is too long.");
		var filtered = await _filter.PublicAsync(text, me.Value);
		if (filtered == null) return FilterDown();
		text = filtered;
		var p = new Database.Models.WallPost { GroupId = groupId, UserId = me.Value, Body = text, Created = DateTime.UtcNow };
		_db.WallPosts.Add(p);
		await _db.SaveChangesAsync();
		return Ok(new
		{
			id = p.Id,
			poster = new { user = await UserAsync(me.Value), role = await RoleRowAsync(ctx.Role) },
			body = p.Body,
			created = Stamp(p.Created),
			updated = Stamp(p.Created)
		});
	}

	/// <summary>
	/// Deletes a group wall post (own post, or DeleteFromWall on a lower rank).
	/// </summary>
	[HttpDelete("/v1/groups/{groupId}/wall/posts/{postId}")]
	public async Task<IActionResult> DeleteWall(long groupId, long postId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		var p = await _db.WallPosts.FirstOrDefaultAsync(x => x.Id == postId && x.GroupId == groupId);
		if (p == null) return Err(400, 2, "The group wall post is invalid or does not exist.");
		if (p.UserId != me.Value)
		{
			var pm = await _db.GroupMembers.FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == p.UserId);
			var pr = pm == null ? 0 : (await _db.GroupRoles.FindAsync(pm.RoleId))?.Rank ?? 0;
			if (ctx.Member == null || !ctx.Can("DeleteFromWall") || pr >= ctx.Rank) return NoPerm();
		}
		_db.WallPosts.Remove(p);
		await _db.SaveChangesAsync();
		if (p.UserId != me.Value) await LogAsync(groupId, me.Value, "DeletePost", p.UserId, new { PostDesc = p.Body });
		return Ok(new { });
	}

	/// <summary>
	/// Deletes all group wall posts made by a specific user. DeleteFromWall.
	/// </summary>
	[HttpDelete("/v1/groups/{groupId}/wall/users/{userId}/posts")]
	public async Task<IActionResult> DeleteUserPosts(long groupId, long userId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		var pm = await _db.GroupMembers.FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == userId);
		var pr = pm == null ? 0 : (await _db.GroupRoles.FindAsync(pm.RoleId))?.Rank ?? 0;
		if (ctx.Member == null || !ctx.Can("DeleteFromWall") || pr >= ctx.Rank) return NoPerm();
		_db.WallPosts.RemoveRange(_db.WallPosts.Where(x => x.GroupId == groupId && x.UserId == userId));
		await _db.SaveChangesAsync();
		await LogAsync(groupId, me.Value, "DeletePost", userId, new { PostDesc = "*" });
		return Ok(new { });
	}

	/// <summary>
	/// Search for groups by keyword.
	/// </summary>
	[HttpGet("/v1/groups/search")]
	public async Task<IActionResult> Search([FromQuery] string? keyword, [FromQuery] bool? prioritizeExactMatch, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		var take = Take(limit);
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var q = _db.Groups.Where(x => x.IsPublic && !x.IsLocked);
		if (!string.IsNullOrWhiteSpace(keyword)) q = q.Where(x => x.Name.Contains(keyword));
		var rows = await q.Where(x => after == 0 || x.Id < after).OrderByDescending(x => x.Id).Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var data = new List<object>();
		foreach (var g in page)
		{
			data.Add(new
			{
				id = g.Id, name = g.Name, description = g.Description,
				memberCount = await _db.GroupMembers.CountAsync(x => x.GroupId == g.Id),
				publicEntryAllowed = !g.IsApprovalRequired, created = Stamp(g.Created), updated = Stamp(g.Updated)
			});
		}
		return Ok(new
		{
			keyword,
			previousPageCursor = (string?)null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data
		});
	}

	/// <summary>
	/// Looks up groups by a name. Exact match.
	/// </summary>
	[HttpGet("/v1/groups/search/lookup")]
	public async Task<IActionResult> Lookup([FromQuery] string? groupName)
	{
		if (string.IsNullOrWhiteSpace(groupName)) return Err(400, 1, "Name is missing or has invalid characters.");
		var g = await _db.Groups.FirstOrDefaultAsync(x => x.Name == groupName);
		if (g == null) return Ok(new { data = Array.Empty<object>() });
		return Ok(new { data = new[] { new { id = g.Id, name = g.Name, memberCount = await _db.GroupMembers.CountAsync(x => x.GroupId == g.Id) } } });
	}

	/// <summary>
	/// Gets a list of all group roles for groups the specified user is in.
	/// </summary>
	[HttpGet("/v1/users/{userId}/groups/roles")]
	[HttpGet("/v2/users/{userId}/groups/roles")]
	public async Task<IActionResult> UserGroups(long userId)
	{
		var rows = await _db.GroupMembers.Where(x => x.UserId == userId).OrderBy(x => x.Id).ToListAsync();
		var data = new List<object>();
		foreach (var m in rows)
		{
			var g = await _db.Groups.FindAsync(m.GroupId);
			var role = await _db.GroupRoles.FindAsync(m.RoleId);
			if (g == null || role == null) continue;
			data.Add(new { group = await GroupRowAsync(g), role = await RoleRowAsync(role), isPrimaryGroup = m.IsPrimary });
		}
		// game servers and clients (never the website, browsers send Origin) see staff in roblox's admin group,
		// which is what the 2021 player list checks for the admin icon
		if (string.IsNullOrEmpty(Request.Headers.Origin) && await IsStaffAsync(userId))
			data.Add(new
			{
				group = new
				{
					id = AdminGroupId, name = "Admins", description = "", owner = (object?)null, shout = (object?)null,
					memberCount = 0, isBuildersClubOnly = false, publicEntryAllowed = false, isLocked = false, hasVerifiedBadge = true
				},
				role = new { id = AdminGroupId, name = "Admin", description = "", rank = 255, memberCount = 0 },
				isPrimaryGroup = false
			});
		return Ok(new { data });
	}

	private const long AdminGroupId = 1200769;
	private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (bool staff, DateTime at)> StaffCache = new();

	private async Task<bool> IsStaffAsync(long userId)
	{
		if (StaffCache.TryGetValue(userId, out var hit) && DateTime.UtcNow - hit.at < TimeSpan.FromMinutes(1)) return hit.staff;
		using var doc = await CallAsync("admin", HttpMethod.Get, "/i1/staff/" + userId);
		var staff = doc != null && doc.RootElement.TryGetProperty("staff", out var v) && v.ValueKind == JsonValueKind.True;
		StaffCache[userId] = (staff, DateTime.UtcNow);
		return staff;
	}

	/// <summary>
	/// Gets a user's primary group.
	/// </summary>
	[HttpGet("/v1/users/{userId}/groups/primary/role")]
	public async Task<IActionResult> PrimaryRole(long userId)
	{
		var m = await _db.GroupMembers.FirstOrDefaultAsync(x => x.UserId == userId && x.IsPrimary);
		if (m == null) return Ok((object?)null);
		var g = await _db.Groups.FindAsync(m.GroupId);
		var role = await _db.GroupRoles.FindAsync(m.RoleId);
		if (g == null || role == null) return Ok((object?)null);
		return Ok(new { group = await GroupRowAsync(g), role = await RoleRowAsync(role) });
	}

	public class PrimaryBody { public long groupId { get; set; } }

	/// <summary>
	/// Sets the authenticated user's primary group.
	/// </summary>
	[HttpPost("/v1/user/groups/primary")]
	public async Task<IActionResult> SetPrimary([FromBody] PrimaryBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var rows = await _db.GroupMembers.Where(x => x.UserId == me.Value).ToListAsync();
		if (!rows.Any(x => x.GroupId == body.groupId)) return Err(403, 4, "You aren't a member of the group specified.");
		foreach (var m in rows) m.IsPrimary = m.GroupId == body.groupId;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Removes the authenticated user's primary group.
	/// </summary>
	[HttpDelete("/v1/user/groups/primary")]
	public async Task<IActionResult> ClearPrimary()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		foreach (var m in await _db.GroupMembers.Where(x => x.UserId == me.Value).ToListAsync()) m.IsPrimary = false;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Gets groups that the authenticated user has requested to join.
	/// </summary>
	[HttpGet("/v1/user/groups/pending")]
	public async Task<IActionResult> Pending()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var data = new List<object>();
		foreach (var r in await _db.JoinRequests.Where(x => x.UserId == me.Value).ToListAsync())
		{
			var g = await _db.Groups.FindAsync(r.GroupId);
			if (g != null) data.Add(await GroupRowAsync(g));
		}
		return Ok(new { data });
	}

	/// <summary>
	/// Gets a list of groups the specified user's friends are in. Not tracked.
	/// </summary>
	[HttpGet("/v1/users/{userId}/friends/groups/roles")]
	public IActionResult FriendsGroups(long userId) => Ok(new { data = Array.Empty<object>() });

	/// <summary>
	/// Creates a new group (multipart: name, description, publicGroup, files = icon). Costs 100 Robux.
	/// </summary>
	[HttpPost("/v1/groups/create")]
	[RequestSizeLimit(IconMaxMb * 1024L * 1024L + 1024 * 1024)]
	public async Task<IActionResult> Create([FromForm] string? name, [FromForm] string? description, [FromForm] bool? publicGroup,
		[FromForm] bool? buildersClubMembersOnly, [FromForm] IFormFile? files)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		name = (name ?? "").Trim();
		description ??= "";
		if (name.Length == 0 || name.Length > NameMax) return Err(400, 2, "The name is invalid.");
		if (description.Length > DescriptionMax) return Err(400, 29, "Your group description was too long.");
		if (await NameCheckAsync(name, me.Value) is { } badName) return badName;
		var filtered = await _filter.PublicAsync(description, me.Value);
		if (filtered == null) return FilterDown();
		description = filtered;
		if (await _db.Groups.AnyAsync(x => x.Name == name)) return Err(400, 3, "The name has been taken.");
		if (await _db.GroupMembers.CountAsync(x => x.UserId == me.Value) >= GroupLimit)
			return Err(403, 6, "You are already in the maximum number of groups.");
		var bad = await CheckIconAsync(files);
		if (bad != null) return bad;

		// pay first, nothing is made if this fails
		using (var paid = await CallAsync("economy", HttpMethod.Post, "/i1/balances/" + me.Value + "/deduct",
			new { amount = GroupCost, itemName = name, itemType = "Group" }))
			if (paid == null) return Err(403, 8, "Insufficient Rophux funds.");

		var now = DateTime.UtcNow;
		var g = new Database.Models.Group
		{
			Name = name, Description = description, OwnerId = me.Value,
			IsPublic = true, IsApprovalRequired = publicGroup == false, Created = now, Updated = now
		};
		_db.Groups.Add(g);
		await _db.SaveChangesAsync();
		var owner = new Database.Models.GroupRole { GroupId = g.Id, Name = "Owner", Description = "", Rank = 255 };
		_db.GroupRoles.AddRange(
			new Database.Models.GroupRole { GroupId = g.Id, Name = "Guest", Description = "A non-group member.", Rank = 0 },
			new Database.Models.GroupRole { GroupId = g.Id, Name = "Member", Description = "A regular group member.", Rank = 1 },
			new Database.Models.GroupRole { GroupId = g.Id, Name = "Admin", Description = "A group administrator.", Rank = 254 },
			owner);
		await _db.SaveChangesAsync();
		_db.GroupMembers.Add(new Database.Models.GroupMember { GroupId = g.Id, UserId = me.Value, RoleId = owner.Id, Created = now });
		_db.NameHistory.Add(new Database.Models.NameHistory { GroupId = g.Id, Name = g.Name, Created = now });
		await _db.SaveChangesAsync();
		var icon = await StoreIconAsync(g.Id, g.Name, files!);
		if (icon != null) { g.EmblemId = icon.Value; await _db.SaveChangesAsync(); }
		return Ok(await GroupRowAsync(g));
	}

	/// <summary>
	/// Updates the group icon (multipart, files). Owner only.
	/// </summary>
	[HttpPatch("/v1/groups/icon")]
	[RequestSizeLimit(IconMaxMb * 1024L * 1024L + 1024 * 1024)]
	public async Task<IActionResult> SetIcon([FromQuery] long groupId, [FromForm] IFormFile? files)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Owner) return NoPerm();
		var bad = await CheckIconAsync(files);
		if (bad != null) return bad;
		var icon = await StoreIconAsync(groupId, ctx.Group.Name, files!);
		if (icon == null) return Err(503, 0, "Upload failed, please try again.");
		ctx.Group.EmblemId = icon.Value;
		ctx.Group.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	public class OwnerBody { public long userId { get; set; } public long newOwner { get; set; } }

	/// <summary>
	/// Changes the group owner to another user in the group. Owner only.
	/// </summary>
	[HttpPost("/v1/groups/{groupId}/change-owner")]
	public async Task<IActionResult> ChangeOwner(long groupId, [FromBody] OwnerBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Owner) return NoPerm();
		var target = body.userId > 0 ? body.userId : body.newOwner;
		var tm = await _db.GroupMembers.FirstOrDefaultAsync(x => x.GroupId == groupId && x.UserId == target);
		if (tm == null || target == me.Value) return Err(400, 3, "The user is invalid or does not exist.");
		var ownerRole = await _db.GroupRoles.FirstOrDefaultAsync(x => x.GroupId == groupId && x.Rank == 255);
		var next = await _db.GroupRoles.Where(x => x.GroupId == groupId && x.Rank > 0 && x.Rank < 255).OrderByDescending(x => x.Rank).FirstOrDefaultAsync();
		if (ownerRole != null) tm.RoleId = ownerRole.Id;
		if (next != null && ctx.Member != null) ctx.Member.RoleId = next.Id; // old owner steps down to the top role
		ctx.Group.OwnerId = target;
		ctx.Group.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		await LogAsync(groupId, me.Value, "ChangeOwner", target);
		return Ok(new { });
	}

	/// <summary>
	/// Claims ownership of an ownerless group. Members only.
	/// </summary>
	[HttpPost("/v1/groups/{groupId}/claim-ownership")]
	public async Task<IActionResult> Claim(long groupId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (ctx.Group.OwnerId != 0) return Err(403, 11, "The group already has an owner.");
		if (ctx.Member == null) return Err(403, 15, "You are not a member of this group.");
		var ownerRole = await _db.GroupRoles.FirstOrDefaultAsync(x => x.GroupId == groupId && x.Rank == 255);
		if (ownerRole != null) ctx.Member.RoleId = ownerRole.Id;
		ctx.Group.OwnerId = me.Value;
		ctx.Group.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		await LogAsync(groupId, me.Value, "Claim", 0);
		return Ok(new { });
	}

	private static string RelType(string t) => t.StartsWith("enem", StringComparison.OrdinalIgnoreCase) ? "enemy" : "ally";

	/// <summary>
	/// Gets a group's allies or enemies.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/relationships/{groupRelationshipType}")]
	public async Task<IActionResult> Relationships(long groupId, string groupRelationshipType, [FromQuery] int startRowIndex = 0, [FromQuery] int maxRows = 50)
	{
		var g = await _db.Groups.FindAsync(groupId);
		if (g == null) return Missing();
		var type = RelType(groupRelationshipType);
		if (type == "enemy" && !g.AreEnemiesAllowed) return Ok(new { groupId, relationshipType = "Enemies", totalGroupCount = 0, relatedGroups = Array.Empty<object>(), nextRowIndex = 0 });
		var rows = await _db.Relationships.Where(x => (x.GroupId == groupId || x.RelatedGroupId == groupId) && x.Type == type && x.Status == "active").ToListAsync();
		var ids = rows.Select(r => r.GroupId == groupId ? r.RelatedGroupId : r.GroupId).Distinct().ToList();
		var data = new List<object>();
		foreach (var id in ids.Skip(Math.Max(0, startRowIndex)).Take(Math.Clamp(maxRows, 1, 100)))
		{
			var rg = await _db.Groups.FindAsync(id);
			if (rg != null) data.Add(await GroupRowAsync(rg));
		}
		return Ok(new
		{
			groupId,
			relationshipType = type == "enemy" ? "Enemies" : "Allies",
			totalGroupCount = ids.Count,
			relatedGroups = data,
			nextRowIndex = startRowIndex + data.Count
		});
	}

	/// <summary>
	/// Gets incoming relationship requests. ManageRelationships.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/relationships/{groupRelationshipType}/requests")]
	public async Task<IActionResult> RelationshipRequests(long groupId, string groupRelationshipType)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (ctx.Member == null || !ctx.Can("ManageRelationships")) return NoPerm();
		var type = RelType(groupRelationshipType);
		var rows = await _db.Relationships.Where(x => x.RelatedGroupId == groupId && x.Type == type && x.Status == "pending").ToListAsync();
		var data = new List<object>();
		foreach (var r in rows)
		{
			var rg = await _db.Groups.FindAsync(r.GroupId);
			if (rg != null) data.Add(await GroupRowAsync(rg));
		}
		return Ok(new { groupId, relationshipType = type == "enemy" ? "Enemies" : "Allies", totalGroupCount = data.Count, relatedGroups = data, nextRowIndex = data.Count });
	}

	/// <summary>
	/// Sends an ally request (or declares an enemy, which is instant). ManageRelationships.
	/// </summary>
	[HttpPost("/v1/groups/{groupId}/relationships/{groupRelationshipType}/{relatedGroupId}")]
	public async Task<IActionResult> RequestRelationship(long groupId, string groupRelationshipType, long relatedGroupId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (ctx.Member == null || !ctx.Can("ManageRelationships")) return NoPerm();
		var other = await _db.Groups.FindAsync(relatedGroupId);
		if (other == null || relatedGroupId == groupId) return Err(400, 3, "Target group is invalid or does not exist.");
		var type = RelType(groupRelationshipType);
		if (type == "enemy" && (!ctx.Group.AreEnemiesAllowed || !other.AreEnemiesAllowed)) return Err(400, 7, "Enemy declarations are not allowed.");
		var exists = await _db.Relationships.AnyAsync(x => x.Type == type &&
			((x.GroupId == groupId && x.RelatedGroupId == relatedGroupId) || (x.GroupId == relatedGroupId && x.RelatedGroupId == groupId)));
		if (exists) return Err(400, 6, "Relationship already exists.");
		_db.Relationships.Add(new Database.Models.Relationship
		{
			GroupId = groupId, RelatedGroupId = relatedGroupId, Type = type,
			Status = type == "enemy" ? "active" : "pending", Created = DateTime.UtcNow
		});
		await _db.SaveChangesAsync();
		await LogAsync(groupId, me.Value, type == "enemy" ? "CreateEnemy" : "SendAllyRequest", relatedGroupId, new { TargetGroupName = (await _db.Groups.FindAsync(relatedGroupId))?.Name });
		return Ok(new { });
	}

	/// <summary>
	/// Accepts a relationship request. ManageRelationships.
	/// </summary>
	[HttpPost("/v1/groups/{groupId}/relationships/{groupRelationshipType}/requests/{relatedGroupId}")]
	public async Task<IActionResult> AcceptRelationship(long groupId, string groupRelationshipType, long relatedGroupId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (ctx.Member == null || !ctx.Can("ManageRelationships")) return NoPerm();
		var type = RelType(groupRelationshipType);
		var r = await _db.Relationships.FirstOrDefaultAsync(x => x.RelatedGroupId == groupId && x.GroupId == relatedGroupId && x.Type == type && x.Status == "pending");
		if (r == null) return Err(400, 8, "Relationship request does not exist.");
		r.Status = "active";
		await _db.SaveChangesAsync();
		await LogAsync(groupId, me.Value, "AcceptAllyRequest", relatedGroupId, new { TargetGroupName = (await _db.Groups.FindAsync(relatedGroupId))?.Name });
		return Ok(new { });
	}

	/// <summary>
	/// Declines a relationship request. ManageRelationships.
	/// </summary>
	[HttpDelete("/v1/groups/{groupId}/relationships/{groupRelationshipType}/requests/{relatedGroupId}")]
	public async Task<IActionResult> DeclineRelationship(long groupId, string groupRelationshipType, long relatedGroupId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (ctx.Member == null || !ctx.Can("ManageRelationships")) return NoPerm();
		var type = RelType(groupRelationshipType);
		_db.Relationships.RemoveRange(_db.Relationships.Where(x => x.RelatedGroupId == groupId && x.GroupId == relatedGroupId && x.Type == type && x.Status == "pending"));
		await _db.SaveChangesAsync();
		await LogAsync(groupId, me.Value, "DeclineAllyRequest", relatedGroupId, new { TargetGroupName = (await _db.Groups.FindAsync(relatedGroupId))?.Name });
		return Ok(new { });
	}

	/// <summary>
	/// Removes an ally or enemy. ManageRelationships.
	/// </summary>
	[HttpDelete("/v1/groups/{groupId}/relationships/{groupRelationshipType}/{relatedGroupId}")]
	public async Task<IActionResult> RemoveRelationship(long groupId, string groupRelationshipType, long relatedGroupId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (ctx.Member == null || !ctx.Can("ManageRelationships")) return NoPerm();
		var type = RelType(groupRelationshipType);
		_db.Relationships.RemoveRange(_db.Relationships.Where(x => x.Type == type &&
			((x.GroupId == groupId && x.RelatedGroupId == relatedGroupId) || (x.GroupId == relatedGroupId && x.RelatedGroupId == groupId))));
		await _db.SaveChangesAsync();
		await LogAsync(groupId, me.Value, type == "enemy" ? "DeleteEnemy" : "DeleteAlly", relatedGroupId, new { TargetGroupName = (await _db.Groups.FindAsync(relatedGroupId))?.Name });
		return Ok(new { });
	}

	/// <summary>
	/// Gets the group's social links.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/social-links")]
	public async Task<IActionResult> SocialLinks(long groupId)
	{
		if (!await _db.Groups.AnyAsync(x => x.Id == groupId)) return Missing();
		var rows = await _db.SocialLinks.Where(x => x.GroupId == groupId).ToListAsync();
		return Ok(new { data = rows.Select(x => new { id = x.Id, type = x.Type, url = x.Url, title = x.Title }).ToList() });
	}

	public class SocialBody { public string? type { get; set; } public string? title { get; set; } public string? url { get; set; } }

	private static readonly string[] SocialTypes = { "Facebook", "Twitter", "YouTube", "Twitch", "Discord", "RobloxGroup" };

	/// <summary>
	/// Adds a social link. Owner only.
	/// </summary>
	[HttpPost("/v1/groups/{groupId}/social-links")]
	public async Task<IActionResult> AddSocialLink(long groupId, [FromBody] SocialBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Owner) return NoPerm();
		if (!SocialTypes.Contains(body.type) || string.IsNullOrWhiteSpace(body.url) || !Uri.TryCreate(body.url, UriKind.Absolute, out var u) || u.Scheme != "https")
			return Err(400, 8, "The social link is invalid.");
		// the url is the point of a social link (owner only, https), the title is just text
		var title = await _filter.PublicAsync((body.title ?? "").Trim(), me.Value);
		if (title == null) return FilterDown();
		var link = new Database.Models.SocialLink { GroupId = groupId, Type = body.type!, Title = title, Url = body.url! };
		_db.SocialLinks.Add(link);
		await _db.SaveChangesAsync();
		return Ok(new { id = link.Id, type = link.Type, url = link.Url, title = link.Title });
	}

	/// <summary>
	/// Removes a social link. Owner only.
	/// </summary>
	[HttpDelete("/v1/groups/{groupId}/social-links/{socialLinkId}")]
	public async Task<IActionResult> RemoveSocialLink(long groupId, long socialLinkId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Owner) return NoPerm();
		_db.SocialLinks.RemoveRange(_db.SocialLinks.Where(x => x.GroupId == groupId && x.Id == socialLinkId));
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	public class RoleBody { public string? name { get; set; } public string? description { get; set; } public int rank { get; set; } }

	/// <summary>
	/// Creates a new group role. Owner only, costs 25 Robux.
	/// </summary>
	[HttpPost("/v1/groups/{groupId}/rolesets/create")]
	public async Task<IActionResult> CreateRole(long groupId, [FromBody] RoleBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Owner) return NoPerm();
		var name = (body.name ?? "").Trim();
		if (name.Length == 0 || name.Length > RoleNameMax) return Err(400, 4, "Name is missing or has invalid characters.");
		if ((body.description ?? "").Length > DescriptionMax) return Err(400, 6, "Description is too long.");
		if (body.rank is < 1 or > 254) return Err(400, 8, "The rank is invalid.");
		if (await _db.GroupRoles.CountAsync(x => x.GroupId == groupId) >= RoleLimit) return Err(400, 12, "The group has the maximum number of roles.");
		if (await NameCheckAsync(name, me.Value) is { } badRole) return badRole;
		var roleDesc = await _filter.PublicAsync(body.description ?? "", me.Value);
		if (roleDesc == null) return FilterDown();
		body.description = roleDesc;
		if (await _db.GroupRoles.AnyAsync(x => x.GroupId == groupId && x.Name == name)) return Err(400, 10, "A role with that name already exists.");
		using (var paid = await CallAsync("economy", HttpMethod.Post, "/i1/balances/" + me.Value + "/deduct",
			new { amount = RoleCost, itemName = name, itemType = "GroupRole" }))
			if (paid == null) return Err(403, 13, "You do not have enough funds to purchase this role");
		var r = new Database.Models.GroupRole { GroupId = groupId, Name = name, Description = body.description ?? "", Rank = body.rank };
		_db.GroupRoles.Add(r);
		await _db.SaveChangesAsync();
		return Ok(await RoleRowAsync(r));
	}

	/// <summary>
	/// Updates a group role. Owner only, guest and owner ranks stay.
	/// </summary>
	[HttpPatch("/v1/groups/{groupId}/rolesets/{rolesetId}")]
	public async Task<IActionResult> UpdateRole(long groupId, long rolesetId, [FromBody] RoleBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Owner) return NoPerm();
		var r = await _db.GroupRoles.FirstOrDefaultAsync(x => x.Id == rolesetId && x.GroupId == groupId);
		if (r == null) return Err(400, 2, "The roleset is invalid or does not exist.");
		var name = (body.name ?? "").Trim();
		if (name.Length == 0 || name.Length > RoleNameMax) return Err(400, 4, "Name is missing or has invalid characters.");
		if (name != r.Name && await NameCheckAsync(name, me.Value) is { } badRole) return badRole;
		if ((body.description ?? "") != r.Description)
		{
			var roleDesc = await _filter.PublicAsync(body.description ?? "", me.Value);
			if (roleDesc == null) return FilterDown();
			body.description = roleDesc;
		}
		if (await _db.GroupRoles.AnyAsync(x => x.GroupId == groupId && x.Name == name && x.Id != rolesetId)) return Err(400, 10, "A role with that name already exists.");
		var (oldName, oldDesc, oldRank) = (r.Name, r.Description, r.Rank);
		if (r.Rank is not (0 or 255))
		{
			if (body.rank is < 1 or > 254) return Err(400, 8, "The rank is invalid.");
			r.Rank = body.rank;
		}
		r.Name = name;
		r.Description = body.description ?? "";
		await _db.SaveChangesAsync();
		if (oldName != r.Name || oldDesc != r.Description)
			await LogAsync(groupId, me.Value, "UpdateRolesetData", r.Id, new { OldName = oldName, NewName = r.Name, OldDescription = oldDesc, NewDescription = r.Description });
		if (oldRank != r.Rank)
			await LogAsync(groupId, me.Value, "UpdateRolesetRank", r.Id, new { RoleSetName = r.Name, OldRank = oldRank, NewRank = r.Rank });
		return Ok(await RoleRowAsync(r));
	}

	/// <summary>
	/// Deletes an empty group role. Owner only.
	/// </summary>
	[HttpDelete("/v1/groups/{groupId}/rolesets/{rolesetId}")]
	public async Task<IActionResult> DeleteRole(long groupId, long rolesetId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Owner) return NoPerm();
		var r = await _db.GroupRoles.FirstOrDefaultAsync(x => x.Id == rolesetId && x.GroupId == groupId);
		if (r == null) return Err(400, 2, "The roleset is invalid or does not exist.");
		if (r.Rank is 0 or 255) return Err(400, 14, "This role can not be deleted.");
		if (await _db.GroupMembers.AnyAsync(x => x.RoleId == r.Id)) return Err(400, 15, "Roles with members can not be deleted.");
		if (await _db.GroupRoles.CountAsync(x => x.GroupId == groupId && x.Rank > 0 && x.Rank < 255) <= 1) return Err(400, 16, "The group needs at least one member role.");
		_db.GroupRoles.Remove(r);
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	private async Task<object> RolePermsRowAsync(long groupId, Database.Models.GroupRole r) => new
	{
		groupId,
		role = await RoleRowAsync(r),
		permissions = GroupPerms.Model(GroupPerms.Parse(r.PermissionsJson, r.Rank))
	};

	/// <summary>
	/// Gets the permissions for a group's roleset. Owner, or your own role.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/roles/{roleSetId:long}/permissions")]
	public async Task<IActionResult> RolePermissions(long groupId, long roleSetId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		var r = await _db.GroupRoles.FirstOrDefaultAsync(x => x.Id == roleSetId && x.GroupId == groupId);
		if (r == null) return Err(400, 2, "The roleset is invalid or does not exist.");
		if (!ctx.Owner && ctx.Role.Id != r.Id) return NoPerm();
		return Ok(await RolePermsRowAsync(groupId, r));
	}

	/// <summary>
	/// Gets the guest permissions for a group.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/roles/guest/permissions")]
	public async Task<IActionResult> GuestPermissions(long groupId)
	{
		if (!await _db.Groups.AnyAsync(x => x.Id == groupId)) return Missing();
		return Ok(await RolePermsRowAsync(groupId, await GuestRoleAsync(groupId)));
	}

	/// <summary>
	/// Gets all permissions for each role. Owner only.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/roles/permissions")]
	public async Task<IActionResult> AllPermissions(long groupId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Owner) return NoPerm();
		var data = new List<object>();
		foreach (var r in await _db.GroupRoles.Where(x => x.GroupId == groupId).OrderBy(x => x.Rank).ToListAsync())
			data.Add(await RolePermsRowAsync(groupId, r));
		return Ok(new { data });
	}

	public class PermsBody { public Dictionary<string, bool>? permissions { get; set; } }

	/// <summary>
	/// Updates the permissions for a group's roleset. Owner only, the owner role keeps everything.
	/// </summary>
	[HttpPatch("/v1/groups/{groupId}/roles/{roleSetId:long}/permissions")]
	public async Task<IActionResult> SetPermissions(long groupId, long roleSetId, [FromBody] PermsBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (!ctx.Owner) return NoPerm();
		var r = await _db.GroupRoles.FirstOrDefaultAsync(x => x.Id == roleSetId && x.GroupId == groupId);
		if (r == null) return Err(400, 2, "The roleset is invalid or does not exist.");
		if (r.Rank == 255) return Err(400, 3, "The owner's permissions can not be changed.");
		var map = GroupPerms.Parse(r.PermissionsJson, r.Rank);
		foreach (var (k, v) in body.permissions ?? new())
		{
			if (!map.ContainsKey(k)) return Err(400, 4, "Invalid permission: " + k);
			// guests can only ever see the wall and shout, and post to the wall
			if (r.Rank == 0 && k is not ("ViewWall" or "PostToWall" or "ViewStatus")) continue;
			map[k] = v;
		}
		r.PermissionsJson = GroupPerms.Serialize(map);
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Gets a value indicating whether the group can use payout features.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/payout-restriction")]
	public async Task<IActionResult> PayoutRestriction(long groupId)
	{
		if (!await _db.Groups.AnyAsync(x => x.Id == groupId)) return Missing();
		return Ok(new { canUseRecurringPayout = true, canUseOneTimePayout = true });
	}

	/// <summary>
	/// Gets the recurring payout recipients. SpendGroupFunds or ViewGroupPayouts.
	/// </summary>
	[HttpGet("/v1/groups/{groupId}/payouts")]
	public async Task<IActionResult> Payouts(long groupId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (ctx.Member == null || !(ctx.Can("SpendGroupFunds") || ctx.Can("ViewGroupPayouts"))) return NoPerm();
		using var doc = await CallAsync("economy", HttpMethod.Get, "/i1/groups/" + groupId + "/payouts/recurring");
		if (doc == null) return Err(503, 0, "Failed to load group payout recipients.");
		var data = new List<object>();
		foreach (var r in doc.RootElement.GetProperty("data").EnumerateArray())
			data.Add(new { user = await UserAsync(r.GetProperty("userId").GetInt64()), percentage = r.GetProperty("percentage").GetInt32() });
		return Ok(new { data });
	}

	public class RecipientRequest { public long recipientId { get; set; } public string? recipientType { get; set; } public long amount { get; set; } }
	public class PayoutRequest { public string? PayoutType { get; set; } public RecipientRequest[]? Recipients { get; set; } }

	// recipients must be users in the group
	private async Task<(List<object>? list, IActionResult? err)> RecipientsAsync(long groupId, PayoutRequest body)
	{
		var list = new List<object>();
		foreach (var r in body.Recipients ?? Array.Empty<RecipientRequest>())
		{
			if (!string.Equals(r.recipientType ?? "User", "User", StringComparison.OrdinalIgnoreCase)) return (null, Err(400, 2, "The recipients are invalid."));
			if (r.amount < 0) return (null, Err(400, 4, "The amounts are invalid."));
			if (!await _db.GroupMembers.AnyAsync(x => x.GroupId == groupId && x.UserId == r.recipientId))
				return (null, Err(400, 3, "The recipients must be members of the group."));
			list.Add(new { userId = r.recipientId, amount = r.amount });
		}
		return (list, null);
	}

	/// <summary>
	/// Pays out a user in Robux (one time). SpendGroupFunds.
	/// </summary>
	[HttpPost("/v1/groups/{groupId}/payouts")]
	public async Task<IActionResult> PayOut(long groupId, [FromBody] PayoutRequest body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (ctx.Member == null || !ctx.Can("SpendGroupFunds")) return NoPerm();
		var (list, err) = await RecipientsAsync(groupId, body);
		if (err != null) return err;
		using var doc = await CallAsync("economy", HttpMethod.Post, "/i1/groups/" + groupId + "/payouts",
			new { actorId = me.Value, payoutType = body.PayoutType, recipients = list });
		if (doc == null) return Err(400, 5, "Insufficient Rophux funds.");
		await LogAsync(groupId, me.Value, "SpendGroupFunds", 0, new { Amount = doc.RootElement.GetProperty("paid").GetInt64(), ItemDescription = "One-time Payout" });
		return Ok(new { });
	}

	/// <summary>
	/// Updates recurring payouts (percentages). SpendGroupFunds.
	/// </summary>
	[HttpPost("/v1/groups/{groupId}/payouts/recurring")]
	public async Task<IActionResult> SetRecurring(long groupId, [FromBody] PayoutRequest body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ctx = await CtxAsync(groupId, me);
		if (ctx == null) return Missing();
		if (ctx.Member == null || !ctx.Can("SpendGroupFunds")) return NoPerm();
		var (list, err) = await RecipientsAsync(groupId, body);
		if (err != null) return err;
		using var doc = await CallAsync("economy", HttpMethod.Put, "/i1/groups/" + groupId + "/payouts/recurring", new { recipients = list });
		if (doc == null) return Err(400, 4, "The amounts are invalid.");
		return Ok(new { });
	}

	/// <summary>
	/// Groups configuration metadata (create cost, limits).
	/// </summary>
	[HttpGet("/v1/groups/configuration/metadata")]
	public IActionResult ConfigMetadata() => Ok(new
	{
		groupConfiguration = new { nameMaxLength = NameMax, descriptionMaxLength = DescriptionMax, iconMaxFileSizeMb = IconMaxMb, cost = GroupCost },
		recurringPayoutsConfiguration = new { maxNumberOfRecurringPayouts = 20 },
		roleConfiguration = new { nameMaxLength = RoleNameMax, descriptionMaxLength = DescriptionMax, limit = RoleLimit, cost = RoleCost, minRank = 0, maxRank = 255 },
		groupNameChangeConfiguration = new { cost = 0, cooldownInDays = 0, ownershipCooldownInDays = 0 },
		isPremiumPayoutsEnabled = false,
		isDefaultEmblemPolicyEnabled = false
	});

	/// <summary>
	/// Groups page metadata.
	/// </summary>
	[HttpGet("/v1/groups/metadata")]
	public async Task<IActionResult> Metadata()
	{
		var me = await MeAsync();
		return Ok(new
		{
			groupLimit = GroupLimit,
			currentGroupCount = me == null ? 0 : await _db.GroupMembers.CountAsync(x => x.UserId == me.Value),
			groupStatusMaxLength = ShoutMax,
			groupPostMaxLength = PostMax,
			isGroupWallNotificationsEnabled = false,
			groupWallNotificationsSubscribeIntervalInMilliseconds = 60000,
			areProfileGroupsHidden = false,
			isGroupDetailsPolicyEnabled = true,
			showPreviousGroupNames = true
		});
	}

	/// <summary>
	/// Group search metadata.
	/// </summary>
	[HttpGet("/v1/groups/search/metadata")]
	public IActionResult SearchMetadata() => Ok(new { SuggestedGroupKeywords = Array.Empty<string>(), ShowFriendsGroupsSort = false });

	/// <summary>
	/// Gets roles by ids.
	/// </summary>
	[HttpGet("/v1/roles")]
	public async Task<IActionResult> RolesByIds([FromQuery] string? ids)
	{
		var list = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
			.Select(s => long.TryParse(s.Trim(), out var t) ? t : -1).Where(t => t > 0).Take(100).ToList();
		var data = new List<object>();
		foreach (var id in list)
		{
			var r = await _db.GroupRoles.FindAsync(id);
			if (r != null) data.Add(new { groupId = r.GroupId, id = r.Id, name = r.Name, rank = r.Rank });
		}
		return Ok(new { data });
	}
}
