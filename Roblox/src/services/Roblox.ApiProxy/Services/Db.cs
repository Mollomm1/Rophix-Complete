using Microsoft.Data.SqlClient;

namespace Roblox.ApiProxy.Services;

public class Db
{

	private readonly string _base;

	public Db(IConfiguration config)
	{
		// cluster: Sql:Base (remote server, sql login, encrypt) else the local express with windows auth
		_base = config["Sql:Base"] is { Length: > 0 } b ? b.TrimEnd(';') + ";" : "Server=.\\SQLEXPRESS;Trusted_Connection=True;TrustServerCertificate=True;";
		_prefix = config["Sql:DatabasePrefix"] ?? ""; // a second stack on the same sql server (staging_apiproxy, ...)
		_own = config.GetConnectionString("Default") ?? _base + "Database=" + _prefix + "apiproxy;";
		_baseStatic = _base;
		_prefixStatic = _prefix;
	}

	private readonly string _prefix;
	private static string _prefixStatic = "";

	private static string _baseStatic = "Server=.\\SQLEXPRESS;Trusted_Connection=True;TrustServerCertificate=True;";

	private readonly string _own;

	private static string Cs(string db) => _baseStatic + "Database=" + _prefixStatic + db + ";";

	public async Task EnsureOwnTablesAsync()
	{
		using var master = new SqlConnection(_base + "Database=master;");
		await master.OpenAsync();
		using var mk = new SqlCommand("IF DB_ID('" + _prefix + "apiproxy') IS NULL CREATE DATABASE [" + _prefix + "apiproxy]", master);
		await mk.ExecuteNonQueryAsync();
		using var con = new SqlConnection(_own);
		await con.OpenAsync();
		using var cmd = new SqlCommand("""
			IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'Blocks')
			CREATE TABLE Blocks (
				BlockerId BIGINT NOT NULL,
				BlockedId BIGINT NOT NULL,
				Created DATETIME2 NOT NULL,
				CONSTRAINT PK_Blocks PRIMARY KEY (BlockerId, BlockedId)
			)
			""", con);
		await cmd.ExecuteNonQueryAsync();
	}

	public async Task<List<Dictionary<string, object?>>> RowsAsync(string db, string sql, params (string, object?)[] ps)
	{
		var out_ = new List<Dictionary<string, object?>>();
		using var con = new SqlConnection(db == "own" ? _own : Cs(db));
		await con.OpenAsync();
		using var cmd = new SqlCommand(sql, con);
		foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
		using var r = await cmd.ExecuteReaderAsync();
		while (await r.ReadAsync())
		{
			var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
			for (var i = 0; i < r.FieldCount; i++)
				row[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
			out_.Add(row);
		}
		return out_;
	}

	public async Task<Dictionary<string, object?>?> RowAsync(string db, string sql, params (string, object?)[] ps) =>
		(await RowsAsync(db, sql, ps)).FirstOrDefault();

	public async Task<object?> ScalarAsync(string db, string sql, params (string, object?)[] ps)
	{
		using var con = new SqlConnection(db == "own" ? _own : Cs(db));
		await con.OpenAsync();
		using var cmd = new SqlCommand(sql, con);
		foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
		var got = await cmd.ExecuteScalarAsync();
		return got == DBNull.Value ? null : got;
	}

	public async Task ExecAsync(string db, string sql, params (string, object?)[] ps)
	{
		using var con = new SqlConnection(db == "own" ? _own : Cs(db));
		await con.OpenAsync();
		using var cmd = new SqlCommand(sql, con);
		foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
		await cmd.ExecuteNonQueryAsync();
	}

	public static long L(object? v) => v == null ? 0 : Convert.ToInt64(v);
	public static string S(object? v) => v?.ToString() ?? "";
	public static string Stamp(object? v) => v is DateTime d
		? d.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ") : "";
}
