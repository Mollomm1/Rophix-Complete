using Microsoft.AspNetCore.Mvc;
using Roblox.AccountInformation.Database;
using Roblox.AccountInformation.Database.Models;

namespace Roblox.AccountInformation.Controllers.Internal.V1;

[ApiController]
[Route("/i1")]
[ApiExplorerSettings(GroupName = "i1")]
public class AccountInfoController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly string _key;

	public AccountInfoController(AppDbContext db, IConfiguration config)
	{
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	public class BirthdateSeed
	{
		public int birthMonth { get; set; }
		public int birthDay { get; set; }
		public int birthYear { get; set; }
		public int? gender { get; set; }
	}

	/// <summary>
	/// Seeds a user's birthdate.
	/// </summary>
	/// <response code="403">
	/// 0: Invalid access key
	/// </response>
	[HttpPost("users/{userId}/birthdate")]
	public async Task<IActionResult> SeedBirthdate(long userId, [FromBody] BirthdateSeed request)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 }; // check key

		if (request.birthMonth < 1 || request.birthMonth > 12 || request.birthYear < 1900)
			return BadRequest(new { errors = new[] { new { code = 4, message = "The birthdate provided is invalid." } } });

		var info = await _db.AccountInfos.FindAsync(userId);
		if (info == null)
		{
			info = new AccountInfo { UserId = userId };
			_db.AccountInfos.Add(info);
		}

		info.BirthMonth = request.birthMonth;
		info.BirthDay = request.birthDay;
		info.BirthYear = request.birthYear;
		if (request.gender >= 1 && request.gender <= 3) info.Gender = request.gender.Value;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Gets a user's description, users api puts it on /v1/users/{id}.
	/// </summary>
	/// <response code="403">
	/// 0: Invalid access key
	/// </response>
	[HttpGet("users/{userId}/description")]
	public async Task<IActionResult> GetDescription(long userId)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

		var info = await _db.AccountInfos.FindAsync(userId);
		return Ok(new { description = info?.Description ?? "" });
	}


	/// <summary>
	/// Gender (1 unknown, 2 male, 3 female) and age in years, -1 when no birthdate. Sponsored ad targeting.
	/// </summary>
	[HttpGet("users/{userId}/demographics")]
	public async Task<IActionResult> Demographics(long userId)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };
		var info = await _db.AccountInfos.FindAsync(userId);
		var age = -1;
		if (info?.BirthYear is int y && info.BirthMonth is int m && info.BirthDay is int d)
		{
			var now = DateTime.UtcNow;
			age = now.Year - y - (now.Month < m || (now.Month == m && now.Day < d) ? 1 : 0);
		}
		return Ok(new { gender = info?.Gender ?? 1, age });
	}
}
