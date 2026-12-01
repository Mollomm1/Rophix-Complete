using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Roblox.ServiceDiscovery;

namespace Roblox.ApiProxy.Controllers;

/// <summary>
/// Small things only the 2021 lua app (RobloxPlayerBeta --app) asks for: locale.*, ads.*, a few apis.* extras, package contents.
/// </summary>
[ApiController]
public class AppController : ControllerBase
{
	// the gateway on this machine; an instance (staging) has its own port (deploy/cluster.py sets Gateway__Url)
	private static readonly string Gw = (Environment.GetEnvironmentVariable("Gateway__Url") ?? "http://127.0.0.1:5000").TrimEnd('/');

	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;

	public AppController(IServiceResolver resolver, IHttpClientFactory http)
	{
		_resolver = resolver;
		_http = http;
	}

	// /v1/locales/user-localization-locus-supported-locales (app startup language) lives in accountsettings, it needs the account

	// 2021 roblox languages: games can be translated into these (studio localization tools drops anything else)
	private static readonly (string locale, string name, string native, string code)[] Languages =
	{
		("en_us", "English", "English", "en"), ("es_es", "Spanish", "Español", "es"), ("fr_fr", "French", "Français", "fr"),
		("de_de", "German", "Deutsch", "de"), ("pt_br", "Portuguese", "Português (Brasil)", "pt"), ("it_it", "Italian", "Italiano", "it"),
		("ko_kr", "Korean", "한국어", "ko"), ("ja_jp", "Japanese", "日本語", "ja"), ("zh_cn", "Chinese (Simplified)", "简体中文", "zh-hans"),
		("zh_tw", "Chinese (Traditional)", "繁體中文", "zh-hant"), ("ru_ru", "Russian", "Русский", "ru"), ("tr_tr", "Turkish", "Türkçe", "tr"),
		("id_id", "Indonesian", "Bahasa Indonesia", "id"), ("pl_pl", "Polish", "Polski", "pl"), ("th_th", "Thai", "ภาษาไทย", "th"),
		("vi_vn", "Vietnamese", "Tiếng Việt", "vi"), ("ar_001", "Arabic", "العربية", "ar")
	};

	private static IEnumerable<object> LocaleRows() => Languages.Select((l, i) => (object)new
	{
		id = i + 1, l.locale, l.name, nativeName = l.native,
		language = new { id = i == 0 ? 41 : 100 + i, l.name, nativeName = l.native, languageCode = l.code }
	});

	/// <summary>
	/// Supported locales (game translation languages in studio). Ui languages are in /v1/locales.
	/// </summary>
	[HttpGet("/v1/locales/supported-locales")]
	public IActionResult Supported() => Ok(new { supportedLocales = LocaleRows() });

	// site/app ui languages (frontend LOCALES, accountsettings LocaleController), sk/ro/mt have no game translations
	private static readonly (string locale, string name, string native, string code)[] UiOnly =
	{
		("sk_sk", "Slovak", "Slovenčina", "sk"), ("ro_ro", "Romanian", "Română", "ro"), ("mt_mt", "Maltese", "Malti", "mt"), ("hu_hu", "Hungarian", "Magyar", "hu")
	};

	/// <summary>
	/// Every locale and what it is enabled for: site languages are full ui, studio languages take game translations.
	/// </summary>
	[HttpGet("/v1/locales")]
	public IActionResult Locales()
	{
		var rows = Languages.Select((l, i) => new { l, id = i + 1, ui = l.locale != "ar_001", ugc = true })
			.Concat(UiOnly.Select((l, i) => new { l, id = Languages.Length + i + 1, ui = true, ugc = false }));
		return Ok(new
		{
			data = rows.Select(r => new
			{
				locale = new { r.id, r.l.locale, r.l.name, nativeName = r.l.native, language = new { id = r.id == 1 ? 41 : 99 + r.id, r.l.name, nativeName = r.l.native, languageCode = r.l.code } },
				isEnabledForFullExperience = r.ui, isEnabledForSignupAndLogin = r.ui, isEnabledForInGameUgc = r.ugc
			})
		});
	}

	/// <summary>
	/// Sponsored pages on the app home (ads.*). No ad system here.
	/// </summary>
	[HttpGet("/v1/sponsored-pages")]
	public IActionResult SponsoredPages() => Ok(new { data = Array.Empty<object>() });

	/// <summary>
	/// Sponsored game click tracking.
	/// </summary>
	[HttpPost("/v1/sponsored-games/click")]
	public IActionResult SponsoredClick() => Ok(new { });

	/// <summary>
	/// Game search suggestions while typing. Search itself works, suggestions are just not offered.
	/// </summary>
	[HttpPost("/games-autocomplete/v1/request-suggestion")]
	[HttpGet("/games-autocomplete/v1/request-suggestion")]
	public IActionResult Suggestions() => Ok(new { args = new { }, algorithmName = "", entries = Array.Empty<object>() });

	/// <summary>
	/// Play time limits (timed entertainment allowance). Nobody is limited here.
	/// </summary>
	[HttpGet("/timed-entertainment-allowance/v1/instructions")]
	public IActionResult Allowance() => Ok(new { instructions = Array.Empty<object>() });

	/// <summary>
	/// The app reports it ran a play time instruction.
	/// </summary>
	[HttpPost("/timed-entertainment-allowance/v1/reportExecute")]
	public IActionResult AllowanceReport() => Ok(new { });

