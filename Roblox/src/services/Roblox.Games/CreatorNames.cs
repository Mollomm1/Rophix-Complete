using System.Text.Json;
using Roblox.ServiceDiscovery;
using Roblox.Users.Client;

namespace Roblox.Games;

/// <summary>
/// User / group names for game creators, cached for the request.
/// </summary>
public class CreatorNames
{
	private readonly UsersClient _users;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;
	private readonly Dictionary<string, string> _cache = new();

	public CreatorNames(UsersClient users, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_users = users;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	public async Task<string> GetAsync(long id, string type)
	{
		var k = type + id;
		if (_cache.TryGetValue(k, out var n)) return n;
		n = "";
		try
		{
			if (type == "Group")
			{
				var svc = await _resolver.GetServiceAsync("groups");
				var ep = svc.PickEndpoint();
				using var client = _http.CreateClient();
				using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + "/i1/groups/" + id);
				req.Headers.Add("X-Internal-Key", _key);
				using var res = await client.SendAsync(req);
				if (res.IsSuccessStatusCode)
				{
					using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
					n = doc.RootElement.GetProperty("name").GetString() ?? "";
				}
			}
			else n = (await _users.GetByIdAsync(id))?.Name ?? "";
		}
		catch { } // name lookups never fail the request
		return _cache[k] = n;
	}
}
