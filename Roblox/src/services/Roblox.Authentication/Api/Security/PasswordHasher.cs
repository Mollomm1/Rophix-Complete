using System.Security.Cryptography;

namespace Roblox.Authentication.Api.Security;

public static class PasswordHasher
{

	public const int Iterations = 600000; // owasp pbkdf2-sha256

	public static string Hash(string password)
	{
		var salt = RandomNumberGenerator.GetBytes(16);
		var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
		return "pbkdf2$" + Iterations + "$" + Convert.ToHexString(salt) + "$" + Convert.ToHexString(hash); // make hash
	}

	// hashes made with fewer iterations get redone on the next good login
	public static bool NeedsRehash(string? stored) =>
		stored == null || stored.Split('$') is not { Length: 4 } p || !int.TryParse(p[1], out var i) || i < Iterations;

	// same work as a real check, for unknown users (no timing hint that a name exists)
	private static readonly string Dummy = Hash(Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));
	public static void Waste(string password) => Verify(password ?? "", Dummy);

	public static bool Verify(string password, string? stored)
	{
		if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(stored)) return false;
		var parts = stored.Split('$');
		if (parts.Length != 4 || parts[0] != "pbkdf2") return false;
		if (!int.TryParse(parts[1], out var iter)) return false;

		byte[] salt, expect;
		try { salt = Convert.FromHexString(parts[2]); expect = Convert.FromHexString(parts[3]); }
		catch { return false; }
		var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iter, HashAlgorithmName.SHA256, expect.Length);
		return CryptographicOperations.FixedTimeEquals(actual, expect); // compare safe
	}

}
