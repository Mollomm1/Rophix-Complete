using Dapper;
using System.Text.Json;

namespace Roblox.Admin.Services;

/// <summary>
/// The panel's own database (admin): who is an admin and with which role, the audit log,
/// per admin preferences and panel-wide settings (overlaid on IConfiguration).
/// </summary>
public class AdminStore
{
	private readonly Sql _sql;
	private readonly ILogger<AdminStore> _log;

	public AdminStore(Sql sql, ILogger<AdminStore> log)
	{
		_sql = sql;
		_log = log;
	}

	public record Role(int Id, string Name, string Permissions, bool IsSystem)
	{
		public string[] PermList => Permissions.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	}

	public record AdminRow(long UserId, int RoleId, long AddedBy, DateTime Added, bool Disabled, DateTime? LastSeen);

	// creates the database and tables, seeds roles and the config admins (Admin:UserIds) as owners
	public void Ensure(long[] seedOwners)
	{
		using (var m = _sql.Open("master"))
			m.Execute("IF DB_ID(@n) IS NULL BEGIN DECLARE @s nvarchar(300) = N'CREATE DATABASE ' + QUOTENAME(@n); EXEC(@s); END",
				new { n = _sql.DbName("admin") }); // staging: staging_admin
		using var c = _sql.Open("admin");
		c.Execute("""
			IF OBJECT_ID('Roles') IS NULL CREATE TABLE Roles (
				Id int IDENTITY PRIMARY KEY, Name nvarchar(64) NOT NULL UNIQUE, Permissions nvarchar(max) NOT NULL, IsSystem bit NOT NULL DEFAULT 0);
			IF OBJECT_ID('Admins') IS NULL CREATE TABLE Admins (
				UserId bigint PRIMARY KEY, RoleId int NOT NULL, AddedBy bigint NOT NULL, Added datetime2 NOT NULL, Disabled bit NOT NULL DEFAULT 0, LastSeen datetime2 NULL);
			IF OBJECT_ID('AuditLog') IS NULL CREATE TABLE AuditLog (
				Id bigint IDENTITY PRIMARY KEY, Created datetime2 NOT NULL, AdminId bigint NOT NULL, AdminName nvarchar(64) NOT NULL,
				Action nvarchar(64) NOT NULL, Method nvarchar(8) NOT NULL, Path nvarchar(400) NOT NULL, TargetType nvarchar(32) NULL, TargetId nvarchar(64) NULL,
				Details nvarchar(max) NULL, Status int NOT NULL, Ip nvarchar(64) NULL, UserAgent nvarchar(400) NULL);
			IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_AuditLog_Created') CREATE INDEX IX_AuditLog_Created ON AuditLog (Created DESC);
			IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_AuditLog_Target') CREATE INDEX IX_AuditLog_Target ON AuditLog (TargetType, TargetId);
			IF OBJECT_ID('Preferences') IS NULL CREATE TABLE Preferences (UserId bigint PRIMARY KEY, Json nvarchar(max) NOT NULL);
			IF OBJECT_ID('Settings') IS NULL CREATE TABLE Settings ([Key] nvarchar(128) PRIMARY KEY, Value nvarchar(max) NOT NULL, UpdatedBy bigint NOT NULL, Updated datetime2 NOT NULL);
			""");
		foreach (var (name, perms) in Permissions.Defaults)
			c.Execute("IF NOT EXISTS (SELECT 1 FROM Roles WHERE Name = @name) INSERT Roles (Name, Permissions, IsSystem) VALUES (@name, @p, @sys)",
				new { name, p = string.Join(",", perms), sys = name == "Owner" });
		AdminMfa.Ensure(c);
		Wayback.Ensure(c);
		// config owners only bootstrap an empty panel: once there is an owner, removing or disabling someone sticks across restarts
		var owner = c.ExecuteScalar<int>("SELECT Id FROM Roles WHERE Name = 'Owner'");
		var owners = c.ExecuteScalar<int>("SELECT COUNT(*) FROM Admins WHERE RoleId = @owner AND Disabled = 0", new { owner });
		if (owners > 0) return;
		foreach (var id in seedOwners.Where(x => x > 0))
			c.Execute("IF NOT EXISTS (SELECT 1 FROM Admins WHERE UserId = @id) INSERT Admins (UserId, RoleId, AddedBy, Added) VALUES (@id, @owner, 0, SYSUTCDATETIME())",
				new { id, owner });
	}

	// --- admins and roles, cached briefly: every api call checks them

	private (DateTime at, Dictionary<long, (AdminRow a, Role r)> map)? _cache;
	private readonly object _lock = new();

	public void Invalidate() { lock (_lock) _cache = null; }

	private async Task<Dictionary<long, (AdminRow a, Role r)>> MapAsync()
	{
		lock (_lock) if (_cache is { } c && DateTime.UtcNow - c.at < TimeSpan.FromSeconds(10)) return c.map;
		var roles = (await _sql.QueryAsync<Role>("admin", "SELECT Id, Name, Permissions, IsSystem FROM Roles")).ToDictionary(r => r.Id);
		var admins = await _sql.QueryAsync<AdminRow>("admin", "SELECT UserId, RoleId, AddedBy, Added, Disabled, LastSeen FROM Admins");
		var map = admins.Where(a => roles.ContainsKey(a.RoleId)).ToDictionary(a => a.UserId, a => (a, roles[a.RoleId]));
		lock (_lock) _cache = (DateTime.UtcNow, map);
		return map;
	}

