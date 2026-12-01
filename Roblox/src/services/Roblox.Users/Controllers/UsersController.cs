using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Roblox.Authentication.Client;
using Roblox.ServiceDiscovery;
using Roblox.Users.Api;
using Roblox.Users.Database;
using Roblox.Users.Database.Models;
using Roblox.Users.Services;
using Roblox.Web.Responses.Users;

namespace Roblox.Users.Controllers;
[ApiController]
[Route("/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class UsersController : ControllerBase
{
    private readonly ServiceInfo _service;
    private readonly AppDbContext _db;
    private readonly AuthClient _auth;
    private readonly Roblox.AccountInformation.Client.AccountInfoClient _info;
    private readonly IDistributedCache _cache;

    private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

    public UsersController(ServiceInfo service, AppDbContext db, AuthClient auth, Roblox.AccountInformation.Client.AccountInfoClient info, IDistributedCache cache,
        Roblox.TextFilter.Client.TextFilterClient filter)
    {
        _filter = filter;
        _cache = cache;
        _service = service;
        _db = db;
        _auth = auth;
        _info = info;
    }

    // usermoderation sets this for terminated accounts, they 404 to everyone
    private async Task<bool> DeletedAsync(long userId)
    {
        try { return await _cache.GetStringAsync("deleted:" + userId) != null; }
        catch { return false; }
    }

    /// <summary>
    /// Gets the minimal authenticated user.
    /// </summary>
    /// <response code="200">
    /// OK
    /// </response>
    /// <response code="401">
    /// 0: Authorization has been denied for this request.
    /// </response>
    /// <summary>
    /// Searches for users by keyword (2021: exact name first, then name/display name matches).
    /// </summary>
    /// <response code="400">
    /// 5: The keyword was filtered.
    /// 6: The keyword is too short.
    /// </response>
    [HttpGet("users/search")]
    public async Task<IActionResult> Search([FromQuery] string? keyword, [FromQuery] int? limit, [FromQuery] string? cursor)
    {
        var kw = (keyword ?? "").Trim();
        if (kw.Length < 3) return BadRequest(new { errors = new[] { new { code = 6, message = "The keyword is too short." } } });
        var take = limit is 10 or 25 or 50 or 100 ? limit.Value : 10;
        var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
        var rows = await _db.Users.AsNoTracking()
            .Where(u => u.Username.Contains(kw) || (u.DisplayName != null && u.DisplayName.Contains(kw)))
            .OrderByDescending(u => u.Username == kw) // exact match on top
            .ThenByDescending(u => u.Username.StartsWith(kw))
            .ThenBy(u => u.Username)
            .Skip(skip).Take(take + 1)
            .Select(u => new { previousUsernames = new string[0], id = u.Id, name = u.Username, displayName = u.DisplayName ?? u.Username })
            .ToListAsync();
        var live = new List<object>();
        foreach (var r in rows) if (!await DeletedAsync(r.id)) live.Add(r); // deleted accounts dont show up
        return Ok(new
        {
            previousPageCursor = skip > 0 ? Math.Max(0, skip - take).ToString() : null,
            nextPageCursor = rows.Count > take ? (skip + take).ToString() : null,
            data = live.Take(take)
        });
    }

    [HttpGet("users/authenticated")]
    [ProducesResponseType(200, Type = typeof(SkinnyUserResponse))]
    public async Task<IActionResult> GetAuthenticated()
    {
        // punished users still get their identity, the site needs it for the not-approved shell
        var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"], allowModerated: true);
        if (check == null)
            return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

        var user = await _db.Users.FindAsync(check.UserId);
        if (user == null)
            return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

        return Ok(new SkinnyUserResponse { id = user.Id, name = user.Username, displayName = user.DisplayName ?? user.Username });
    }

    // 2022 desktop app startup (UserAppLaunchInfoRequest), 401 sends it to the login screen
    [HttpGet("users/authenticated/app-launch-info")]
    public async Task<IActionResult> AppLaunchInfo()
    {
        var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"], allowModerated: true);
        var user = check == null ? null : await _db.Users.FindAsync(check.UserId);
        if (user == null)
            return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
        return Ok(new
        {
            id = user.Id, name = user.Username, displayName = user.DisplayName ?? user.Username,
            countryCode = "US", isPremium = false, ageBracket = 0, roles = Array.Empty<string>()
        });
    }

    // 2022 UserRoleRequest
    [HttpGet("users/authenticated/roles")]
    public async Task<IActionResult> Roles()
    {
        var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"], allowModerated: true);
        if (check == null)
            return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
        return Ok(new { roles = Array.Empty<string>() });
    }


    /// <summary>
    /// Gets detailed user information by id.
    /// </summary>
    /// <param name="userId">
    /// The user id.
    /// </param>
    /// <response code="200">
    /// OK
    /// </response>
    /// <response code="404">
    /// 3: The user id is invalid.
    /// </response>
    [HttpGet("users/{userId}")]
    [ProducesResponseType(200, Type = typeof(UserResponseV2))]
    public async Task<IActionResult> GetDetailedUser(long userId)
    {
        User? user = await _db.Users.FindAsync(userId);

        if (user == null || await DeletedAsync(userId))
        {
            return NotFound(new
            {
                errors = new[]
                {
                    new
                    {
                        code = 3,
                        message = "The user id is invalid."
                    }
                }
            });
        }

        return Ok(new UserResponseV2
        {
            description = await _info.GetDescriptionAsync(userId), // lives in accountinformation
            created = user.CreatedAt,
            isBanned = false, // terminated accounts 404 above, anything else is not banned to the public
            id = userId,
            name = user.Username,
            displayName = user.DisplayName ?? user.Username
        });
    }

    private static readonly TimeSpan DisplayNameCooldown = TimeSpan.FromDays(7); // once a week like 2021

    // 2021 display name rules, null when ok
    private static (int code, string message)? DisplayNameProblem(string? name)
    {
        var n = (name ?? "").Trim();
        if (n.Length < 3) return (1, "Display name is too short.");
        if (n.Length > 20) return (2, "Display name is too long.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(n, "^[A-Za-z0-9_ ]+$")) return (3, "Display name contains invalid characters.");
        if (n.Contains("  ")) return (4, "Display name has too many spaces in a row.");
        return null;
    }

    // the chat filter's verdict on a display name, null when ok. Fails closed when the filter is down
    private async Task<IActionResult?> ModeratedAsync(string? name, long userId)
    {
        var ok = await _filter.NameOkAsync((name ?? "").Trim(), userId);
        if (ok == null) return StatusCode(503, new { errors = new[] { new { code = 0, message = Roblox.TextFilter.Client.TextFilterClient.Unavailable } } });
        return ok.Value ? null : BadRequest(new { errors = new[] { new { code = 5, message = Roblox.TextFilter.Client.TextFilterClient.NotAppropriate } } });
    }

    private async Task<bool> ThrottledAsync(long userId)
    {
        var since = DateTime.UtcNow - DisplayNameCooldown; // ef cant translate the subtraction
        return await _db.DisplayNameChanges.AnyAsync(x => x.UserId == userId && x.Cause == "DisplayNameChange" && x.ChangedAt > since);
    }

    /// <summary>
    /// Validate a display name for an existing user.
    /// </summary>
    [HttpGet("users/{userId}/display-names/validate")]
    public async Task<IActionResult> ValidateDisplayName(long userId, [FromQuery] string? displayName)
    {
        var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
        if (check == null || check.UserId != userId) return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
        var p = DisplayNameProblem(displayName);
        if (p != null) return BadRequest(new { errors = new[] { new { code = p.Value.code, message = p.Value.message } } });
        if (await ModeratedAsync(displayName, userId) is { } moderated) return moderated;
        if (await ThrottledAsync(userId)) return BadRequest(new { errors = new[] { new { code = 7, message = "Display name updates for this user have been throttled." } } });
        return Ok(new { });
    }

    /// <summary>
    /// Validate a display name for a new user.
    /// </summary>
    [HttpGet("display-names/validate")]
    public async Task<IActionResult> ValidateNewDisplayName([FromQuery] string? displayName)
    {
        var p = DisplayNameProblem(displayName);
        if (p != null) return BadRequest(new { errors = new[] { new { code = p.Value.code, message = p.Value.message } } });
        if (await ModeratedAsync(displayName, 0) is { } moderated) return moderated;
        return Ok(new { });
    }

    public class SetDisplayNameRequest { public string? newDisplayName { get; set; } }

    /// <summary>
    /// Set the display name for the authorized user.
    /// </summary>
    [HttpPatch("users/{userId}/display-names")]
    public async Task<IActionResult> SetDisplayName(long userId, [FromBody] SetDisplayNameRequest r)
    {
        var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
        if (check == null || check.UserId != userId) return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
        if (!string.IsNullOrEmpty(check.CsrfToken) && Request.Headers["X-CSRF-TOKEN"].ToString() != check.CsrfToken)
        {
            Response.Headers["x-csrf-token"] = check.CsrfToken;
            return StatusCode(403, new { errors = new[] { new { code = 0, message = "Token Validation Failed" } } });
        }
        var p = DisplayNameProblem(r.newDisplayName);
        if (p != null) return BadRequest(new { errors = new[] { new { code = p.Value.code, message = p.Value.message } } });
        if (await ModeratedAsync(r.newDisplayName, userId) is { } moderated) return moderated;
        if (await ThrottledAsync(userId)) return BadRequest(new { errors = new[] { new { code = 7, message = "Display name updates for this user have been throttled." } } });
        var user = await _db.Users.FindAsync(userId);
        if (user == null) return NotFound(new { errors = new[] { new { code = 3, message = "The user id is invalid." } } });
        var name = r.newDisplayName!.Trim();
        user.DisplayName = name;
        _db.DisplayNameChanges.Add(new Roblox.Users.Database.Models.Audit.DisplayNameChange { UserId = userId, DisplayName = name, ChangedAt = DateTime.UtcNow, Cause = "DisplayNameChange" });
        await _db.SaveChangesAsync();
        return Ok(new { });
    }

    /// <summary>
    /// Retrieves the username history for a particular user.
    /// </summary>
    [HttpGet("users/{userId}/username-history")]
    public async Task<IActionResult> UsernameHistory(long userId, [FromQuery] int? limit, [FromQuery] string? sortOrder)
    {
        if (await DeletedAsync(userId)) return NotFound(new { errors = new[] { new { code = 3, message = "The user id is invalid." } } });
        var take = limit is 10 or 25 or 50 or 100 ? limit.Value : 10;
        var q = _db.UsernameChanges.Where(x => x.UserId == userId);
        q = string.Equals(sortOrder, "Asc", StringComparison.OrdinalIgnoreCase) ? q.OrderBy(x => x.ChangedAt) : q.OrderByDescending(x => x.ChangedAt);
        var rows = await q.Take(take).Select(x => new { name = x.Username }).ToListAsync();
        return Ok(new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = rows });
    }
}