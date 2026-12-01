using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Roblox.ServiceDiscovery;

/// <summary>
/// Assets no public api may show yet: the next version of a gift (a roblox item imported for it or a file uploaded
/// for it) until the gift opens and the gift asset takes its content (catalog Gifts table, /i1/gifts/hidden). A few seconds old at most. When catalog can't be reached the last answer stays, and
/// before the first answer it keeps asking on every call instead of caching "nothing hidden".
/// Internal (i1) endpoints are not filtered; callers that serve the public check IsHiddenAsync / FilterAsync.
/// </summary>
public class HiddenAssets
{
	private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(10);
	private static HashSet<long> _ids = new();
	private static DateTime _at = DateTime.MinValue;
	private static bool _loaded;
	private static readonly SemaphoreSlim _lock = new(1, 1);

	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;
	private readonly ILogger<HiddenAssets> _log;

	public HiddenAssets(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, ILogger<HiddenAssets> log)
	{
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
		_log = log;
	}

	public async Task<HashSet<long>> GetAsync()
	{
		if (_loaded && DateTime.UtcNow - _at < Fresh) return _ids;
		await _lock.WaitAsync();
		try
		{
			if (_loaded && DateTime.UtcNow - _at < Fresh) return _ids;
			try
			{
				var svc = await _resolver.GetServiceAsync("catalog");
				if (svc != null && svc.Endpoints.Any())
				{
					var ep = svc.PickEndpoint();
					using var client = _http.CreateClient();
					client.Timeout = TimeSpan.FromSeconds(3);
					using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + "/i1/gifts/hidden");
					req.Headers.Add("X-Internal-Key", _key);
					using var res = await client.SendAsync(req);
					if (res.IsSuccessStatusCode)
					{
						using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
						_ids = doc.RootElement.GetProperty("assetIds").EnumerateArray().Select(x => x.GetInt64()).ToHashSet();
						_at = DateTime.UtcNow;
						_loaded = true;
					}
				}
			}
			catch (Exception e)
			{
				_log.LogDebug("hidden assets refresh failed: {Message}", e.Message);
			}
			if (_loaded && DateTime.UtcNow - _at >= Fresh) _at = DateTime.UtcNow.AddSeconds(-5); // catalog down: keep the old set, retry in 5s
			return _ids;
		}
		finally { _lock.Release(); }
	}

	public async Task<bool> IsHiddenAsync(long assetId) => assetId > 0 && (await GetAsync()).Contains(assetId);

	/// <summary>Drops hidden ids from a list (keeps order).</summary>
	public async Task<List<T>> FilterAsync<T>(IEnumerable<T> rows, Func<T, long> assetId)
	{
		var hidden = await GetAsync();
		return hidden.Count == 0 ? rows.ToList() : rows.Where(r => !hidden.Contains(assetId(r))).ToList();
	}
}
