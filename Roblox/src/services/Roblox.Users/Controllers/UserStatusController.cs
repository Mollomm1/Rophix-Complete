using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.IdentityModel.Tokens;
using Roblox.ServiceDiscovery;
using Roblox.Users.Api;
using Roblox.Users.Database;
using Roblox.Users.Database.Models;
using Roblox.Web.Responses.Users;
using System.Net;

namespace Roblox.Users.Controllers;
[ApiController]
[Route("/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class UserStatusController : ControllerBase
{
    private readonly ServiceInfo _service;
    private readonly AppDbContext _db;
    private readonly Roblox.Authentication.Client.AuthClient _auth;

    private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

    public UserStatusController(ServiceInfo service, AppDbContext db, Roblox.Authentication.Client.AuthClient auth, Roblox.TextFilter.Client.TextFilterClient filter)
    {
        _filter = filter;
        _service = service;
        _db = db;
        _auth = auth;
    }

    // one status change per 10s per user
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, DateTime> _last = new();

    /// <summary>
    /// Gets a user's status.
    /// </summary>
    /// <param name="userId">
    /// The user id.
    /// </param>
    /// <response code="200">
    /// OK
    /// </response>
    /// <response code="400">
    /// 1: Invalid user
    /// </response>
    [HttpGet("users/{userId}/status")]
    [ProducesResponseType(200, Type = typeof(UserStatusResponse))]
    public async Task<IActionResult> GetUserStatus(long userId)
    {
        var user = await _db.Users.FindAsync(userId);
        if (user == null) return BadRequest(new { errors = new[] { new { code = 1, message = "Invalid user" } } });
        return Ok(new UserStatusResponse { status = user.Status ?? "" });
    }

    /// <summary>
    /// Updates the user's status.
    /// </summary>
    /// <param name="userId">
    /// The user id.
    /// </param>
    /// <response code="200">
    /// OK
    /// </response>
    /// <response code="400">
    /// 2: Invalid request<br />
    /// 3: Blank status
    /// </response>
    /// <response code="401">
    /// 0: Authorization has been denied for this request.
    /// </response>
    /// <response code="403">
    /// 0: Token Validation Failed<br />
    /// 1: Invalid user
    /// </response>
    /// <response code="429">
    /// 4: Floodchecked
    /// </response>
    /// <response code="503">
    /// 5: Service unavailable
    /// </response>
    [HttpPatch("users/{userId}/status")]
    [ProducesResponseType(200, Type= typeof(UserStatusResponse))]
    public async Task<IActionResult> PatchUserStatus(long userId, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] SetUserStatusRequest? request)
    {
        // bad requests
        if (request == null) return BadRequest(new { errors = new[] { new { code = 2, message = "Invalid request" } } });
        if (request.status.IsNullOrEmpty()) return BadRequest(new { errors = new[] { new { code = 3, message = "Blank status" } } });
        if (request.status.Length > 254) return BadRequest(new { errors = new[] { new { code = 2, message = "Invalid request" } } });
        var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
        if (check == null) return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
        if (check.UserId != userId) return StatusCode(403, new { errors = new[] { new { code = 1, message = "Invalid user" } } });
        var now = DateTime.UtcNow;
        if (_last.TryGetValue(userId, out var t) && now - t < TimeSpan.FromSeconds(10))
            return StatusCode(429, new { errors = new[] { new { code = 4, message = "Floodchecked" } } });
        var user = await _db.Users.FindAsync(userId);
        if (user == null) return StatusCode(403, new { errors = new[] { new { code = 1, message = "Invalid user" } } });
        // shown filtered (strict, profiles are public); the audit row keeps what was typed for moderators
        var shown = await _filter.PublicAsync(request.status, userId);
        if (shown == null) return StatusCode(503, new { errors = new[] { new { code = 5, message = Roblox.TextFilter.Client.TextFilterClient.Unavailable } } });
        _last[userId] = now;
        user.Status = shown;
        _db.StatusChanges.Add(new Roblox.Users.Database.Models.Audit.StatusChange { UserId = userId, Status = request.status, ChangedAt = now, Cause = "{self}" });
        await _db.SaveChangesAsync();
        return Ok(new UserStatusResponse { status = user.Status });
    }
}