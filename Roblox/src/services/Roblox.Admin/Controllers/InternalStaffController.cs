using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Whether a user is panel staff, for groups: staff show with the admin icon in the in game player list.
/// </summary>
[ApiController]
public class InternalStaffController : ControllerBase
{
	private readonly AdminStore _store;
	private readonly string _key;

	public InternalStaffController(AdminStore store, IConfiguration config)
	{
		_store = store;
		_key = config["Internal:AccessKey"] ?? "";
	}

	[HttpGet("/i1/staff/{userId:long}")]
	public async Task<IActionResult> Staff(long userId)
	{
		if (string.IsNullOrEmpty(_key) || Request.Headers["X-Internal-Key"].ToString() != _key)
			return StatusCode(403, new { errors = new[] { new { code = 0, message = "Invalid access key" } } });
		var found = await _store.FindAsync(userId);
		return Ok(new { staff = found is { } f && !f.admin.Disabled });
	}
}
