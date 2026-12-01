
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Api.Models;
using Roblox.Authentication.Api.Security;
using Roblox.Authentication.Database;
using Roblox.Authentication.Database.Models;
using Roblox.Authentication.Services;
using Roblox.Authentication.Validators;
using Roblox.Users.Client;

namespace Roblox.Authentication.Controllers;

[ApiController]
[Route("/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class SignupController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly UsersClient _users;
    private readonly Roblox.TextFilter.Client.TextFilterClient _filter;
    private readonly DiscordOAuth _discord;
    private readonly ILogger<SignupController> _logger;

    public SignupController(
        AppDbContext db,
        UsersClient users,
        Roblox.TextFilter.Client.TextFilterClient filter,
        DiscordOAuth discord,
        ILogger<SignupController> logger)
    {
        _db = db;
        _users = users;
        _filter = filter;
        _discord = discord;
        _logger = logger;
    }

    private static IActionResult Fail(int code, string message) =>
        new ObjectResult(new
        {
            errors = new[] { new { code, message } }
        })
        {
            StatusCode = 403
        };

    public const int MinimumAge = 13;

    public static int AgeOn(DateTime birthday, DateTime today)
    {
        var age = today.Year - birthday.Year;

        if (today.Month < birthday.Month ||
            (today.Month == birthday.Month && today.Day < birthday.Day))
            age--;

        return age;
    }

    private static bool BadUsername(string? name, out string message)
    {
        message = "";

        if (string.IsNullOrWhiteSpace(name))
        {
            message = "Username is required.";
            return true;
        }

        var v = name;

        if (v.Length < 3 || v.Length > 20)
            message = "Usernames can be 3 to 20 characters long.";
        else if (v[0] == '_' || v[v.Length - 1] == '_')
            message = "Usernames cannot start or end with _.";
        else if (v.Split('_').Length > 2)
            message = "Usernames can have at most one _.";
        else if (!System.Text.RegularExpressions.Regex.IsMatch(
            v, "^[a-zA-Z0-9_]*$"))
            message = "Usernames may only contain letters, numbers, and _.";

        return message.Length > 0;
    }

    /// <summary>
    /// Endpoint for signing up a new user.
    /// </summary>
    [HttpPost("signup")]
    [ProducesResponseType(200)]
    public async Task<IActionResult> Signup([FromBody] SignupRequest request)
    {
        if (request.agreementIds == null)
        {
            return new ObjectResult(new
            {
                errors = new[]
                {
                    new { code = 16, message = "User agreement ids are null." }
                }
            })
            {
                StatusCode = 400
            };
        }

        if (BadUsername(request.username, out var nameMsg))
            return Fail(5, nameMsg);

        var nameOk = await _filter.NameOkAsync(request.username!, 0);

        if (nameOk != true)
        {
            return Fail(
                5,
                nameOk == null
                    ? Roblox.TextFilter.Client.TextFilterClient.Unavailable
                    : Roblox.TextFilter.Client.TextFilterClient.NotAppropriate);
        }

        PasswordValidator.PasswordValidationResult pw;

        try
        {
            pw = PasswordValidator.Validate(
                request.username!,
                request.password);
        }
        catch
        {
            return Fail(7, "Invalid Password.");
        }

        if (!pw.Valid)
        {
            return Fail(pw.Status switch
            {
                PasswordValidationStatus.PasswordSameAsUsernameError => 8,
                PasswordValidationStatus.DumbStringsError => 9,
                _ => 7
            }, pw.Status switch
            {
                PasswordValidationStatus.PasswordSameAsUsernameError =>
                    "Password and Username are same.",
                PasswordValidationStatus.DumbStringsError =>
                    "Password is too simple.",
                _ => "Invalid Password."
            });
        }

        if (request.birthday == null ||
            request.birthday.Value.Year < 1900 ||
            request.birthday.Value > DateTime.UtcNow)
            return Fail(4, "Invalid Birthday.");

        if (AgeOn(request.birthday.Value, DateTime.UtcNow) < MinimumAge)
            return Fail(4, "You must be 13 or older to sign up.");

        if (!string.IsNullOrEmpty(request.email) &&
            !System.Text.RegularExpressions.Regex.IsMatch(
                request.email, "^[^@\\s]+@[^@\\s]+\\.[^@\\s]+$"))
            return Fail(10, "Email is invalid.");

        var username = request.username!;

        InternalUser? existing;

        try
        {
            existing = await _users.GetByUsernameAsync(username);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Username lookup failed.");
            return Fail(0, "An unexpected error occurred.");
        }

        if (existing != null)
            return Fail(6, "Username already taken.");

        // expired pending signups (abandoned at Discord) still hold a password hash
        try
        {
            await _db.SavedStates
                .Where(x => x.ExpiresAt < DateTime.UtcNow)
                .ExecuteDeleteAsync();
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Failed to clean up expired signup states.");
        }

        var signupState = new SavedState
        {
            username = username,
            passwordHash = PasswordHasher.Hash(request.password!),
            gender = request.gender,
            birthday = request.birthday,
            isTosAgreementBoxChecked = request.isTosAgreementBoxChecked,
            email = request.email,
            locale = request.locale,

            assetIds = System.Text.Json.JsonSerializer.Serialize(request.assetIds),
            bodyColorId = request.bodyColorId,
            bodyTypeScale = request.bodyTypeScale,
            headScale = request.headScale,
            heightScale = request.heightScale,
            widthScale = request.widthScale,
            proportionScale = request.proportionScale,

            referralData = System.Text.Json.JsonSerializer.Serialize(request.referralData),
            agreementIds = System.Text.Json.JsonSerializer.Serialize(request.agreementIds)
        };

        _db.SavedStates.Add(signupState);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to save signup state.");
            return Fail(0, "An unexpected error occurred.");
        }

        string discordUrl;

        try
        {
            // the OAuth state is a separate one-use token bound to this browser; the signup id never leaves the server
            discordUrl = await _discord.BeginAsync(Request, Response, DiscordOAuth.KindSignup, signupState.Id, null);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to start Discord signup.");
            await _db.SavedStates.Where(x => x.Id == signupState.Id).ExecuteDeleteAsync();
            return e is Roblox.Discord.Client.DiscordUnavailableException
                ? Fail(0, "Signing up is unavailable right now. Please try again later.") // discord service down / not set up
                : Fail(0, "An unexpected error occurred.");
        }

        return Ok(new
        {
            discordUrl
        });
    }

    /// <summary>
    /// Lua app signup (2021 v2/v3 forms).
    /// </summary>
    [HttpPost("/v2/signup")]
    [HttpPost("/v3/signup")]
    public IActionResult SignupApp([FromBody] SignupRequest request)
    {
        return BadRequest("signup is unavailable in app");
    }
}
