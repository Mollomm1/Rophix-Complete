using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Roblox.ServiceDiscovery;

namespace Roblox.Gateway.Middleware;

// 2021 presence came from activity: any signed in request marks the user online,
// requests from Roblox Studio (no game client here, so any Roblox UA with a cookie) mark them in studio
public class PresencePing
{
	private static readonly TimeSpan Throttle = TimeSpan.FromSeconds(10);
	private static readonly ConcurrentDictionary<string, DateTime> Last = new();

	private readonly RequestDelegate _next;
	private readonly IServiceProvider _services;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public PresencePing(RequestDelegate next, IServiceProvider services, IHttpClientFactory http, IConfiguration config)
	{
		_next = next;
		_services = services;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	public static bool IsStudio(string ua) =>
		ua.Contains("RobloxStudio", StringComparison.OrdinalIgnoreCase) || ua.StartsWith("Roblox/WinInet", StringComparison.OrdinalIgnoreCase);

	public async Task InvokeAsync(HttpContext context)
	{
		var cookie = context.Request.Cookies[".ROBLOSECURITY"];
		if (!string.IsNullOrEmpty(cookie) && !string.IsNullOrEmpty(_key) && !context.WebSockets.IsWebSocketRequest)
		{
			var studio = IsStudio(context.Request.Headers.UserAgent.ToString());
			if (!studio) { await _next(context); return; } // website heartbeats itself every 10s
			var tag = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cookie))).Substring(0, 24) + (studio ? ":s" : ":w"); // never keep the cookie itself
			var now = DateTime.UtcNow;
			if (!Last.TryGetValue(tag, out var at) || now - at > Throttle)
			{
				Last[tag] = now;
				if (Last.Count > 50000) Last.Clear(); // crude cap
				_ = SendAsync(cookie, studio); // fire and forget, presence must never slow a request
			}
		}
		await _next(context);
	}

	private async Task SendAsync(string cookie, bool studio)
	{
		try
		{
			using var scope = _services.CreateScope();
			var resolver = scope.ServiceProvider.GetRequiredService<IServiceResolver>();
			var svc = await resolver.GetServiceAsync("presence");
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(5);
			client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
			using var res = await client.PostAsync("http://" + ep.Host + ":" + ep.Port + "/i1/presence/ping",
				new StringContent(JsonSerializer.Serialize(new { cookie, studio }), Encoding.UTF8, "application/json"));
		}
		catch { } // presence is best effort
	}
}
