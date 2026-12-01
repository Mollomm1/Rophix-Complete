using Microsoft.AspNetCore.Mvc;
using Roblox.Authentication.Client;
using Roblox.PremiumFeatures.Database;

namespace Roblox.PremiumFeatures.Controllers;
[ApiController]
public class PremiumController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;

	public PremiumController(AppDbContext db, AuthClient auth)
	{
		_db = db;
		_auth = auth;
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	/// <summary>
	/// Get if a user has a Premium membership
	/// </summary>
	[HttpGet("/v1/users/{userId}/validate-membership")]
	public async Task<IActionResult> ValidateMembership(long userId)
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]); // check session
		if (check == null) return Denied();

		var membership = await _db.Memberships.FindAsync(userId);
		return Ok(membership?.IsPremium ?? false);
	}

	/// <summary>
	/// Premium upsell precheck
	/// </summary>
	[HttpGet("/v1/users/{userId}/premium-upsell-precheck")]
	public async Task<IActionResult> UpsellPrecheck(long userId, [FromQuery] long universeId, [FromQuery] long placeId)
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]); // check session
		if (check == null) return Denied();

		var membership = await _db.Memberships.FindAsync(userId);
		return Ok(new { isPremium = membership?.IsPremium ?? false, universeId, placeId });
	}

	/// <summary>
	/// Premium subscription products the app can sell. None here (no real money), so the app skips the upsell.
	/// </summary>
	[HttpGet("/v1/products")]
	public IActionResult Products([FromQuery] string? typeName) => Ok(new { products = Array.Empty<object>() });

}
