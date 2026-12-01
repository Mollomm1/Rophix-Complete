using Dapper;
using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;
using Roblox.Users.Client;
using System.Text.Json;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Who is signed in, their preferences, admins and roles, the audit log and panel settings.
/// </summary>
public class AccessController : AdminBase
{
	private readonly AdminStore _store;
	private readonly Sql _sql;
	private readonly UsersClient _users;
	private readonly IConfiguration _config;
	private readonly RobloxImporter _importer;

	public AccessController(AdminStore store, Sql sql, UsersClient users, IConfiguration config, RobloxImporter importer)
	{
		_store = store;
		_sql = sql;
		_users = users;
		_config = config;
		_importer = importer;
	}

	[HttpGet("me")]
	public async Task<IActionResult> Me()
	{
		var found = await _store.FindAsync(AdminId);
		return Ok(new
		{
			id = AdminId,
			name = AdminName,
			role = found?.role.Name,
			permissions = AdminPerms.Contains("*") ? Permissions.Keys.ToArray() : AdminPerms,
			preferences = await _store.PrefsAsync(AdminId),
			liveImportConfigured = _importer.HasLiveCookie,
			emoteCalibration = _config.GetValue("EmoteCalibration:Enabled", false)
		});
	}

	private static readonly string[] Themes = { "winaero-light", "winaero-dark", "roblox-light", "roblox-dark", "metro-light", "metro-dark" };

	public class PrefsBody
	{
		public string? theme { get; set; }
		public string? locale { get; set; }
		public string? density { get; set; }
		public string? clock { get; set; }
		public int? pageSize { get; set; }
		public string? accent { get; set; }
	}

