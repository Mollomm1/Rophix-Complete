using Microsoft.AspNetCore.Mvc;
using Roblox.ClientSettings.Services;

namespace Roblox.ClientSettings.Controllers;

[ApiController]
public class InternalController : ControllerBase
{

	private readonly FlagStore _flags;
	private readonly string _key;

	public InternalController(FlagStore flags, IConfiguration config)
	{
		_flags = flags;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool Open() => !string.IsNullOrEmpty(_key) &&
		string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	private static IActionResult Denied() =>
		new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

	/// <summary>
	/// Replaces the fflag blob for a binary type.
	/// </summary>
	/// <response code="403">
	/// 0: Invalid access key
	/// </response>
	[HttpPut("/i1/flags/{binaryType}")]
	public async Task<IActionResult> SetFlags(string binaryType)
	{
		if (!Open()) return Denied();
		using var reader = new StreamReader(Request.Body);
		var json = await reader.ReadToEndAsync();
		if (!_flags.Save(binaryType, json))
			return BadRequest(new { errors = new[] { new { code = 0, message = "Invalid binary type or JSON." } } });
		return Ok(new { });
	}

	/// <summary>
	/// Flag files with the binary types / bootstrapper apps that read them.
	/// </summary>
	[HttpGet("/i1/flag-files")]
	public IActionResult Files() => !Open() ? Denied() : Ok(new { data = _flags.Files() });

	/// <summary>
	/// One flag file as stored.
	/// </summary>
	[HttpGet("/i1/flag-files/{file}")]
	public IActionResult GetFile(string file)
	{
		if (!Open()) return Denied();
		var text = _flags.ReadFile(file);
		return text == null ? NotFound(new { errors = new[] { new { code = 0, message = "Unknown flag file." } } }) : Content(text, "application/json");
	}

	/// <summary>
	/// Replaces a flag file (json object). The previous content is kept as file.prev.
	/// </summary>
	[HttpPut("/i1/flag-files/{file}")]
	public async Task<IActionResult> PutFile(string file)
	{
		if (!Open()) return Denied();
		using var reader = new StreamReader(Request.Body);
		var json = await reader.ReadToEndAsync();
		return _flags.SaveFile(file, json) switch
		{
			FlagStore.SaveResult.Ok => Ok(new { }),
			FlagStore.SaveResult.UnknownFile => NotFound(new { errors = new[] { new { code = 0, message = "Unknown flag file." } } }),
			_ => BadRequest(new { errors = new[] { new { code = 1, message = "Flags must be a JSON object." } } })
		};
	}
}
