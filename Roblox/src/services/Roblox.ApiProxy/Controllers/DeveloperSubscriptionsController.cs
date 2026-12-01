using Microsoft.AspNetCore.Mvc;

namespace Roblox.ApiProxy.Controllers;

/// <summary>
/// apis developer-subscriptions (studio game settings Monetization). 2021 had these as a beta on top of recurring
/// billing that the economy here doesn't do, so games have none and new ones are refused with a readable message.
/// </summary>
[ApiController]
public class DeveloperSubscriptionsController : ControllerBase
{
	private static IActionResult Unavailable() => new ObjectResult(new { errors = new[] { new { code = 0, message = "Developer subscriptions aren't available yet." } } }) { StatusCode = 403 };

	[HttpGet("/developer-subscriptions/v1/universes/{universeId:long}/plans")]
	public IActionResult Plans(long universeId) => Ok(new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data = Array.Empty<object>() });

	[HttpGet("/developer-subscriptions/v1/universes/plans/check-name-and-description")]
	public IActionResult CheckName([FromQuery] string? name) => Ok(new { isNameModerated = false, isDescriptionModerated = false });

	[HttpPost("/developer-subscriptions/v1/universes/{universeId:long}/plans")]
	public IActionResult Create(long universeId) => Unavailable();

	[HttpPatch("/developer-subscriptions/v1/universes/plans/{planId:long}")]
	public IActionResult Update(long planId) => Unavailable();
}