	/// <summary>
	/// Screen time messages read receipt.
	/// </summary>
	[HttpPost("/screen-time-api/v1/messages/mark-read")]
	public IActionResult ScreenTimeRead() => Ok(new { });

	/// <summary>
	/// Assets inside an old package (asset type 32). The package file lists them as asset urls.
	/// </summary>
	[HttpGet("/v1/packages/{packageId:long}/assets")]
	public async Task<IActionResult> PackageAssets(long packageId)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync("assetdelivery");
			if (svc == null || !svc.Endpoints.Any()) return StatusCode(503);
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(20);
			var text = await client.GetStringAsync("http://" + ep.Host + ":" + ep.Port + "/v1/asset/?id=" + packageId);
			if (text.StartsWith("<roblox", StringComparison.Ordinal) || text.Length > 64 * 1024)
				return BadRequest(new { errors = new[] { new { code = 1, message = "The asset is not a package." } } });
			var ids = Regex.Matches(text, @"id=(\d+)", RegexOptions.IgnoreCase).Select(m => long.Parse(m.Groups[1].Value)).Distinct().ToList();
			return Ok(new { assetIds = ids });
		}
		catch (HttpRequestException) { return NotFound(new { errors = new[] { new { code = 1, message = "The package does not exist." } } }); }
	}

	// 2022 app experiment layers, every layer gets no experiment (client defaults)
	[HttpPost("/product-experimentation-platform/v1/projects/{projectId:long}/values")]
	public IActionResult ExperimentValues(long projectId, [FromBody] System.Text.Json.JsonElement body)
	{
		var layers = new Dictionary<string, object?>();
		if (body.ValueKind == System.Text.Json.JsonValueKind.Object && body.TryGetProperty("layers", out var l) && l.ValueKind == System.Text.Json.JsonValueKind.Object)
			foreach (var p in l.EnumerateObject())
				layers[p.Name] = new
				{
					experimentName = (string?)null, isAudienceSpecified = false, isAudienceMember = (bool?)null, parameters = new { }, layerName = p.Name,
					userAgent = Request.Headers.UserAgent.ToString(), platformType = "PC", segment = 0, experimentVariant = (string?)null,
					holdoutGroupExperimentName = (string?)null, primaryUnitValue = (string?)null
				};
		return Ok(new { projectId, version = 1, publishedAt = DateTime.UtcNow, layers });
	}

	// ---- 2022 app (0.555) ----

	// home feed: one "Recommended For You" carousel of the popular sort, metadata keyed by universe id
	[HttpPost("/discovery-api/omni-recommendation")]
	public async Task<IActionResult> OmniRecommendation()
	{
		var games = new List<System.Text.Json.JsonElement>();
		try
		{
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(10);
			using var req = new HttpRequestMessage(HttpMethod.Get, Gw + "/v1/games/list?sortToken=Popular&maxRows=40");
			req.Headers.TryAddWithoutValidation("Host", "games.rophix.lol");
			using var res = await client.SendAsync(req);
			using var doc = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			foreach (var g in doc.RootElement.GetProperty("games").EnumerateArray()) games.Add(g.Clone());
		}
		catch { }
		var meta = new Dictionary<string, object>();
		foreach (var g in games)
		{
			var u = g.GetProperty("universeId").GetInt64();
			meta[u.ToString()] = new
			{
				totalUpVotes = g.GetProperty("totalUpVotes").GetInt64(), totalDownVotes = g.GetProperty("totalDownVotes").GetInt64(),
				universeId = u, name = g.GetProperty("name").GetString(), rootPlaceId = g.GetProperty("placeId").GetInt64(),
				description = g.TryGetProperty("gameDescription", out var d) ? d.GetString() : "", playerCount = g.GetProperty("playerCount").GetInt64(),
				primaryMediaAsset = (object?)null, under9 = false, under13 = false, minimumAge = 0, ageRecommendationDisplayName = "",
				isSponsored = false, nativeAdData = "", isShowSponsoredLabel = false
			};
		}
		return Ok(new
		{
			pageToken = (string?)null, requestId = Guid.NewGuid().ToString(),
			sorts = new[]
			{
				new
				{
					topic = "Recommended For You", topicId = 100000003, treatmentType = "Carousel", numberOfRows = 1, nextPageTokenForTopic = (string?)null,
					recommendationList = games.Select(g => new { contentType = "Game", contentId = g.GetProperty("universeId").GetInt64(), contentMetadata = new { Score = "0" } }),
					topicLayoutData = new { }
				}
			},
			contentMetadata = new { Game = meta, CatalogAsset = new { }, CatalogBundle = new { }, RecommendedFriend = new { } }
		});
	}

	[HttpGet("/maintenance-status/v1/alerts/alert-info")]
	public IActionResult AlertInfo() => Ok(new { Text = "", LinkText = "", LinkUrl = "", IsVisible = false });

	[HttpGet("/universal-app-configuration/v1/behaviors/intl-auth-compliance/content")]
	public IActionResult IntlAuthCompliance() => Ok(new { });

	[HttpGet("/account-security-service/v1/prompt-assignments")]
	public IActionResult PromptAssignments() => Ok(Array.Empty<object>());

	[HttpGet("/user-agreements/v1/agreements-resolution/{type}")]
	public IActionResult AgreementsResolution(string type) => Ok(Array.Empty<object>());

	// single layer read, same "no experiment" values as the batch call
	[HttpGet("/product-experimentation-platform/v1/projects/{projectId:long}/layers/{layer}/values")]
	public IActionResult LayerValues(long projectId, string layer) => Ok(new { });
}
