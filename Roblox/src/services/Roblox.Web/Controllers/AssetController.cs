using Microsoft.AspNetCore.Mvc;

namespace Roblox.Web.Controllers;

[ApiController]
public class AssetController : Controller
{
	// the gateway on this machine; an instance (staging) has its own port (deploy/cluster.py sets Gateway__Url)
	private static readonly string Gw = (Environment.GetEnvironmentVariable("Gateway__Url") ?? "http://127.0.0.1:5000").TrimEnd('/');

	private readonly IHttpClientFactory _http;

	public AssetController(IHttpClientFactory http)
	{
		_http = http;
	}

	// redirects are followed by hand: assetdelivery answers /v1/asset with a 302 to https://assetdelivery.rophix.lol/...,
	// which an auto-redirect would send back out through apache + tls (and queue behind apache's worker threads)
	private static readonly HttpClient Gateway = new(new SocketsHttpHandler
	{
		AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5)
	}) { Timeout = TimeSpan.FromMinutes(5) };

	// rcc only trusts the bare domain, proxy bytes instead of redirecting.
	// streamed, never buffered: a big place file used to be copied into memory twice before rcc saw the first byte
	private async Task<IActionResult> ProxyAsync(string host, string path)
	{
		var url = Gw + path;
		HttpResponseMessage? res = null;
		for (var hop = 0; hop < 4; hop++)
		{
			using var req = new HttpRequestMessage(HttpMethod.Get, url);
			req.Headers.TryAddWithoutValidation("Host", host);
			req.Headers.TryAddWithoutValidation("Origin", "https://www.rophix.lol");
			// rcc's key lets it load assets still pending review (renders, game servers)
			if (Request.Headers.TryGetValue("accesskey", out var rcc)) req.Headers.TryAddWithoutValidation("accesskey", rcc.ToString());
			res = await Gateway.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, HttpContext.RequestAborted);
			var to = res.Headers.Location;
			if ((int)res.StatusCode is < 300 or >= 400 || to == null) break;
			res.Dispose();
			res = null;
			if (!to.IsAbsoluteUri) to = new Uri(new Uri("https://" + host), to);
			// our own hosts go straight to the gateway, anything else is fetched as is
			if (to.Host == "rophix.lol" || to.Host.EndsWith(".rophix.lol", StringComparison.OrdinalIgnoreCase))
			{
				host = to.Host;
				url = Gw + to.PathAndQuery;
			}
			else
			{
				host = to.Authority;
				url = to.ToString();
			}
		}
		if (res == null || !res.IsSuccessStatusCode)
		{
			res?.Dispose();
			return NotFound("Not Found");
		}
		HttpContext.Response.RegisterForDispose(res);
		if (res.Content.Headers.ContentLength is long len) HttpContext.Response.ContentLength = len;
		var ct = res.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
		return File(await res.Content.ReadAsStreamAsync(HttpContext.RequestAborted), ct);
	}

	/// <summary>
	/// Legacy asset fetch for rcc.
	/// </summary>
	[HttpGet("/asset/")]
	public Task<IActionResult> Asset() =>
		Request.QueryString.HasValue
			// whole query: ?id=, ?assetversionid= (game server gear), &version=, ...
			? ProxyAsync("assetdelivery.rophix.lol", "/v1/asset/" + Request.QueryString)
			: Task.FromResult<IActionResult>(NotFound("Not Found"));

	/// <summary>
	/// InsertService fetch for rcc. Forwards the full query string.
	/// </summary>
	[HttpGet("/v1/asset/")]
	public Task<IActionResult> Insertfetch() =>
		ProxyAsync("assetdelivery.rophix.lol", "/v1/asset/" + Request.QueryString);

	/// <summary>
	/// Avatar appearance for rcc thumbnails.
	/// </summary>
	[HttpGet("/avatar-appearance/{userId}")]
	public Task<IActionResult> Appearance(long userId) =>
		ProxyAsync("avatar.rophix.lol", "/v1/users/" + userId + "/avatar");
}