	/// <summary>
	/// Saves the signed in admin's preferences (theme, language, density, clock).
	/// </summary>
	[HttpPut("me/preferences")]
	public async Task<IActionResult> SavePrefs([FromBody] PrefsBody b)
	{
		if (b.theme != null && !Themes.Contains(b.theme)) return Bad("Unknown theme.");
		if (b.density != null && b.density is not ("comfortable" or "compact")) return Bad("Unknown density.");
		if (b.clock != null && b.clock is not ("24h" or "12h")) return Bad("Unknown clock.");
		if (b.locale != null && !System.Text.RegularExpressions.Regex.IsMatch(b.locale, "^[a-z]{2}_[a-z]{2}$")) return Bad("Unknown language.");
		if (b.accent != null && !System.Text.RegularExpressions.Regex.IsMatch(b.accent, "^(default|#[0-9a-fA-F]{6})$")) return Bad("Unknown accent.");
		var pageSize = b.pageSize is 25 or 50 or 100 ? b.pageSize : 50;
		var json = JsonSerializer.Serialize(new { b.theme, b.locale, b.density, b.clock, pageSize, b.accent }, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
		await _store.SavePrefsAsync(AdminId, json);
		return Ok(JsonDocument.Parse(json).RootElement);
	}

	// --- permissions catalog

	[HttpGet("permissions")]
	public IActionResult PermissionList() => Ok(new { data = Permissions.All.Select(g => new { group = g.Group, keys = g.Keys }) });

	// --- admins

	[HttpGet("admins")]
	[Perm("admins.manage")]
	public async Task<IActionResult> Admins()
	{
		var rows = await _store.AdminsAsync();
		var roles = (await _store.RolesAsync()).ToDictionary(r => r.Id);
		var mfa = (await _sql.QueryAsync<long>("admin", "SELECT UserId FROM AdminMfa WHERE Confirmed = 1")).ToHashSet();
		var data = new List<object>();
		foreach (var a in rows)
		{
			string name = "";
			try { name = (await _users.GetByIdAsync(a.UserId))?.Name ?? ""; } catch { }
			data.Add(new { userId = a.UserId, name, roleId = a.RoleId, role = roles.TryGetValue(a.RoleId, out var r) ? r.Name : "", addedBy = a.AddedBy, added = a.Added, disabled = a.Disabled, lastSeen = a.LastSeen, mfa = mfa.Contains(a.UserId) });
		}
		return Ok(new { data });
	}

	public class AdminBody { public long userId { get; set; } public int roleId { get; set; } public bool disabled { get; set; } }

	private async Task<int> OwnerRoleAsync() => await _sql.ScalarAsync<int>("admin", "SELECT Id FROM Roles WHERE Name = 'Owner'");

	// the panel always keeps one enabled owner
	private async Task<bool> LastOwnerAsync(long userId)
	{
		var owner = await OwnerRoleAsync();
		var owners = await _sql.QueryAsync<long>("admin", "SELECT UserId FROM Admins WHERE RoleId = @owner AND Disabled = 0", new { owner });
		return owners.Count == 1 && owners[0] == userId;
	}

	[HttpPut("admins/{userId:long}")]
	[Perm("admins.manage")]
	public async Task<IActionResult> SaveAdmin(long userId, [FromBody] AdminBody b)
	{
		InternalUser? u = null;
		try { u = await _users.GetByIdAsync(userId); } catch { }
		if (u == null) return Bad("No user with id " + userId + ".");
		var roles = (await _store.RolesAsync()).ToDictionary(r => r.Id);
		if (!roles.TryGetValue(b.roleId, out var role)) return Bad("Unknown role.");
		var owner = await OwnerRoleAsync();
		var current = (await _store.AdminsAsync()).FirstOrDefault(a => a.UserId == userId);
		var isOwner = AdminPerms.Contains("*");
		// only owners hand out or take away the owner role
		if ((b.roleId == owner || current?.RoleId == owner) && !isOwner) return Forbidden("Only owners can change owners.");
		if (!isOwner)
		{
			// no self service, no granting more than you hold, no touching staff you don't outrank
			if (userId == AdminId) return Forbidden("You can't change your own access.");
			if (role.PermList.Any(p => !Permissions.Has(AdminPerms, p))) return Forbidden("You can't grant permissions you don't have.");
			if (current != null && roles.TryGetValue(current.RoleId, out var had) && !AdminGate.Outranks(AdminPerms, had.PermList))
				return Forbidden("You can't change a staff member with the same or higher access than you.");
		}
		if (current != null && current.RoleId == owner && (b.roleId != owner || b.disabled) && await LastOwnerAsync(userId)) return Bad("The panel needs at least one owner.");
		if (userId == AdminId && b.disabled) return Bad("You can't disable yourself.");
		await _sql.ExecAsync("admin", """
			MERGE Admins AS t USING (SELECT @userId AS UserId) AS s ON t.UserId = s.UserId
			WHEN MATCHED THEN UPDATE SET RoleId = @roleId, Disabled = @disabled
			WHEN NOT MATCHED THEN INSERT (UserId, RoleId, AddedBy, Added, Disabled) VALUES (@userId, @roleId, @by, SYSUTCDATETIME(), @disabled);
			""", new { userId, b.roleId, b.disabled, by = AdminId });
		_store.Invalidate();
		if (b.disabled) await _sql.ExecAsync("admin", "DELETE AdminSessions WHERE UserId = @userId", new { userId });
		Audit(new { before = current == null ? null : new { roleId = current.RoleId, role = roles.GetValueOrDefault(current.RoleId)?.Name, current.Disabled }, after = new { b.roleId, role = role.Name, b.disabled }, name = u.Name });
		return Ok(new { });
	}

	[HttpDelete("admins/{userId:long}")]
	[Perm("admins.manage")]
	public async Task<IActionResult> RemoveAdmin(long userId)
	{
		if (userId == AdminId) return Bad("You can't remove yourself.");
		var owner = await OwnerRoleAsync();
		var current = (await _store.AdminsAsync()).FirstOrDefault(a => a.UserId == userId);
		if (current == null) return Missing("Not an admin.");
		if (current.RoleId == owner && !AdminPerms.Contains("*")) return Forbidden("Only owners can change owners.");
		if (current.RoleId == owner && await LastOwnerAsync(userId)) return Bad("The panel needs at least one owner.");
		if (!AdminPerms.Contains("*") && (await _store.RolesAsync()).FirstOrDefault(r => r.Id == current.RoleId) is { } had && !AdminGate.Outranks(AdminPerms, had.PermList))
			return Forbidden("You can't change a staff member with the same or higher access than you.");
		await _sql.ExecAsync("admin", "DELETE Admins WHERE UserId = @userId; DELETE AdminSessions WHERE UserId = @userId", new { userId });
		_store.Invalidate();
		return Ok(new { });
	}

	// clears someone's 2FA (lost phone); they set it up again on their next visit
	[HttpDelete("admins/{userId:long}/mfa")]
	[Perm("admins.manage")]
	public async Task<IActionResult> ResetMfa(long userId, [FromServices] AdminMfa mfa)
	{
		if (userId == AdminId) return Forbidden("Ask another admin to reset your two-step verification.");
		var current = (await _store.AdminsAsync()).FirstOrDefault(a => a.UserId == userId);
		if (current == null) return Missing("Not an admin.");
		if (!AdminPerms.Contains("*") && (await _store.RolesAsync()).FirstOrDefault(r => r.Id == current.RoleId) is { } had && !AdminGate.Outranks(AdminPerms, had.PermList))
			return Forbidden("You can't change a staff member with the same or higher access than you.");
		await mfa.ResetAsync(userId);
		return Ok(new { });
	}

	// --- roles

	[HttpGet("roles")]
	[Perm("admins.manage")]
	public async Task<IActionResult> Roles()
	{
		var rows = await _store.RolesAsync();
		var counts = (await _sql.QueryAsync<(int RoleId, int N)>("admin", "SELECT RoleId, COUNT(*) FROM Admins GROUP BY RoleId")).ToDictionary(x => x.RoleId, x => x.N);
		return Ok(new { data = rows.Select(r => new { id = r.Id, name = r.Name, permissions = r.PermList, isSystem = r.IsSystem, members = counts.GetValueOrDefault(r.Id) }) });
	}

	public class RoleBody { public string? name { get; set; } public string[]? permissions { get; set; } }

	private string? CheckRole(RoleBody b, out string perms)
	{
		perms = "";
		var name = (b.name ?? "").Trim();
		if (name.Length is < 2 or > 64) return "Role names are 2 to 64 characters.";
		var list = (b.permissions ?? Array.Empty<string>()).Distinct().ToList();
		if (list.Any(p => !Permissions.Keys.Contains(p))) return "Unknown permission.";
		// can't grant what you don't hold
		if (list.Any(p => !Permissions.Has(AdminPerms, p))) return "You can't grant permissions you don't have.";
		perms = string.Join(",", list);
		return null;
	}

	[HttpPost("roles")]
	[Perm("admins.manage")]
	public async Task<IActionResult> CreateRole([FromBody] RoleBody b)
	{
		var err = CheckRole(b, out var perms);
		if (err != null) return Bad(err);
		if (await _sql.ScalarAsync<int>("admin", "SELECT COUNT(*) FROM Roles WHERE Name = @n", new { n = b.name!.Trim() }) > 0) return Bad("A role with that name exists.");
		var id = await _sql.ScalarAsync<int>("admin", "INSERT Roles (Name, Permissions, IsSystem) OUTPUT INSERTED.Id VALUES (@n, @perms, 0)", new { n = b.name!.Trim(), perms });
		_store.Invalidate();
		AuditTarget("role", id);
		return Ok(new { id });
	}

	[HttpPut("roles/{roleId:int}")]
	[Perm("admins.manage")]
	public async Task<IActionResult> SaveRole(int roleId, [FromBody] RoleBody b)
	{
		var role = (await _store.RolesAsync()).FirstOrDefault(r => r.Id == roleId);
		if (role == null) return Missing("Role not found.");
		if (role.IsSystem) return Bad("The owner role can't be changed.");
		if (!AdminPerms.Contains("*") && role.PermList.Any(p => !Permissions.Has(AdminPerms, p))) return Forbidden("You can't change a role with permissions you don't have.");
		var err = CheckRole(b, out var perms);
		if (err != null) return Bad(err);
		if (await _sql.ScalarAsync<int>("admin", "SELECT COUNT(*) FROM Roles WHERE Name = @n AND Id <> @roleId", new { n = b.name!.Trim(), roleId }) > 0) return Bad("A role with that name exists.");
		await _sql.ExecAsync("admin", "UPDATE Roles SET Name = @n, Permissions = @perms WHERE Id = @roleId", new { n = b.name!.Trim(), perms, roleId });
		_store.Invalidate();
		Audit(new { before = new { role.Name, permissions = role.PermList } });
		return Ok(new { });
	}

	[HttpDelete("roles/{roleId:int}")]
	[Perm("admins.manage")]
	public async Task<IActionResult> DeleteRole(int roleId)
	{
		var role = (await _store.RolesAsync()).FirstOrDefault(r => r.Id == roleId);
		if (role == null) return Missing("Role not found.");
		if (role.IsSystem) return Bad("The owner role can't be deleted.");
		if (!AdminPerms.Contains("*") && role.PermList.Any(p => !Permissions.Has(AdminPerms, p))) return Forbidden("You can't change a role with permissions you don't have.");
		if (await _sql.ScalarAsync<int>("admin", "SELECT COUNT(*) FROM Admins WHERE RoleId = @roleId", new { roleId }) > 0) return Bad("Move this role's admins to another role first.");
		await _sql.ExecAsync("admin", "DELETE Roles WHERE Id = @roleId", new { roleId });
		_store.Invalidate();
		Audit(new { deleted = new { role.Name, permissions = role.PermList } });
		return Ok(new { });
	}

	// --- audit log

	[HttpGet("audit")]
	[Perm("audit.view")]
	public async Task<IActionResult> AuditLog([FromQuery] long? adminId, [FromQuery] string? action, [FromQuery] string? targetType, [FromQuery] string? targetId,
		[FromQuery] string? q, [FromQuery] bool? failed, [FromQuery] DateTime? from, [FromQuery] DateTime? to, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
	{
		pageSize = Math.Clamp(pageSize, 10, 200);
		page = Math.Max(1, page);
		var where = new List<string>();
		var p = new DynamicParameters();
		if (adminId != null) { where.Add("AdminId = @adminId"); p.Add("adminId", adminId); }
		if (!string.IsNullOrWhiteSpace(action)) { where.Add("Action LIKE @action"); p.Add("action", action.Trim() + "%"); }
		if (!string.IsNullOrWhiteSpace(targetType)) { where.Add("TargetType = @tt"); p.Add("tt", targetType); }
		if (!string.IsNullOrWhiteSpace(targetId)) { where.Add("TargetId = @tid"); p.Add("tid", targetId); }
		if (!string.IsNullOrWhiteSpace(q)) { where.Add("(Details LIKE @q OR Path LIKE @q OR AdminName LIKE @q)"); p.Add("q", "%" + q.Trim() + "%"); }
		if (failed == true) where.Add("Status >= 400");
		if (from != null) { where.Add("Created >= @from"); p.Add("from", from.Value.ToUniversalTime()); }
		if (to != null) { where.Add("Created < @to"); p.Add("to", to.Value.ToUniversalTime()); }
		var w = where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where);
		p.Add("skip", (page - 1) * pageSize);
		p.Add("take", pageSize);
		using var c = _sql.Open("admin");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM AuditLog" + w, p);
var rows = await c.QueryAsync(
    "SELECT Id, Created, AdminId, AdminName, Action, Method, Path, TargetType, TargetId, Details, Status, UserAgent, '[redacted]' AS Ip FROM AuditLog"
    + w + " ORDER BY Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", p);
		var actions = await c.QueryAsync<string>("SELECT DISTINCT Action FROM AuditLog ORDER BY Action");
		return Ok(new { total, data = rows, actions });
	}

	// --- settings

	[HttpGet("settings")]
	[Perm("settings.edit")]
	public async Task<IActionResult> Settings()
	{
		var stored = (await _store.SettingsAsync()).ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
		return Ok(new
		{
			data = AdminSettings.All.Select(d =>
			{
				var has = stored.TryGetValue(d.Key, out var s);
				var value = _config[d.Key] ?? "";
				return new
				{
					key = d.Key, type = d.Type, group = d.Group, secret = d.Secret,
					value = d.Secret ? "" : value,
					isSet = value != "",
					overridden = has,
					updatedBy = has ? s.UpdatedBy : (long?)null,
					updated = has ? s.Updated : (DateTime?)null
				};
			})
		});
	}

	public class SettingBody { public string? key { get; set; } public string? value { get; set; } public bool reset { get; set; } }

	[HttpPut("settings")]
	[Perm("settings.edit")]
	public async Task<IActionResult> SaveSetting([FromBody] SettingBody b)
	{
		var d = AdminSettings.Find(b.key ?? "");
		if (d == null) return Bad("Unknown setting.");
		AuditTarget("setting", d.Key);
		if (b.reset) { await _store.SetSettingAsync(d.Key, null, AdminId); return Ok(new { }); }
		var v = (b.value ?? "").Trim();
		var err = AdminSettings.Validate(d, v);
		if (err != null) return Bad(err);
		if (!d.Secret) Audit(new { before = _config[d.Key] });
		await _store.SetSettingAsync(d.Key, v, AdminId);
		return Ok(new { });
	}
}
