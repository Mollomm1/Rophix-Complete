using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;

namespace Roblox.Admin.Controllers;

/// <summary>
/// News tab posts and the chat word filter.
/// </summary>
public class ContentController : AdminBase
{
	private readonly Internal _i;
	private readonly IConfiguration _config;
	private readonly IWebHostEnvironment _env;

	public ContentController(Internal i, IConfiguration config, IWebHostEnvironment env)
	{
		_i = i;
		_config = config;
		_env = env;
	}

	public class NewsBody { public string? subject { get; set; } public string? body { get; set; } }

	[HttpGet("news")]
	[Perm("news.post")]
	public async Task<IActionResult> News() => Pass(await _i.CallAsync("privatemessages", "GET", "/i1/announcements"));

	[HttpPost("news")]
	[Perm("news.post")]
	public async Task<IActionResult> PostNews([FromBody] NewsBody b)
	{
		if (string.IsNullOrWhiteSpace(b.subject) || string.IsNullOrWhiteSpace(b.body)) return Bad("Subject and body are required.");
		return Pass(await _i.CallAsync("privatemessages", "POST", "/i1/announcements", new { senderId = AdminId, subject = b.subject.Trim(), body = b.body.Trim() }));
	}

	[HttpDelete("news/{id:long}")]
	[Perm("news.post")]
	public async Task<IActionResult> DeleteNews(long id) => Pass(await _i.CallAsync("privatemessages", "DELETE", "/i1/announcements/" + id));

	// TextFilter reads Data/blocked-words.txt and reloads it when the file changes
	private string WordsPath => _config["TextFilter:WordsFile"]
		?? Path.GetFullPath(Path.Combine(_env.ContentRootPath, "..", "Roblox.TextFilter", "Data", "blocked-words.txt"));

	[HttpGet("textfilter/words")]
	[Perm("textfilter.edit")]
	public IActionResult Words()
	{
		var path = WordsPath;
		if (!System.IO.File.Exists(path)) return Ok(new { text = "", updated = (DateTime?)null });
		return Ok(new { text = System.IO.File.ReadAllText(path), updated = System.IO.File.GetLastWriteTimeUtc(path) });
	}

	public class WordsBody { public string? text { get; set; } }

	[HttpPut("textfilter/words")]
	[Perm("textfilter.edit")]
	public IActionResult SaveWords([FromBody] WordsBody b)
	{
		var path = WordsPath;
		var old = System.IO.File.Exists(path) ? System.IO.File.ReadAllLines(path) : Array.Empty<string>();
		var text = (b.text ?? "").Replace("\r\n", "\n");
		var lines = text.Split('\n');
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		System.IO.File.WriteAllText(path + ".tmp", string.Join("\r\n", lines));
		System.IO.File.Move(path + ".tmp", path, true);
		Audit(new { added = lines.Except(old).Where(l => l.Trim() != "").Take(500), removed = old.Except(lines).Where(l => l.Trim() != "").Take(500) });
		return Ok(new { lines = lines.Count(l => l.Trim() != "" && !l.TrimStart().StartsWith("#")) });
	}

	public class FilterTestBody { public string? text { get; set; } public bool under13 { get; set; } }

	/// <summary>
	/// Runs text through the live filter like a game server would.
	/// </summary>
	[HttpPost("textfilter/test")]
	[Perm("textfilter.edit")]
	public async Task<IActionResult> Test([FromBody] FilterTestBody b, [FromServices] Roblox.ServiceDiscovery.IServiceResolver resolver, [FromServices] IHttpClientFactory http)
	{
		var svc = await resolver.GetServiceAsync("textfilter");
		if (svc == null || !svc.Endpoints.Any()) return StatusCode(502, new { errors = new[] { new { code = 0, message = "Service unavailable." } } });
		var ep = svc.PickEndpoint();
		using var c = http.CreateClient();
		using var res = await c.PostAsync("http://" + ep.Host + ":" + ep.Port + "/moderation/v2/filtertext?explain=true", new FormUrlEncodedContent(new Dictionary<string, string>
		{
			["text"] = b.text ?? "", ["userId"] = AdminId.ToString(), ["context"] = "1", ["userLocale"] = "en_us", ["gameInstanceID"] = ""
		}));
		return Content(await res.Content.ReadAsStringAsync(), "application/json");
	}
}
