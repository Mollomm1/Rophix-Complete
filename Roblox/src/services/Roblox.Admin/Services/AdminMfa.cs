using System.Security.Cryptography;
using System.Text;
using Dapper;

namespace Roblox.Admin.Services;

// panel step-up: the website session only proves who you are, the panel also wants a TOTP code (RFC 6238, SHA1, 6 digits, 30s)
// and then hands out its own short session (.RPXADMIN, host-only, SameSite=Strict) bound to that website session
// secrets are AES-GCM encrypted with Admin:MfaKey; sessions are stored hashed
public class AdminMfa
{
	public const string Cookie = ".RPXADMIN";
	public static readonly TimeSpan Life = TimeSpan.FromHours(12);
	public static readonly TimeSpan Idle = TimeSpan.FromHours(2);

	private readonly Sql _sql;
	private readonly byte[] _key;
	private readonly byte[]? _oldKey; // Admin:MfaKeyOld during a key rotation: still decrypts, secrets get resealed with the new key
	private readonly ILogger<AdminMfa> _log;

	public AdminMfa(Sql sql, IConfiguration config, ILogger<AdminMfa> log)
	{
		_sql = sql;
		_log = log;
		var k = config["Admin:MfaKey"] ?? "";
		if (k.Length >= 32) _key = SHA256.HashData(Encoding.UTF8.GetBytes(k));
		else
		{
			// no dedicated key: derive one from the service key so the secret is still not stored in the clear
			log.LogWarning("Admin:MfaKey is not set, deriving the 2FA encryption key from Internal:AccessKey");
			_key = SHA256.HashData(Encoding.UTF8.GetBytes("rophix-admin-mfa|" + (config["Internal:AccessKey"] ?? "")));
		}
		var old = config["Admin:MfaKeyOld"] ?? "";
		if (old.Length >= 32) _oldKey = SHA256.HashData(Encoding.UTF8.GetBytes(old));
	}

	public static void Ensure(System.Data.IDbConnection c) => c.Execute("""
		IF OBJECT_ID('AdminMfa') IS NULL CREATE TABLE AdminMfa (
			UserId bigint PRIMARY KEY, Secret nvarchar(256) NOT NULL, Confirmed bit NOT NULL DEFAULT 0, LastStep bigint NOT NULL DEFAULT 0, Created datetime2 NOT NULL);
		IF OBJECT_ID('AdminSessions') IS NULL CREATE TABLE AdminSessions (
			Hash char(64) PRIMARY KEY, UserId bigint NOT NULL, SiteHash char(64) NOT NULL, Created datetime2 NOT NULL, LastUsed datetime2 NOT NULL,
			Expires datetime2 NOT NULL, Ip nvarchar(64) NULL);
		IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_AdminSessions_User') CREATE INDEX IX_AdminSessions_User ON AdminSessions (UserId);
		""");

	// --- totp

	public record State(bool Enrolled, bool Pending);

	public async Task<State> StateAsync(long userId)
	{
		var row = (await _sql.QueryAsync<(bool Confirmed, int N)>("admin", "SELECT Confirmed, 1 FROM AdminMfa WHERE UserId = @userId", new { userId })).FirstOrDefault();
		return row.N == 0 ? new State(false, false) : new State(row.Confirmed, !row.Confirmed);
	}

	// new pending secret (replaces an unconfirmed one), returns base32
	public async Task<string?> StartAsync(long userId)
	{
		var state = await StateAsync(userId);
		if (state.Enrolled) return null;
		var raw = RandomNumberGenerator.GetBytes(20);
		await _sql.ExecAsync("admin", """
			MERGE AdminMfa AS t USING (SELECT @userId AS UserId) AS s ON t.UserId = s.UserId
			WHEN MATCHED THEN UPDATE SET Secret = @secret, Confirmed = 0, LastStep = 0, Created = SYSUTCDATETIME()
			WHEN NOT MATCHED THEN INSERT (UserId, Secret, Confirmed, LastStep, Created) VALUES (@userId, @secret, 0, 0, SYSUTCDATETIME());
			""", new { userId, secret = Seal(raw) });
		return Base32(raw);
	}

