using System.Security.Cryptography;
using System.Text;

namespace Roblox.Authentication.Api.Security;

public static class RobloSecurity
{

	public const string CookieName = ".ROBLOSECURITY";
	public const string Warning = "_|WARNING:-DO-NOT-SHARE-THIS.--Sharing-this-will-allow-someone-to-log-in-as-you-and-to-steal-your-ROBUX-and-items.|_";

	public static string Build(string secret) => Warning + secret; // make cookie

	public static bool TryParse(string? value, out string secret)
	{
		secret = "";
		if (string.IsNullOrEmpty(value) || !value.StartsWith(Warning, StringComparison.Ordinal)) return false;
		secret = value.Substring(Warning.Length);
		return secret.Length > 0;
	}

	public static string NewSecret()
	{
		var bytes = RandomNumberGenerator.GetBytes(32);
		return Convert.ToHexString(bytes); // 64 hex chars
	}

	public static string NewTicket() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

	public static string NewCsrf()
	{
		var bytes = RandomNumberGenerator.GetBytes(24);
		return Convert.ToBase64String(bytes).Replace("+", "-").Replace("/", "_").TrimEnd('=');
	}

	public static string Hash(string value)
	{
		var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
		return Convert.ToHexString(bytes); // store hash only
	}

	public static bool SlowEquals(string a, string b)
	{
		var ab = Encoding.UTF8.GetBytes(a ?? "");
		var bb = Encoding.UTF8.GetBytes(b ?? "");
		return CryptographicOperations.FixedTimeEquals(ab, bb);
	}

}
