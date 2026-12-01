using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace Roblox.Web.Controllers;

/// <summary>
/// Old www endpoints 2021 studio still calls on the base url.
/// </summary>
[ApiController]
public class StudioController : Controller
{
	// the gateway on this machine; an instance (staging) has its own port (deploy/cluster.py sets Gateway__Url)
	private static readonly string Gw = (Environment.GetEnvironmentVariable("Gateway__Url") ?? "http://127.0.0.1:5000").TrimEnd('/');

	private readonly IHttpClientFactory _http;

	public StudioController(IHttpClientFactory http)
	{
		_http = http;
	}

	// toolbox lives on catalog, forward method/query/body/cookie through the gateway
	private async Task<IActionResult> ForwardAsync(string host)
	{
		using var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromSeconds(30);
		using var req = new HttpRequestMessage(new HttpMethod(Request.Method), Gw + Request.Path + Request.QueryString);
		req.Headers.TryAddWithoutValidation("Host", host);
		if (Request.Headers.TryGetValue("Cookie", out var cookie)) req.Headers.TryAddWithoutValidation("Cookie", cookie.ToString());
		if (!HttpMethods.IsGet(Request.Method))
		{
			using var ms = new MemoryStream();
			await Request.Body.CopyToAsync(ms);
			req.Content = new ByteArrayContent(ms.ToArray());
			req.Content.Headers.TryAddWithoutValidation("Content-Type", Request.ContentType ?? "application/json");
		}
		using var res = await client.SendAsync(req);
		return new ContentResult
		{
			StatusCode = (int)res.StatusCode,
			Content = await res.Content.ReadAsStringAsync(),
			ContentType = res.Content.Headers.ContentType?.ToString() ?? "application/json"
		};
	}

	/// <summary>
	/// 2021 studio toolbox pages and insert tracking, served by catalog.
	/// </summary>
	[HttpGet("/IDE/Toolbox/Items")]
	[HttpPost("/IDE/Toolbox/InsertAsset")]
	[HttpPost("/voting/vote")]
	public Task<IActionResult> Toolbox() => ForwardAsync("catalog.rophix.lol");

	/// <summary>
	/// Browser tracker id for studio/player. No ab tests here, any id works.
	/// </summary>
	[HttpPost("/device/initialize")]
	public IActionResult DeviceInit() => Ok(new { browserTrackerId = Random.Shared.NextInt64(1_000_000_000, 9_999_999_999), appDeviceIdentifier = (string?)null });

	// mobile app startup, html here fails the whole app start
	[HttpGet("/mobileapi/check-app-version")]
	public IActionResult CheckAppVersion() => Content("{\"data\":{\"UpgradeAction\":\"None\"}}", "application/json");

	// users.rophix.lol/v1/users/authenticated for the cookie, null when logged out
	private async Task<(long id, string name, string displayName)?> MeAsync()
	{
		var cookie = Request.Cookies[".ROBLOSECURITY"];
		if (string.IsNullOrEmpty(cookie)) return null;
		try
		{
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(10);
			using var req = new HttpRequestMessage(HttpMethod.Get, Gw + "/v1/users/authenticated");
			req.Headers.TryAddWithoutValidation("Host", "users.rophix.lol");
			req.Headers.TryAddWithoutValidation("Cookie", ".ROBLOSECURITY=" + cookie);
			using var res = await client.SendAsync(req);
			if (!res.IsSuccessStatusCode) return null;
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			var r = doc.RootElement;
			return (r.GetProperty("id").GetInt64(), r.GetProperty("name").GetString() ?? "", r.GetProperty("displayName").GetString() ?? "");
		}
		catch { return null; }
	}

	/// <summary>
	/// Logged in user id as plain text, "null" when logged out. Studio uses it to auth its webkit session.
	/// </summary>
	[HttpGet("/game/GetCurrentUser.ashx")]
	public async Task<IActionResult> CurrentUser()
	{
		var me = await MeAsync();
		return Content(me == null ? "null" : me.Value.id.ToString(), "text/plain");
	}

