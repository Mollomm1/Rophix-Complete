using Microsoft.AspNetCore.Mvc;

namespace Roblox.Web.Controllers;

/// <summary>
/// 2021 legacy image urls on www (/Thumbs/Avatar.ashx, Head.ashx, Asset.ashx). The thumbnails service has them,
/// send the client there with the same path and query.
/// </summary>
[ApiController]
public class ThumbsController : Controller
{
	[HttpGet("/Thumbs/{name}")]
	public IActionResult Thumbs(string name)
	{
		var host = Request.Host.Host;
		foreach (var p in new[] { "www.", "m.", "web." })
			if (host.StartsWith(p, StringComparison.OrdinalIgnoreCase)) { host = host[p.Length..]; break; }
		return Redirect("https://thumbnails." + host + "/Thumbs/" + Uri.EscapeDataString(name) + Request.QueryString);
	}
}
