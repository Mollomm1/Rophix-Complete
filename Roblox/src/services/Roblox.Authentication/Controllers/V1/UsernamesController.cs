using Microsoft.AspNetCore.Mvc;
using Roblox.Authentication.Api.Models;
using Roblox.Authentication.Services;
using Roblox.Users.Client;

namespace Roblox.Authentication.Controllers;
[ApiController]
[Route("/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class UsernamesController : ControllerBase
{

	private readonly UsersClient _users;
	private readonly AuthTokenService _tokens;

	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public UsernamesController(UsersClient users, AuthTokenService tokens, Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_filter = filter;
		_users = users;
		_tokens = tokens;
	}

	public class UsernameValidationQuery
	{
		public string? username { get; set; }
		public string? birthday { get; set; }
		public string? context { get; set; }
	}

	private IActionResult Valid() =>
		Ok(new UsernameValidationResponse { code = UsernameValidationStatus.ValidUsername, message = "Username is valid." });

	private IActionResult Invalid(UsernameValidationStatus code, string message) =>
		Ok(new UsernameValidationResponse { code = code, message = message });

	/// <summary>
	/// Checks if a username is valid.
	/// </summary>
	/// <response code="400">
	/// 1: A valid username is required.
	/// 2: A valid birthday or authenticated user is required.
	/// </response>
	[HttpGet("usernames/validate")]
	[HttpGet("/v2/usernames/validate")] // android lua app signup
	public async Task<IActionResult> Validate([FromQuery(Name = "request")] UsernameValidationQuery request)
	{
		if (string.IsNullOrWhiteSpace(request.username))
			return BadRequest(new { errors = new[] { new { code = 1, message = "A valid username is required." } } }); // spec 400

		DateTime birthday = default;
		bool hasBirthday = DateTime.TryParse(request.birthday, out birthday);
		if (!hasBirthday)
		{
			var session = await _tokens.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
			if (session == null)
				return BadRequest(new { errors = new[] { new { code = 2, message = "A valid birthday or authenticated user is required." } } }); // spec 400
		}

		var v = request.username;
		if (v.Length < 3 || v.Length > 20)
			return Invalid(UsernameValidationStatus.InvalidLengthError, "Usernames can be 3 to 20 characters long.");
		if (v[0] == '_' || v[v.Length - 1] == '_')
			return Invalid(UsernameValidationStatus.StartsOrEndsWithUnderscoreError, "Usernames cannot start or end with _.");
		if (v.Split('_').Length > 2)
			return Invalid(UsernameValidationStatus.TooManyUnderscoresError, "Usernames can have at most one _.");
		if (v.Contains(' '))
			return Invalid(UsernameValidationStatus.ContainsSpacesError, "Spaces and special characters are not allowed.");
		if (!System.Text.RegularExpressions.Regex.IsMatch(v, "^[a-zA-Z0-9_]*$"))
			return Invalid(UsernameValidationStatus.InvalidCharactersError, "Usernames may only contain letters, numbers, and _.");
		var nameOk = await _filter.NameOkAsync(v, 0);
		if (nameOk == null) return StatusCode(503, new { errors = new[] { new { code = 0, message = Roblox.TextFilter.Client.TextFilterClient.Unavailable } } });
		if (nameOk == false) return Invalid(UsernameValidationStatus.ModerationError, Roblox.TextFilter.Client.TextFilterClient.NotAppropriate);

		try
		{
			var existing = await _users.GetByUsernameAsync(v); // internal call
			if (existing != null) return Invalid(UsernameValidationStatus.AlreadyInUseError, "This username is already in use.");
		}
		catch { }

		return Valid();
	}

}
