using Roblox.ServiceDiscovery;
using System.Text;
using System.Text.Json;

namespace Roblox.Admin.Services;

/// <summary>
/// Calls other services' internal (i1) endpoints with the shared key.
/// </summary>
public class Internal
{

	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public Internal(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	public record Result(int Status, JsonElement? Body)
	{
		public bool Ok => Status >= 200 && Status < 300;
	}

	public async Task<Result> CallAsync(string service, string method, string path, object? body = null, TimeSpan? timeout = null)
	{
		Service? svc;
		try { svc = await _resolver.GetServiceAsync(service); }
		catch { return new Result(0, null); }
		if (svc == null || !svc.Endpoints.Any()) return new Result(0, null);
		var ep = svc.PickEndpoint();
		using var client = _http.CreateClient();
		client.Timeout = timeout ?? TimeSpan.FromSeconds(30);
		client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
		client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
		using var req = new HttpRequestMessage(new HttpMethod(method), path);
		if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
		try
		{
			using var res = await client.SendAsync(req);
			var text = await res.Content.ReadAsStringAsync();
			JsonElement? json = null;
			if (text.Length > 0)
			{
				try { json = JsonDocument.Parse(text).RootElement.Clone(); } catch { }
			}
			return new Result((int)res.StatusCode, json);
		}
		catch { return new Result(0, null); }
	}

	/// <summary>Raw bytes of an internal GET (stored asset content), null when it isn't there.</summary>
	public async Task<byte[]?> GetBytesAsync(string service, string path, TimeSpan? timeout = null)
	{
		Service? svc;
		try { svc = await _resolver.GetServiceAsync(service); }
		catch { return null; }
		if (svc == null || !svc.Endpoints.Any()) return null;
		var ep = svc.PickEndpoint();
		using var client = _http.CreateClient();
		client.Timeout = timeout ?? TimeSpan.FromSeconds(60);
		client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
		try
		{
			using var res = await client.GetAsync("http://" + ep.Host + ":" + ep.Port + path);
			return res.IsSuccessStatusCode ? await res.Content.ReadAsByteArrayAsync() : null;
		}
		catch { return null; }
	}

	public Task<Result> GetAsync(string service, string path) => CallAsync(service, "GET", path);
	public Task<Result> PostAsync(string service, string path, object? body) => CallAsync(service, "POST", path, body);
}
