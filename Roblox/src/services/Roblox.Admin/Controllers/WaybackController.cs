using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Wayback machine state for the import page: down means imports use live roblox.
/// </summary>
public class WaybackController : AdminBase
{
	private readonly Wayback _wb;

	public WaybackController(Wayback wb) => _wb = wb;

	[HttpGet("import/wayback")]
	[Perm("assets.import", "users.import", "games.import")]
	public IActionResult Get() => Ok(new
	{
		enabled = _wb.Enabled,
		up = _wb.Up,
		since = _wb.Since
	});
}
