using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Roblox.Games;

// join script signing (--rbxsig%...%), client tickets, and short lived join tickets for Join.ashx
public class JoinSigner
{
	private static readonly TimeSpan TicketLife = TimeSpan.FromMinutes(2);
	private readonly RSA _rsa;
	private readonly byte[] _hmac;

	public JoinSigner(IConfiguration config, IWebHostEnvironment env)
	{
		// 2048 bit (rbxsig2), made on first run. Data/joinsig2.pub.pem is what the client and rcc get patched to trust
		var path = Path.Combine(env.ContentRootPath, "Data", "joinsig2.pem");
		_rsa = RSA.Create();
		if (File.Exists(path)) _rsa.ImportFromPem(File.ReadAllText(path));
		else
		{
			_rsa.KeySize = 2048;
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			File.WriteAllText(path, _rsa.ExportRSAPrivateKeyPem());
			File.WriteAllText(Path.ChangeExtension(path, ".pub.pem"), _rsa.ExportSubjectPublicKeyInfoPem());
		}
		_hmac = Encoding.UTF8.GetBytes(config["Internal:AccessKey"] ?? "join");
	}

	private string Sig(string data) => Convert.ToBase64String(_rsa.SignData(Encoding.UTF8.GetBytes(data), HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1));

	// roblox signed "\r\n" + script and put the signature on the first line; mode from GameServers:JoinSignature
	public string Sign(string script, string mode = "rbxsig2")
	{
		var body = "\r\n" + script;
		string S(string data, HashAlgorithmName alg) => Convert.ToBase64String(_rsa.SignData(Encoding.UTF8.GetBytes(data), alg, RSASignaturePadding.Pkcs1));
		// variants while working out what 0.461 checks: which bytes are covered, sha1 vs sha256, sig2 vs sig4
		return mode switch
		{
			"none" => script,
			"rbxsig" => "--rbxsig%" + Sig(body) + "%" + body,
			"rbxsig2-json" => "--rbxsig2%" + S(script, HashAlgorithmName.SHA256) + "%" + body,
			"rbxsig2-sha1" => "--rbxsig2%" + S(body, HashAlgorithmName.SHA1) + "%" + body,
			"rbxsig4" => "--rbxsig4%" + S(body, HashAlgorithmName.SHA256) + "%" + body,
			"rbxsig4-json" => "--rbxsig4%" + S(script, HashAlgorithmName.SHA256) + "%" + body,
			_ => "--rbxsig2%" + S(body, HashAlgorithmName.SHA256) + "%" + body
		};
	}

	// 2020/2021 ticket v4: time;sig(user, name, appearance, job, time);sig(long form);4, sha1 with the 2048 key
	// the short sig and the first name field are the username, the trailing name field is the display name
	public string ClientTicket(long userId, string name, string displayName, string appearance, Guid jobId, long accountAgeDays, string membership, string countryCode = "US")
	{
		var ts = DateTime.UtcNow.ToString("M/d/yyyy h:mm:ss tt", CultureInfo.InvariantCulture);
		var a = Sig(userId + "\n" + name + "\n" + appearance + "\n" + jobId + "\n" + ts);
		var b = Sig(ts + "\n" + jobId + "\n" + userId + "\n" + userId + "\n0\n" + accountAgeDays + "\nf\n" +
			name.Length + "\n" + name + "\n" + membership.Length + "\n" + membership + "\n" +
			countryCode.Length + "\n" + countryCode + "\n0\n\n" + displayName.Length + "\n" + displayName);
		return ts + ";" + a + ";" + b + ";4";
	}

	public string JoinTicket(long userId, Guid jobId, long placeId)
	{
		var payload = userId + ":" + jobId.ToString("N") + ":" + placeId + ":" + DateTimeOffset.UtcNow.Add(TicketLife).ToUnixTimeSeconds();
		return payload + ":" + Mac(payload);
	}

	public (long userId, Guid jobId, long placeId)? ReadJoinTicket(string? ticket)
	{
		var p = (ticket ?? "").Split(':');
		if (p.Length != 5) return null;
		var payload = string.Join(":", p.Take(4));
		if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Mac(payload)), Encoding.ASCII.GetBytes(p[4]))) return null;
		if (!long.TryParse(p[0], out var u) || !Guid.TryParseExact(p[1], "N", out var j) || !long.TryParse(p[2], out var pl) || !long.TryParse(p[3], out var exp)) return null;
		if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > exp) return null;
		return (u, j, pl);
	}

	private string Mac(string s) => Convert.ToHexString(HMACSHA256.HashData(_hmac, Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
}
