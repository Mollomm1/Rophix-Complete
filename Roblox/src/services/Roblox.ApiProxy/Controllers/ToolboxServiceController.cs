using Microsoft.AspNetCore.Mvc;

namespace Roblox.ApiProxy.Controllers;

/// <summary>
/// apis.roblox.com/toolbox-service, the 2021 studio toolbox's audio/plugins search. Served by catalog.
/// </summary>
[ApiController]
public class ToolboxServiceController : ControllerBase
{
	// the gateway on this machine; an instance (staging) has its own port (deploy/cluster.py sets Gateway__Url)
	private static readonly string Gw = (Environment.GetEnvironmentVariable("Gateway__Url") ?? "http://127.0.0.1:5000").TrimEnd('/');


	private readonly IHttpClientFactory _http;

	public ToolboxServiceController(IHttpClientFactory http)
	{
		_http = http;
	}

	/// <summary>
	/// Forwards toolbox-service calls (search pages and item details) to catalog.
	/// </summary>
	[HttpGet("/toolbox-service/v1/{**rest}")]
	[HttpPost("/toolbox-service/v1/{**rest}")]
	public async Task<IActionResult> Forward(string rest)
	{
		using var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromSeconds(30);
		using var req = new HttpRequestMessage(new HttpMethod(Request.Method), Gw + Request.Path + Request.QueryString);
		req.Headers.TryAddWithoutValidation("Host", "catalog.rophix.lol");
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
}
