using System.Text;
using System.Text.Json;
using Roblox.ServiceDiscovery;

namespace Roblox.Economy;

// internal calls to other services (with this service's key) and the site flags, for the billing code
public class ServiceCalls
{
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public ServiceCalls(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	public async Task<(int status, JsonDocument? doc)> CallAsync(string service, string method, string path, object? body = null)
	{
		Service? svc;
		try { svc = await _resolver.GetServiceAsync(service); }
		catch { return (0, null); }
		if (svc == null || !svc.Endpoints.Any()) return (0, null);
		var ep = svc.PickEndpoint();
		using var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromSeconds(10);
		using var req = new HttpRequestMessage(new HttpMethod(method), "http://" + ep.Host + ":" + ep.Port + path);
		req.Headers.Add("X-Internal-Key", _key);
		if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
		try
		{
			using var res = await client.SendAsync(req);
			var text = await res.Content.ReadAsStringAsync();
			JsonDocument? doc = null;
			try { if (text.Length > 0) doc = JsonDocument.Parse(text); } catch { }
			return ((int)res.StatusCode, doc);
		}
		catch { return (0, null); }
	}

	// Roblox Premium on or off for a user (premiumfeatures keeps the flag the whole site reads)
	public async Task<bool> SetPremiumAsync(long userId, bool on)
	{
		var (st, doc) = await CallAsync("premiumfeatures", "PUT", "/i1/users/" + userId + "/membership", new { isPremium = on });
		doc?.Dispose();
		return st == 200;
	}

	// site flags (clientsettings, the admin panel's Site flags), a few seconds old at most. A flag is on unless set to "False"
	private static Dictionary<string, string> _flags = new();
	private static DateTime _flagsAt = DateTime.MinValue;

	public async Task<bool> FlagOnAsync(string name)
	{
		if (DateTime.UtcNow - _flagsAt > TimeSpan.FromSeconds(15))
		{
			var (st, doc) = await CallAsync("clientsettings", "GET", "/v2/settings/application/Site");
			using (doc)
			{
				if (st == 200 && doc != null && doc.RootElement.TryGetProperty("applicationSettings", out var s) && s.ValueKind == JsonValueKind.Object)
				{
					_flags = s.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.ToString());
					_flagsAt = DateTime.UtcNow;
				}
			}
		}
		return !_flags.TryGetValue(name, out var v) || !string.Equals(v, "False", StringComparison.OrdinalIgnoreCase);
	}

	// for flags that default to off: only an explicit "True" counts
	public async Task<bool> FlagSetAsync(string name)
	{
		await FlagOnAsync(name);
		return _flags.TryGetValue(name, out var v) && string.Equals(v, "True", StringComparison.OrdinalIgnoreCase);
	}
}
