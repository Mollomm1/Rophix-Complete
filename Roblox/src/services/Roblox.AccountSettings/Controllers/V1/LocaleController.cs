using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Roblox.AccountSettings.Services;
using Roblox.Authentication.Client;

namespace Roblox.AccountSettings.Controllers.V1;

/// <summary>
/// locale.roblox.com user locale (2021 LocaleController): the site language picked in the footer / settings, per account.
/// </summary>
[ApiController]
public class LocaleController : ControllerBase
{
	// the languages the site has translations for (frontend src/i18n LOCALES)
	private static readonly (string locale, string name, string native, string code)[] Languages =
	{
		("en_us", "English", "English", "en"), ("es_es", "Spanish", "Español", "es"), ("fr_fr", "French", "Français", "fr"),
		("de_de", "German", "Deutsch", "de"), ("pt_br", "Portuguese", "Português (Brasil)", "pt"), ("it_it", "Italian", "Italiano", "it"),
		("ko_kr", "Korean", "한국어", "ko"), ("ja_jp", "Japanese", "日本語", "ja"), ("zh_cn", "Chinese (Simplified)", "简体中文", "zh-hans"),
		("zh_tw", "Chinese (Traditional)", "繁體中文", "zh-hant"), ("id_id", "Indonesian", "Bahasa Indonesia", "id"), ("tr_tr", "Turkish", "Türkçe", "tr"),
		("th_th", "Thai", "ภาษาไทย", "th"), ("pl_pl", "Polish", "Polski", "pl"), ("vi_vn", "Vietnamese", "Tiếng Việt", "vi"),
		("ru_ru", "Russian", "Русский", "ru"), ("sk_sk", "Slovak", "Slovenčina", "sk"), ("ro_ro", "Romanian", "Română", "ro"), ("mt_mt", "Maltese", "Malti", "mt"), ("hu_hu", "Hungarian", "Magyar", "hu")
	};

	private readonly AuthClient _auth;
	private readonly Privacy _settings;

	public LocaleController(AuthClient auth, Privacy settings)
	{
		_auth = auth;
		_settings = settings;
	}

	private static object Row(string locale)
	{
		var i = Array.FindIndex(Languages, l => l.locale == locale);
		if (i < 0) i = 0;
		var l = Languages[i];
		return new { id = i + 1, locale = l.locale, name = l.name, nativeName = l.native, language = new { id = i == 0 ? 41 : 100 + i, name = l.name, nativeName = l.native, languageCode = l.code } };
	}

	// games can only be translated into these (studio list), others get english ugc
	private static readonly HashSet<string> UgcLocales = new() { "en_us", "es_es", "fr_fr", "de_de", "pt_br", "it_it", "ko_kr", "ja_jp", "zh_cn", "zh_tw", "ru_ru", "tr_tr", "id_id", "pl_pl", "th_th", "vi_vn" };

	private static bool Known(string? locale) => locale != null && Languages.Any(l => l.locale == locale);

	// the lua app has no site js to write RBXLocale, so locale calls hand it over. the gateway translates api text by it
	private void SyncCookie(string locale)
	{
		if (Request.Cookies["RBXLocale"] == locale) return;
		var host = Request.Host.Host;
		var parts = host.Split('.');
		var root = parts.Length >= 2 ? "." + parts[^2] + "." + parts[^1] : host;
		Response.Cookies.Append("RBXLocale", locale, new CookieOptions { Domain = root, Path = "/", MaxAge = TimeSpan.FromDays(365), Secure = true, SameSite = SameSiteMode.Lax });
	}

	/// <summary>
	/// The signed in user's site language (null supportedLocale = never picked, the site goes by the browser).
	/// </summary>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpGet("/v1/locales/user-locale")]
	public async Task<IActionResult> UserLocale()
	{
		var me = (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;
		if (me == null) return StatusCode(401, new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
		var s = await _settings.GetAsync(me.Value);
		if (Known(s.Locale)) SyncCookie(s.Locale!);
		return Ok(new { supportedLocale = s.Locale == null ? null : Row(s.Locale) });
	}

	/// <summary>
	/// Lua app startup: locale for login screens, the rest of the app and game content. Account choice, else the RBXLocale cookie, else english.
	/// </summary>
	[HttpGet("/v1/locales/user-localization-locus-supported-locales")]
	public async Task<IActionResult> Locus()
	{
		var cookie = Request.Cookies["RBXLocale"];
		var locale = Known(cookie) ? cookie! : "en_us";
		var me = (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;
		if (me != null)
		{
			var s = await _settings.GetAsync(me.Value);
			if (Known(s.Locale)) locale = s.Locale!;
		}
		SyncCookie(locale);
		return Ok(new { signupAndLogin = Row(locale), generalExperience = Row(locale), ugc = Row(UgcLocales.Contains(locale) ? locale : "en_us") });
	}

	/// <summary>
	/// Sets the signed in user's site language. Body: { supportedLocaleCode: "de_de" }.
	/// </summary>
	/// <response code="400">1: Invalid locale.</response>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	/// <response code="403">0: Token Validation Failed</response>
	[HttpPost("/v1/locales/set-user-supported-locale")]
	public async Task<IActionResult> SetLocale([FromBody] JsonElement body)
	{
		var s = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		if (s == null) return StatusCode(401, new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
		if (!string.IsNullOrEmpty(s.CsrfToken) && Request.Headers["X-CSRF-TOKEN"].ToString() != s.CsrfToken)
		{
			Response.Headers["x-csrf-token"] = s.CsrfToken;
			return StatusCode(403, new { errors = new[] { new { code = 0, message = "Token Validation Failed" } } });
		}
		var code = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("supportedLocaleCode", out var v) ? v.GetString() : null;
		if (code == null || !Languages.Any(l => l.locale == code)) return BadRequest(new { errors = new[] { new { code = 1, message = "Invalid locale." } } });
		await _settings.EditAsync(s.UserId, x => x.Locale = code);
		SyncCookie(code);
		return Ok(new { success = true });
	}
}
