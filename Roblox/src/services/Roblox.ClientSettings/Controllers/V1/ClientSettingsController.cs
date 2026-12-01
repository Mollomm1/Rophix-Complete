using Microsoft.AspNetCore.Mvc;
using Roblox.ClientSettings.Services;

namespace Roblox.ClientSettings.Controllers;

[ApiController]
public class ClientSettingsController : ControllerBase
{

	private readonly FlagStore _flags;
	private readonly string _setupRoot;

	public ClientSettingsController(FlagStore flags, IConfiguration config, IWebHostEnvironment env)
	{
		_flags = flags;
		_setupRoot = Path.GetFullPath(config["Setup:Root"] ?? Path.Combine(env.ContentRootPath, "setup"));
		_macRoot = SetupController.Root(config, env);
		_channel = config["Site:Channel"] is { Length: > 0 } c ? c : null; // deploy/cluster.py sets it for an instance
	}

	private readonly string? _channel;
	private readonly string _macRoot;

	// ours until a real build pipeline exists
	private const string Version = "version-98e401c3b3a741ff";
	private const string Bootstrapper = "2,1,0,1000000";

	private static readonly HashSet<string> KnownTypes = new(StringComparer.OrdinalIgnoreCase)
	{
		"WindowsPlayer", "WindowsStudio", "WindowsStudio64",
		"MacPlayer", "MacStudio", "Studio",
		"AndroidApp", "iOSApp", "XboxClient"
	};

	private static IActionResult Missing() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "The binary type is invalid." } } }) { StatusCode = 404 };

	// what rophix-setup\publish.py last published for this binary type, the old constant until something is
	private IActionResult VersionRow(string? binaryType = null)
	{
		var product = binaryType != null && binaryType.StartsWith("WindowsStudio", StringComparison.OrdinalIgnoreCase) ? "versionQTStudio" : "version";
		var v = SetupController.CurrentVersion(_setupRoot, product) ?? Version;
		return Ok(new { version = v, clientVersionUpload = v, bootstrapperVersion = Bootstrapper, nextClientVersionUpload = v, nextClientVersion = v });
	}

	/// <summary>
	/// Gets the client version for a binary type.
	/// </summary>
	[HttpGet("/v1/client-version/{binaryType}")]
	public IActionResult ClientVersionV1(string binaryType)
	{
		if (!KnownTypes.Contains(binaryType)) return Missing();
		if (SetupController.MacClientVersion(_macRoot, binaryType) is { } mac)
			return Content(mac, "application/json");
		return VersionRow(binaryType);
	}

	/// <summary>
	/// Gets the mobile client version.
	/// </summary>
	[HttpGet("/v1/mobile-client-version")]
	public IActionResult MobileVersion([FromQuery] string? appVersion) => Ok(new Dictionary<string, object?>
	{
		["activeVersion"] = appVersion ?? Version,
		["upgradeSource"] = "production",
		["MD5Sum"] = "",
		["data"] = new { }
	});

	/// <summary>
	/// Gets installer CDNs.
	/// </summary>
	[HttpGet("/v1/installer-cdns")]
	public IActionResult InstallerCdns() => Ok(new[]
	{
		new { name = "zegs32", url = "https://setup.rophix.lol/" }
	});

	/// <summary>
	/// Gets the fflag blob for a binary type.
	/// </summary>
	[HttpGet("/v1/flags/{binaryType}")]
	public IActionResult Flags(string binaryType, [FromQuery] string? flagName)
	{
		var blob = _flags.Blob(binaryType);
		if (blob == null) return Missing();
		if (string.IsNullOrEmpty(flagName)) return Content(blob, "application/json");
		try
		{
			using var doc = System.Text.Json.JsonDocument.Parse(blob);
			if (doc.RootElement.TryGetProperty(flagName, out var v))
				return Ok(new { name = flagName, value = v.ToString() });
		}
		catch { }
		return Missing();
	}

	/// <summary>
	/// Gets application settings for the bootstrapper.
	/// </summary>
	[HttpGet("/v1/settings/application")]
	public IActionResult AppSettings([FromQuery] string? applicationName)
	{
		var blob = _flags.AppBlob(applicationName ?? "");
		if (blob == null) return Missing();
		return Content("{\"applicationSettings\":" + blob + "}", "application/json"); // bootstrapper table
	}

	/// <summary>
	/// Same flag sets on the v2 path, unknown apps get the client's built in defaults.
	/// </summary>
	[HttpGet("/v2/settings/application/{applicationName}")]
	public IActionResult AppSettingsV2(string applicationName)
	{
		var blob = _flags.AppBlob(applicationName) ?? "{}";
		if (_channel != null && applicationName.Equals("Site", StringComparison.OrdinalIgnoreCase))
		{
			// a second stack (staging): the site launches that channel's bootstrapper, rophix-player-<channel>:
			if (System.Text.Json.Nodes.JsonNode.Parse(blob) is System.Text.Json.Nodes.JsonObject o)
			{
				o["FStringClientChannel"] = _channel;
				blob = o.ToJsonString();
			}
		}
		return Content("{\"applicationSettings\":" + blob + "}", "application/json");
	}
}