	// checks a code (pending or confirmed secret), confirms a pending one, refuses a reused step
	public async Task<bool> CheckAsync(long userId, string? code, bool confirm)
	{
		code = (code ?? "").Replace(" ", "");
		if (code.Length != 6 || !code.All(char.IsAsciiDigit)) return false;
		var row = (await _sql.QueryAsync<(string Secret, bool Confirmed, long LastStep)>("admin",
			"SELECT Secret, Confirmed, LastStep FROM AdminMfa WHERE UserId = @userId", new { userId })).FirstOrDefault();
		if (row.Secret == null || row.Confirmed == confirm) return false; // confirm only pending, verify only confirmed
		byte[] secret;
		bool stale;
		try { (secret, stale) = Open(row.Secret); } catch { _log.LogError("2FA secret of {User} could not be decrypted (Admin:MfaKey changed?)", userId); return false; }
		var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
		long? hit = null;
		for (var d = -1; d <= 1; d++)
			if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Totp(secret, now + d)), Encoding.ASCII.GetBytes(code))) hit = now + d;
		if (hit == null || hit <= row.LastStep) return false;
		// compare-and-set the step so two requests can't spend the same code
		var n = await _sql.ExecAsync("admin", "UPDATE AdminMfa SET LastStep = @hit, Confirmed = 1 WHERE UserId = @userId AND LastStep < @hit",
			new { userId, hit = hit.Value });
		if (n == 1 && stale) // still under the rotated-out key: reseal now
			await _sql.ExecAsync("admin", "UPDATE AdminMfa SET Secret = @s WHERE UserId = @userId", new { userId, s = Seal(secret) });
		return n == 1;
	}

	public Task ResetAsync(long userId) => _sql.ExecAsync("admin",
		"DELETE AdminMfa WHERE UserId = @userId; DELETE AdminSessions WHERE UserId = @userId", new { userId });

	public static string Totp(byte[] secret, long step)
	{
		var msg = BitConverter.GetBytes(step);
		if (BitConverter.IsLittleEndian) Array.Reverse(msg);
		var h = HMACSHA1.HashData(secret, msg);
		var o = h[^1] & 0x0f;
		var bin = ((h[o] & 0x7f) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
		return (bin % 1_000_000).ToString("D6");
	}

	public static string Base32(byte[] data)
	{
		const string a = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
		var sb = new StringBuilder();
		int buffer = 0, bits = 0;
		foreach (var b in data)
		{
			buffer = (buffer << 8) | b; bits += 8;
			while (bits >= 5) { sb.Append(a[(buffer >> (bits - 5)) & 31]); bits -= 5; }
		}
		if (bits > 0) sb.Append(a[(buffer << (5 - bits)) & 31]);
		return sb.ToString();
	}

	private string Seal(byte[] plain)
	{
		var nonce = RandomNumberGenerator.GetBytes(12);
		var cipher = new byte[plain.Length];
		var tag = new byte[16];
		using var g = new AesGcm(_key, 16);
		g.Encrypt(nonce, plain, cipher, tag);
		return "v1:" + Convert.ToBase64String(nonce.Concat(tag).Concat(cipher).ToArray());
	}

	private (byte[] plain, bool stale) Open(string sealedText)
	{
		if (!sealedText.StartsWith("v1:")) throw new CryptographicException("unknown format");
		var all = Convert.FromBase64String(sealedText[3..]);
		var plain = new byte[all.Length - 28];
		try
		{
			using var g = new AesGcm(_key, 16);
			g.Decrypt(all[..12], all[28..], all[12..28], plain);
			return (plain, false);
		}
		catch (CryptographicException) when (_oldKey != null)
		{
			using var g = new AesGcm(_oldKey, 16);
			g.Decrypt(all[..12], all[28..], all[12..28], plain);
			return (plain, true);
		}
	}

	// --- panel sessions

	private static string Hash(string v) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(v)));

	public async Task<string> CreateSessionAsync(long userId, string siteCookie, string? ip)
	{
		var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
		var now = DateTime.UtcNow;
		await _sql.ExecAsync("admin", """
			DELETE AdminSessions WHERE Expires < SYSUTCDATETIME();
			INSERT AdminSessions (Hash, UserId, SiteHash, Created, LastUsed, Expires, Ip) VALUES (@h, @userId, @site, @now, @now, @exp, @ip);
			""", new { h = Hash(token), userId, site = Hash(siteCookie), now, exp = now + Life, ip });
		return token;
	}

	public async Task<bool> ValidSessionAsync(string? token, long userId, string siteCookie)
	{
		if (string.IsNullOrEmpty(token) || token.Length > 128) return false;
		var now = DateTime.UtcNow;
		var n = await _sql.ExecAsync("admin", """
			UPDATE AdminSessions SET LastUsed = @now
			WHERE Hash = @h AND UserId = @userId AND SiteHash = @site AND Expires > @now AND LastUsed > @idle
			""", new { h = Hash(token), userId, site = Hash(siteCookie), now, idle = now - Idle });
		return n == 1;
	}

	public Task EndSessionAsync(string? token) => string.IsNullOrEmpty(token) ? Task.CompletedTask
		: _sql.ExecAsync("admin", "DELETE AdminSessions WHERE Hash = @h", new { h = Hash(token) });

	public static CookieOptions CookieOptions() => new()
	{
		HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = Life // host-only: no Domain
	};
}
