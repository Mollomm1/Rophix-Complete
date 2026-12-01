using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.AccountInformation.Api.Models;
using Roblox.AccountInformation.Database;
using Roblox.AccountInformation.Database.Models;
using Roblox.Authentication.Client;

namespace Roblox.AccountInformation.Controllers;
[ApiController]
[Route("/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class AccountInformationController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public AccountInformationController(AppDbContext db, AuthClient auth, Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_filter = filter;
		_db = db;
		_auth = auth;
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	private static IActionResult Fail(int code, string message, int status = 400) => new ObjectResult(
		new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private async Task<AccountInfo?> ForSessionAsync()
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]); // check session
		if (check == null) return null;
		return await _db.AccountInfos.FindAsync(check.UserId);
	}

	/// <summary>
	/// Roblox badges a user has (2021 profile "Roblox Badges")
	/// </summary>
	[HttpGet("users/{userId}/roblox-badges")]
	public async Task<IActionResult> RobloxBadges(long userId, [FromServices] Services.RobloxBadges badges) =>
		Ok((await badges.ForUserAsync(userId)).Select(b => new
		{
			id = b.Id,
			name = b.Name,
			description = b.Description,
			imageUrl = "https://www.rophix.lol/info/roblox-badges#Badge" + b.Id // 2021 pointed at a cdn png, the profile uses the sprite
		}));

	private static bool BadDate(int m, int d, int y)
	{
		if (m < 1 || m > 12 || y < 1900 || d < 1) return true;
		var now = DateTime.UtcNow;
		if (y > now.Year) return true;
		try { return d > DateTime.DaysInMonth(y, m); }
		catch { return true; }
	}

	/// <summary>
	/// Get the user's birthdate
	/// </summary>
	/// <response code="400">
	/// 1: User not found.
	/// </response>
	[HttpGet("birthdate")]
	[ProducesResponseType(200, Type = typeof(BirthdateResponse))]
	public async Task<IActionResult> GetBirthdate()
	{
		var info = await ForSessionAsync();
		if (info == null) return Denied();
		if (info.BirthMonth == null) return Fail(1, "User not found.");

		return Ok(new BirthdateResponse { birthMonth = info.BirthMonth.Value, birthDay = info.BirthDay!.Value, birthYear = info.BirthYear!.Value });
	}

	/// <summary>
	/// Update the user's birthdate
	/// </summary>
	/// <response code="400">
	/// 1: User not found.
	/// 4: The birthdate provided is invalid.
	/// </response>
	[HttpPost("birthdate")]
	public async Task<IActionResult> SetBirthdate([FromBody] BirthdateRequest request)
	{
		var info = await ForSessionAsync();
		if (info == null) return Denied();

		if (BadDate(request.birthMonth, request.birthDay, request.birthYear))
			return Fail(4, "The birthdate provided is invalid.");
		// the site is 13+ (signup checks it too): no changing a birthday to a younger age
		var today = DateTime.UtcNow;
		var age = today.Year - request.birthYear;
		if (today.Month < request.birthMonth || (today.Month == request.birthMonth && today.Day < request.birthDay)) age--;
		if (age < 13)
			return Fail(4, "You must be 13 or older.");

		info.BirthMonth = request.birthMonth;
		info.BirthDay = request.birthDay;
		info.BirthYear = request.birthYear;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Get the user's description
	/// </summary>
	/// <response code="400">
	/// 1: User not found.
	/// </response>
	[HttpGet("description")]
	[ProducesResponseType(200, Type = typeof(DescriptionResponse))]
	public async Task<IActionResult> GetDescription()
	{
		var info = await ForSessionAsync();
		if (info == null) return Denied();

		return Ok(new DescriptionResponse { description = info.Description });
	}

	/// <summary>
	/// Update the user's description
	/// </summary>
	/// <response code="400">
	/// 1: User not found.
	/// 4: The description provided is invalid.
	/// </response>
	[HttpPost("description")]
	public async Task<IActionResult> SetDescription([FromBody] DescriptionRequest request)
	{
		var info = await ForSessionAsync();
		if (info == null) return Denied();

		var desc = request.description ?? "";
		if (desc.Length > 1000) return Fail(4, "The description provided is invalid."); // max length
		// profiles are public: the strict version
		var filtered = await _filter.PublicAsync(desc, info.UserId);
		if (filtered == null) return Fail(0, Roblox.TextFilter.Client.TextFilterClient.Unavailable, 503);

		info.Description = filtered;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Get the user's gender
	/// </summary>
	/// <response code="400">
	/// 1: User not found.
	/// </response>
	[HttpGet("gender")]
	[ProducesResponseType(200, Type = typeof(GenderResponse))]
	public async Task<IActionResult> GetGender()
	{
		var info = await ForSessionAsync();
		if (info == null) return Denied();

		return Ok(new GenderResponse { gender = info.Gender });
	}

	/// <summary>
	/// Update the user's gender
	/// </summary>
	/// <response code="400">
	/// 1: User not found.
	/// 6: The gender provided is invalid.
	/// </response>
	[HttpPost("gender")]
	public async Task<IActionResult> SetGender([FromBody] GenderRequest request)
	{
		var info = await ForSessionAsync();
		if (info == null) return Denied();

		if (request.gender == null || request.gender < 1 || request.gender > 3)
			return Fail(6, "The gender provided is invalid."); // spec 6

		info.Gender = request.gender.Value;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

}
