using Microsoft.AspNetCore.Mvc;
using Roblox.ClientSettings.Services;

namespace Roblox.ClientSettings.Controllers;

[ApiController]
public class ClientSettingsV2Controller : ControllerBase
{

	private readonly FlagStore _flags;
	private readonly string _setupRoot;

	public ClientSettingsV2Controller(FlagStore flags, IConfiguration config, IWebHostEnvironment env)
	{
		_flags = flags;
		_setupRoot = SetupController.Root(config, env);
	}

	// the 2021 mac launchers ask here for MacPlayer / MacStudio: their own rows from mac\*-version.json
	private IActionResult? MacRow(string binaryType) =>
		SetupController.MacClientVersion(_setupRoot, binaryType) is { } mac ? Content(mac, "application/json") : null;

	private const string Version = "version-98e401c3b3a741ff";
	private const string Bootstrapper = "2,1,0,1000000";

	private static IActionResult Missing() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "The binary type is invalid." } } }) { StatusCode = 404 };

	// "version" is compared with the client's own version (2022 app shows "Update required" on a mismatch),
	// so echo what the caller is running (RobloxApp/0.555.1.5550874 in the ua), bootstrappers get the upload hash
	private IActionResult VersionRow() => Ok(new
	{
		version = System.Text.RegularExpressions.Regex.Match(Request.Headers.UserAgent.ToString(), @"RobloxApp/(\d+\.\d+\.\d+\.\d+)") is { Success: true } m ? m.Groups[1].Value : Version,
		clientVersionUpload = Version,
		bootstrapperVersion = Bootstrapper,
		nextClientVersionUpload = Version,
		nextClientVersion = Version
	});

	/// <summary>
	/// Gets the client version for a binary type.
	/// </summary>
	[HttpGet("/v2/client-version/{binaryType}")]
	public IActionResult ClientVersionV2(string binaryType)
	{
		if (!_flags.Known(binaryType)) return Missing();
		return MacRow(binaryType) ?? VersionRow();
	}

	/// <summary>
	/// Gets the client version for a binary type on a channel.
	/// </summary>
	[HttpGet("/v2/client-version/{binaryType}/channel/{channelName}")]
	public IActionResult ClientChannel(string binaryType, string channelName)
	{
		if (!_flags.Known(binaryType)) return Missing();
		if (!string.Equals(channelName, "production", StringComparison.OrdinalIgnoreCase)) return Missing();
		return MacRow(binaryType) ?? VersionRow();
	}

	/// <summary>
	/// Gets the authenticated user's channel.
	/// </summary>
	[HttpGet("/v2/user-channel")]
	public IActionResult UserChannel() => Ok(new { channelName = "production" }); // single channel
}
