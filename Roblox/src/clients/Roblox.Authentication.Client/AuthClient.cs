using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Roblox.ServiceDiscovery;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Roblox.Authentication.Client;

public class SessionCheck
{
	public long UserId { get; set; }
	public string CsrfToken { get; set; } = "";
	public bool Moderated { get; set; } // only ever true with allowModerated
}

public class AuthClient
{

	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly ILogger<AuthClient> _log;
	private readonly string _key;

	public AuthClient(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, ILogger<AuthClient> log)
	{
		_resolver = resolver;
		_http = http;
		_log = log;
		_key = config["Internal:AccessKey"] ?? "";
	}

	// moderated users fail this unless allowModerated (usermoderation, not-approved page)
	public async Task<SessionCheck?> ValidateSessionAsync(string? cookie, bool allowModerated = false)
	{
		if (string.IsNullOrEmpty(cookie)) return null;

		Service service;
		try { service = await _resolver.GetServiceAsync("auth"); }
		catch (Exception e) { _log.LogWarning(e, "auth resolve failed"); return null; } // see error
		if (!service.Endpoints.Any()) { _log.LogWarning("no auth endpoints"); return null; }

		var ep = service.PickEndpoint();
		using var client = _http.CreateClient();
		client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
		client.DefaultRequestHeaders.Add("X-Internal-Key", _key);

		using var res = await client.PostAsync("/i1/sessions/validate",
			new StringContent(JsonSerializer.Serialize(new { cookie, allowModerated }), Encoding.UTF8, "application/json")); // internal call
		if (!res.IsSuccessStatusCode) { _log.LogWarning("validate got {Status}", (int)res.StatusCode); return null; }

		try
		{
			using var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			var root = body.RootElement;
			return new SessionCheck
			{
				UserId = root.GetProperty("userId").GetInt64(),
				CsrfToken = root.TryGetProperty("csrf", out var c) ? (c.GetString() ?? "") : "",
				Moderated = root.TryGetProperty("moderated", out var m) && m.ValueKind == JsonValueKind.True
			};
		}
		catch (Exception e) { _log.LogWarning(e, "validate parse failed"); return null; }
	}

	// the user a game launch ticket belongs to, without redeeming it (null: bad/expired ticket or a moderated user)
	public async Task<long?> PeekTicketAsync(string? ticket)
	{
		if (string.IsNullOrWhiteSpace(ticket)) return null;
		Service service;
		try { service = await _resolver.GetServiceAsync("auth"); }
		catch (Exception e) { _log.LogWarning(e, "auth resolve failed"); return null; }
		if (!service.Endpoints.Any()) return null;
		var ep = service.PickEndpoint();
		using var client = _http.CreateClient();
		client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
		client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
		using var res = await client.PostAsync("/i1/authentication-tickets/peek",
			new StringContent(JsonSerializer.Serialize(new { ticket }), Encoding.UTF8, "application/json"));
		if (!res.IsSuccessStatusCode) return null;
		try
		{
			using var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			return body.RootElement.GetProperty("userId").GetInt64();
		}
		catch (Exception e) { _log.LogWarning(e, "ticket peek parse failed"); return null; }
	}

}
