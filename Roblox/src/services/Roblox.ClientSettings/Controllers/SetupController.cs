using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;

namespace Roblox.ClientSettings.Controllers;

/// <summary>
/// setup.rophix.lol: the bootstrappers' deploy files (version, version-x-rbxPkgManifest.txt, version-x-*.zip ...),
/// written by rophix-setup\publish.py. The gateway rewrites setup.rophix.lol/{file} to /setup/{file}.
/// </summary>
[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
public class SetupController : ControllerBase
{
	private static readonly FileExtensionContentTypeProvider Types = new();
	private readonly string _root;

	public SetupController(IConfiguration config, IWebHostEnvironment env)
	{
		_root = Root(config, env);
	}

	// default: rophix-setup\cdn next to the repo, same place the admin panel deploys to
	public static string Root(IConfiguration config, IWebHostEnvironment env) =>
		Path.GetFullPath(config["Setup:Root"] ?? Path.Combine(env.ContentRootPath, "..", "..", "..", "..", "..", "rophix-setup", "cdn"));

	/// <summary>
	/// The 2021 mac launcher's client-version row (mac\client-version.json, written by tools\patch_mac.py --publish):
	/// version = the player's CFBundleShortVersionString (a mismatch reinstalls it every launch), clientVersionUpload =
	/// the mac\version-x-RobloxPlayer.zip hash, bootstrapperVersion = the launcher's own version (so it never self-updates).
	/// </summary>
	public static string? MacClientVersion(string root, string binaryType = "MacPlayer")
	{
		var file = binaryType.Equals("MacPlayer", StringComparison.OrdinalIgnoreCase) ? "client-version.json"
			: binaryType.Equals("MacStudio", StringComparison.OrdinalIgnoreCase) ? "studio-version.json" : null;
		if (file == null) return null;
		var p = Path.Combine(root, "mac", file);
		return System.IO.File.Exists(p) ? System.IO.File.ReadAllText(p) : null;
	}

	/// <summary>
	/// Current version-hash of a product (version = player, versionQTStudio, versionRCCService).
	/// </summary>
	public static string? CurrentVersion(string root, string product)
	{
		var p = Path.Combine(root, product);
		return System.IO.File.Exists(p) ? System.IO.File.ReadAllText(p).Trim() : null;
	}

	/// <summary>
	/// 2021 game page "Download and Install Roblox" / "Download Studio" (hidden iframe on www), now the rophix bootstrappers.
	/// </summary>
	[HttpGet("/install/setup.ashx")]
	public IActionResult PlayerInstaller() => Redirect(Request.Headers.UserAgent.ToString().Contains("Macintosh", StringComparison.OrdinalIgnoreCase)
		&& System.IO.File.Exists(Path.Combine(_root, "mac", "Rophix.zip"))
		? "https://setup.rophix.lol/mac/Rophix.zip" : "https://setup.rophix.lol/RophixPlayerLauncher.exe");

	/// <summary>
	/// 2021 mac launcher: which setup host to download from (host -> weight), else it falls back to its SetupServer.
	/// </summary>
	[HttpGet("/install/GetInstallerCdns.ashx")]
	public IActionResult InstallerCdns() => Ok(new Dictionary<string, int> { ["setup.rophix.lol"] = 100 });

	[HttpGet("/install/setupStudio.ashx")]
	public IActionResult StudioInstaller() => Redirect(Request.Headers.UserAgent.ToString().Contains("Macintosh", StringComparison.OrdinalIgnoreCase)
		&& System.IO.File.Exists(Path.Combine(_root, "mac", "RophixStudio.zip"))
		? "https://setup.rophix.lol/mac/RophixStudio.zip" : "https://setup.rophix.lol/RophixStudioLauncherBeta.exe");

	/// <summary>
	/// The site's Download page: every launcher / app / game-files download that's on setup.rophix.lol right now, with
	/// sizes. Anything not published is left out (null), so the page never links a 404.
	/// </summary>
	[HttpGet("/v1/downloads")]
	public IActionResult Downloads()
	{
		object? File(string rel)
		{
			var p = Path.Combine(_root, rel.Replace('/', Path.DirectorySeparatorChar));
			if (!System.IO.File.Exists(p)) return null;
			return new { url = "https://setup.rophix.lol/" + rel, name = Path.GetFileName(rel), size = new FileInfo(p).Length };
		}
		object? Versioned(string pointer, string suffix) =>
			CurrentVersion(_root, pointer) is { Length: > 0 } v ? File((pointer.StartsWith("mac/") ? "mac/" : "") + v + "-" + suffix) : null;
		string? Number(string row)
		{
			try
			{
				var t = MacClientVersion(_root, row);
				return t == null ? null : System.Text.Json.JsonDocument.Parse(t).RootElement.GetProperty("version").GetString();
			}
			catch { return null; }
		}
		Response.Headers.CacheControl = "no-cache";
		return Ok(new
		{
			version = Number("MacPlayer") ?? "0.461.0.416397",
			windows = new
			{
				player = new { bootstrapper = File("RophixPlayerLauncher.exe"), game = Versioned("version", "RophixGame.zip") },
				studio = new { bootstrapper = File("RophixStudioLauncherBeta.exe"), game = Versioned("versionQTStudio", "RophixStudioGame.zip") }
			},
			mac = new
			{
				player = new { bootstrapper = File("mac/Rophix.zip"), game = Versioned("mac/version", "RobloxPlayer.zip") },
				studio = new { bootstrapper = File("mac/RophixStudio.zip"), game = Versioned("mac/versionStudio", "RobloxStudioApp.zip") }
			},
			android = File("android.apk"),
			ios = File("rophix.ipa"),
			web = "https://play.rophix.lol/"
		});
	}

	// mac\: the 2021 mac launcher's own layout (setup.rbxcdn.com/mac/version-x-RobloxPlayer.zip, Rophix.zip the installer)
	[HttpGet("/setup/mac/{file}")]
	[HttpHead("/setup/mac/{file}")]
	public IActionResult GetMac(string file) => Get(file, "mac");

	[HttpGet("/setup/{file}")]
	[HttpHead("/setup/{file}")]
	public IActionResult Get(string file) => Get(file, null);

	private IActionResult Get(string file, string? sub)
	{
		// flat folder, no paths
		if (string.IsNullOrEmpty(file) || file.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || file.Contains("..") || file.EndsWith(".tmp"))
			return NotFound();
		var path = sub == null ? Path.Combine(_root, file) : Path.Combine(_root, sub, file);
		if (!System.IO.File.Exists(path)) return NotFound();
		if (!Types.TryGetContentType(file, out var type)) type = "application/octet-stream";
		if (file.EndsWith(".txt") || file.EndsWith(".md5") || !file.Contains('.')) type = "text/plain";
		// android only offers to install with the apk type
		if (file.EndsWith(".apk")) type = "application/vnd.android.package-archive";
		// version pointers change, everything else is named by version and never changes
		Response.Headers.CacheControl = file.StartsWith("version-") ? "public, max-age=31536000, immutable" : "no-cache";
		// ios: SideStore / AltStore and the itms-services manifest fetch the unsigned / ad hoc .ipa as plain bytes
		if (file.EndsWith(".ipa")) type = "application/octet-stream";
		if (file.EndsWith(".exe") || file.EndsWith(".apk") || file.EndsWith(".ipa") || file.EndsWith("Game.zip")) Response.Headers.ContentDisposition = "attachment; filename=\"" + (file.StartsWith("version-") ? file[(file.IndexOf('-', 8) + 1)..] : file) + "\"";
		return PhysicalFile(path, type, enableRangeProcessing: true);
	}
}