	public async Task<(AdminRow admin, Role role)?> FindAsync(long userId)
	{
		var map = await MapAsync();
		return map.TryGetValue(userId, out var x) && !x.a.Disabled ? x : null;
	}

	private readonly System.Collections.Concurrent.ConcurrentDictionary<long, DateTime> _seen = new();

	// last seen, written at most once a minute per admin
	public async Task TouchAsync(long userId)
	{
		var now = DateTime.UtcNow;
		if (_seen.TryGetValue(userId, out var at) && now - at < TimeSpan.FromMinutes(1)) return;
		_seen[userId] = now;
		try { await _sql.ExecAsync("admin", "UPDATE Admins SET LastSeen = @now WHERE UserId = @userId", new { now, userId }); } catch { }
	}

	public Task<List<Role>> RolesAsync() => _sql.QueryAsync<Role>("admin", "SELECT Id, Name, Permissions, IsSystem FROM Roles ORDER BY IsSystem DESC, Name");
	public Task<List<AdminRow>> AdminsAsync() => _sql.QueryAsync<AdminRow>("admin", "SELECT UserId, RoleId, AddedBy, Added, Disabled, LastSeen FROM Admins ORDER BY Added");

	// --- audit

	public record AuditEntry(long AdminId, string AdminName, string Action, string Method, string Path, string? TargetType, string? TargetId,
		string? Details, int Status, string? Ip, string? UserAgent);

	public async Task AuditAsync(AuditEntry e)
	{
		try
		{
			await _sql.ExecAsync("admin", """
				INSERT AuditLog (Created, AdminId, AdminName, Action, Method, Path, TargetType, TargetId, Details, Status, Ip, UserAgent)
				VALUES (SYSUTCDATETIME(), @AdminId, @AdminName, @Action, @Method, @Path, @TargetType, @TargetId, @Details, @Status, @Ip, @UserAgent)
				""", new
			{
				e.AdminId, AdminName = Cut(e.AdminName, 64), Action = Cut(e.Action, 64), Method = Cut(e.Method, 8), Path = Cut(e.Path, 400),
				TargetType = Cut(e.TargetType, 32), TargetId = Cut(e.TargetId, 64), e.Details, e.Status, Ip = Cut(e.Ip, 64), UserAgent = Cut(e.UserAgent, 400)
			});
		}
		catch (Exception ex) { _log.LogError(ex, "audit write failed for {Action} {Path}", e.Action, e.Path); }
	}

	private static string? Cut(string? s, int n) => s == null ? null : s.Length > n ? s[..n] : s;

	// --- preferences

	public async Task<JsonElement> PrefsAsync(long userId)
	{
		var json = await _sql.ScalarAsync<string>("admin", "SELECT Json FROM Preferences WHERE UserId = @userId", new { userId });
		try { return JsonDocument.Parse(json ?? "{}").RootElement.Clone(); }
		catch { return JsonDocument.Parse("{}").RootElement.Clone(); }
	}

	public Task SavePrefsAsync(long userId, string json) => _sql.ExecAsync("admin", """
		MERGE Preferences AS t USING (SELECT @userId AS UserId) AS s ON t.UserId = s.UserId
		WHEN MATCHED THEN UPDATE SET Json = @json WHEN NOT MATCHED THEN INSERT (UserId, Json) VALUES (@userId, @json);
		""", new { userId, json });

	// --- settings

	public Task<List<(string Key, string Value, long UpdatedBy, DateTime Updated)>> SettingsAsync() =>
		_sql.QueryAsync<(string, string, long, DateTime)>("admin", "SELECT [Key], Value, UpdatedBy, Updated FROM Settings");

	public Dictionary<string, string> SettingsSync()
	{
		using var c = _sql.Open("admin");
		return c.Query<(string Key, string Value)>("SELECT [Key], Value FROM Settings").ToDictionary(x => x.Key, x => x.Value);
	}

	public async Task SetSettingAsync(string key, string? value, long by)
	{
		if (value == null) await _sql.ExecAsync("admin", "DELETE Settings WHERE [Key] = @key", new { key });
		else await _sql.ExecAsync("admin", """
			MERGE Settings AS t USING (SELECT @key AS [Key]) AS s ON t.[Key] = s.[Key]
			WHEN MATCHED THEN UPDATE SET Value = @value, UpdatedBy = @by, Updated = SYSUTCDATETIME()
			WHEN NOT MATCHED THEN INSERT ([Key], Value, UpdatedBy, Updated) VALUES (@key, @value, @by, SYSUTCDATETIME());
			""", new { key, value, by });
		SettingsConfig.Instance?.Set(key, value);
	}
}

/// <summary>
/// Panel settings from the admin database on top of appsettings, so IConfiguration readers (importer) pick them up live.
/// </summary>
public class SettingsConfig : ConfigurationProvider, IConfigurationSource
{
	public static SettingsConfig? Instance { get; private set; }
	private readonly Func<Dictionary<string, string>> _load;

	public SettingsConfig(Func<Dictionary<string, string>> load)
	{
		_load = load;
		Instance = this;
	}

	public IConfigurationProvider Build(IConfigurationBuilder builder) => this;

	public override void Load()
	{
		try { Data = _load().ToDictionary(kv => kv.Key, kv => (string?)kv.Value, StringComparer.OrdinalIgnoreCase); }
		catch { Data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase); }
	}

	public new void Set(string key, string? value)
	{
		if (value == null) Data.Remove(key); else Data[key] = value;
		OnReload();
	}
}