	/// <summary>
	/// 2021 www account settings json. Studio reads UserId/Name/DisplayName from it for the play test player,
	/// without it the player is "unknown" with userId 0 and the default avatar.
	/// </summary>
	[HttpGet("/my/settings/json")]
	public async Task<IActionResult> SettingsJson()
	{
		var me = await MeAsync();
		if (me == null) return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
		var (id, name, displayName) = me.Value;
		return Ok(new Dictionary<string, object?>
		{
			["ChangeUsernameEnabled"] = true,
			["IsAdmin"] = false,
			["UserId"] = id,
			["Name"] = name,
			["DisplayName"] = displayName,
			["IsEmailOnFile"] = false,
			["IsEmailVerified"] = false,
			["IsPhoneFeatureEnabled"] = false,
			["RobuxRemainingForUsernameChange"] = 0,
			["PreviousUserNames"] = "",
			["UseSuperSafePrivacyMode"] = false,
			["IsSuperSafeModeEnabledForPrivacySetting"] = false,
			["UseSuperSafeChat"] = false,
			["IsAppChatSettingEnabled"] = true,
			["IsGameChatSettingEnabled"] = true,
			["IsAccountPrivacySettingsV2Enabled"] = true,
			["IsSetPasswordNotificationEnabled"] = false,
			["ChangePasswordRequiresTwoStepVerification"] = false,
			["ChangeEmailRequiresTwoStepVerification"] = false,
			["UserEmail"] = null,
			["UserEmailMasked"] = true,
			["UserEmailVerified"] = false,
			["CanHideInventory"] = true,
			["CanTrade"] = true,
			["MissingParentEmail"] = false,
			["IsUpdateEmailSectionShown"] = true,
			["IsUnder13UpdateEmailMessageSectionShown"] = false,
			["IsUserConnectedToFacebook"] = false,
			["IsTwoStepToggleEnabled"] = false,
			["AgeBracket"] = 0,
			["UserAbove13"] = true,
			["ClientIpAddress"] = "",
			["AccountAgeInDays"] = 0,
			["IsOBC"] = false,
			["IsTBC"] = false,
			["IsAnyBC"] = false,
			["IsPremium"] = false,
			["IsBcRenewalMembership"] = false,
			["BcExpireDate"] = "/Date(-0)/",
			["BcRenewalPeriod"] = null,
			["BcLevel"] = null,
			["HasCurrencyOperationError"] = false,
			["CurrencyOperationErrorMessage"] = null,
			["BlockedUsersModel"] = null,
			["Tab"] = null,
			["ChangePassword"] = false,
			["IsAccountPinEnabled"] = false,
			["IsAccountRestrictionsFeatureEnabled"] = false,
			["IsAccountRestrictionsSettingEnabled"] = false,
			["IsAccountSettingsSocialNetworksV2Enabled"] = false,
			["IsUiBootstrapModalV2Enabled"] = true,
			["IsI18nBirthdayPickerInAccountSettingsEnabled"] = true,
			["InApp"] = false,
			["MyAccountSecurityModel"] = null,
			["ApiProxyDomain"] = "https://api.rophix.lol",
			["AccountSettingsApiDomain"] = "https://accountsettings.rophix.lol",
			["AuthDomain"] = "https://auth.rophix.lol",
			["IsDisconnectFbSocialSignOnEnabled"] = true,
			["IsDisconnectXboxEnabled"] = true,
			["NotificationSettingsDomain"] = "https://notifications.rophix.lol",
			["AllowedNotificationSourceTypes"] = Array.Empty<string>(),
			["AllowedReceiverDestinationTypes"] = Array.Empty<string>(),
			["BlacklistedNotificationSourceTypesForMobilePush"] = Array.Empty<string>(),
			["MinimumChromeVersionForPushNotifications"] = 50,
			["PushNotificationsEnabledOnFirefox"] = false,
			["LocaleApiDomain"] = "https://locale.rophix.lol",
			["HasValidPasswordSet"] = true,
			["IsUpdateEmailApiEndpointEnabled"] = true,
			["FastTrackMember"] = null,
			["IsFastTrackAccessible"] = false,
			["HasFreeNameChange"] = false,
			["IsAgeDownEnabled"] = false,
			["IsDisplayNamesEnabled"] = true,
			["IsBirthdateLocked"] = false
		});
	}
}
