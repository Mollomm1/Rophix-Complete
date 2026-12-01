using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Roblox.Authentication.Api.Internal;

public static class InternalAuth
{

	public static bool KeyOk(HttpRequest req, string key)
	{
		if (string.IsNullOrEmpty(key)) return false;
		return string.Equals(req.Headers["X-Internal-Key"].ToString(), key, StringComparison.Ordinal); // check key
	}

	public static IActionResult Denied() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

}
