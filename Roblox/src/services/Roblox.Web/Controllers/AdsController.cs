using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Roblox.ServiceDiscovery;

namespace Roblox.Web.Controllers;

public record AdModel(int Width, int Height, string BodyClass, string ImageUrl, string? WebpUrl, string Href, string Title, string ReportUrl)
{
	public AdText Text { get; init; } = AdText.En;
}

// ad label, report link, report tooltip
public record AdText(string Ad, string Report, string ReportTitle)
{
	public static readonly AdText En = new("Advertisement", "Report", "click to report an offensive ad");

	// same languages as the site picker, RBXLocale cookie picks
	private static readonly Dictionary<string, AdText> All = new()
	{
		["es_es"] = new("Anuncio", "Denunciar", "haz clic para denunciar un anuncio ofensivo"),
		["fr_fr"] = new("Publicité", "Signaler", "cliquez pour signaler une publicité offensante"),
		["de_de"] = new("Werbung", "Melden", "klicken, um anstößige Werbung zu melden"),
		["pt_br"] = new("Anúncio", "Denunciar", "clique para denunciar um anúncio ofensivo"),
		["it_it"] = new("Pubblicità", "Segnala", "clicca per segnalare una pubblicità offensiva"),
		["ko_kr"] = new("광고", "신고", "불쾌한 광고를 신고하려면 클릭하세요"),
		["ja_jp"] = new("広告", "報告", "不快な広告を報告するにはクリック"),
		["zh_cn"] = new("广告", "举报", "点击举报冒犯性广告"),
		["zh_tw"] = new("廣告", "檢舉", "點擊檢舉冒犯性廣告"),
		["id_id"] = new("Iklan", "Laporkan", "klik untuk melaporkan iklan yang menyinggung"),
		["tr_tr"] = new("Reklam", "Bildir", "rahatsız edici bir reklamı bildirmek için tıkla"),
		["th_th"] = new("โฆษณา", "รายงาน", "คลิกเพื่อรายงานโฆษณาที่ไม่เหมาะสม"),
		["pl_pl"] = new("Reklama", "Zgłoś", "kliknij, aby zgłosić obraźliwą reklamę"),
		["vi_vn"] = new("Quảng cáo", "Báo cáo", "nhấp để báo cáo quảng cáo phản cảm"),
		["ru_ru"] = new("Реклама", "Пожаловаться", "нажмите, чтобы пожаловаться на оскорбительную рекламу"),
		["sk_sk"] = new("Reklama", "Nahlásiť", "kliknite a nahláste urážlivú reklamu"),
		["ro_ro"] = new("Reclamă", "Raportează", "fă clic pentru a raporta o reclamă ofensatoare"),
		["mt_mt"] = new("Reklam", "Irrapporta", "agħfas biex tirrapporta reklam offensiv"),
		["hu_hu"] = new("Hirdetés", "Jelentés", "kattints a sértő hirdetés jelentéséhez"),
	};

	public static AdText For(string? locale) => locale != null && All.TryGetValue(locale.ToLowerInvariant(), out var t) ? t : En;
}

// ad iframes. a running user ad from games (bid weighted), else the default premium ad. games being down or slow
// never blanks the slot, it just gets the default
[Route("/user-sponsorship")]
public class AdsController : Controller
{
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public AdsController(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static readonly (int w, int h)[] Sizes = { (0, 0), (728, 90), (160, 600), (300, 250) };

	private async Task<JsonElement?> PickAsync(int size)
	{
		try
		{
			using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(800));
			var svc = await _resolver.GetServiceAsync("games");
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + "/i1/user-ads/pick?size=" + size);
			req.Headers.Add("X-Internal-Key", _key);
			using var res = await client.SendAsync(req, cts.Token);
			if (res.StatusCode != System.Net.HttpStatusCode.OK) return null; // 204 = no running ad
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(cts.Token));
			return doc.RootElement.Clone();
		}
		catch { return null; } // games down / slow
	}

	[HttpGet("{id:int}")]
	public async Task<IActionResult> Ad(int id, [FromQuery] string? theme)
	{
		if (id < 1 || id > 3) id = 3;
		var dark = string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase); // iframe cant see the site theme, page passes it
		var (w, h) = Sizes[id];
		var bodyClass = (id == 1 ? "abp banner" : "abp other") + (dark ? " dark-theme" : " light-theme");
		Response.Headers.CacheControl = "no-store"; // every load is a new pick + impression
		var text = AdText.For(Request.Cookies["RBXLocale"]);
		ViewData["Title"] = text.Ad;
		var ad = await PickAsync(id);
		if (ad is { } a)
			return View(new AdModel(w, h, bodyClass, a.GetProperty("imageUrl").GetString() ?? "", null,
				a.GetProperty("clickUrl").GetString() ?? "/", a.GetProperty("name").GetString() ?? text.Ad, a.GetProperty("reportUrl").GetString() ?? "/abusereport/Asset?id=0") { Text = text });
		// default: premium house ad, webp for browsers that take it, png for the ie11 webview
		var file = "/static/ads/premium-" + w + "x" + h;
		return View(new AdModel(w, h, bodyClass, file + ".png", file + ".webp", "/premium/membership", "Rophix Premium", "/abusereport/Asset?id=0") { Text = text });
	}
}
