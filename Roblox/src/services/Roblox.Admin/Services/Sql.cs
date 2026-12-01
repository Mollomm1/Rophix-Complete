using Dapper;
using Microsoft.Data.SqlClient;

namespace Roblox.Admin.Services;

/// <summary>
/// Direct reads (and the odd plain column write) on the service databases, for listings and statistics
/// that no service exposes. Anything with side effects beyond one row goes through the owning service.
/// </summary>
public class Sql
{
	// databases the panel may touch, service name -> database
	public static readonly string[] Databases =
	{
		"admin", "users", "auth", "accountinfo", "accountsettings", "assetdelivery", "avatar", "badges", "catalog", "chat",
		"economy", "followings", "friends", "games", "groups", "inventory", "notifications", "premiumfeatures",
		"privatemessages", "thumbnails", "usermoderation", "apiproxy"
	};

	private readonly string _server;
	private readonly string? _base; // cluster: Sql:Base = server + sql login + encrypt, the db gets filled in
	private readonly string _prefix; // Sql:DatabasePrefix: a second stack on the same sql server (staging_users, ...)

	public Sql(IConfiguration config)
	{
		_server = config["Sql:Server"] ?? ".\\SQLEXPRESS";
		_base = config["Sql:Base"];
		_prefix = config["Sql:DatabasePrefix"] ?? "";
	}

	public static bool Known(string db) => Databases.Contains(db, StringComparer.OrdinalIgnoreCase);

	/// <summary>The real name of one of the service databases here (with Sql:DatabasePrefix), for CREATE DATABASE and the like.</summary>
	public string DbName(string db) => db == "master" ? db : _prefix + db;

	public SqlConnection Open(string db)
	{
		if (!Known(db) && db != "master") throw new ArgumentException("Unknown database " + db);
		if (db != "master") db = _prefix + db;
		var c = new SqlConnection(_base != null
			? new SqlConnectionStringBuilder(_base) { InitialCatalog = db, ConnectTimeout = 10, ApplicationName = "Roblox.Admin" }.ConnectionString
			: new SqlConnectionStringBuilder
			{
				DataSource = _server,
				InitialCatalog = db,
				IntegratedSecurity = true,
				TrustServerCertificate = true,
				ConnectTimeout = 10,
				ApplicationName = "Roblox.Admin"
			}.ConnectionString);
		c.Open();
		return c;
	}

	public async Task<List<dynamic>> QueryAsync(string db, string sql, object? args = null, int timeout = 30)
	{
		using var c = Open(db);
		return (await c.QueryAsync(sql, args, commandTimeout: timeout)).ToList();
	}

	public async Task<List<T>> QueryAsync<T>(string db, string sql, object? args = null, int timeout = 30)
	{
		using var c = Open(db);
		return (await c.QueryAsync<T>(sql, args, commandTimeout: timeout)).ToList();
	}

	public async Task<T?> ScalarAsync<T>(string db, string sql, object? args = null)
	{
		using var c = Open(db);
		return await c.ExecuteScalarAsync<T>(sql, args, commandTimeout: 30);
	}

	public async Task<int> ExecAsync(string db, string sql, object? args = null)
	{
		using var c = Open(db);
		return await c.ExecuteAsync(sql, args, commandTimeout: 30);
	}

	// one statistic, null when its database or table is unavailable so one broken service doesn't blank the page
	public async Task<T?> TryScalarAsync<T>(string db, string sql, object? args = null) where T : struct
	{
		try { using var c = Open(db); return await c.ExecuteScalarAsync<T?>(sql, args, commandTimeout: 30); }
		catch { return null; }
	}

	public async Task<List<dynamic>> TryQueryAsync(string db, string sql, object? args = null)
	{
		try { return await QueryAsync(db, sql, args); }
		catch { return new List<dynamic>(); }
	}

	public static string Bracket(string name)
	{
		if (string.IsNullOrEmpty(name) || name.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '_'))) throw new ArgumentException("Bad identifier");
		return "[" + name + "]";
	}
}
