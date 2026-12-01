using System.Collections.Concurrent;
using System.Text.Json;
using Roblox.ServiceDiscovery;
using Roblox.Users.Client;

namespace Roblox.Chat.Services;

// names for participants + friend checks, cached per request
public class People
{

	private readonly UsersClient _users;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly Dictionary<long, InternalUser?> _seen = new();
	// names barely change, the bar polls every few seconds, dont ask users each time
	private static readonly ConcurrentDictionary<long, (DateTime at, InternalUser? user)> _names = new();
	private static readonly TimeSpan NameTtl = TimeSpan.FromMinutes(2);

	private readonly string _key;

	public People(UsersClient users, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_users = users;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	// team create: can this user edit the place's game (owner, group ManageGroupGames, collaborator), from games
	public async Task<(bool canEdit, long universeId)> CanEditPlaceAsync(long placeId, long userId)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync("games");
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(10);
			using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + "/i1/places/" + placeId + "/canmanage/" + userId);
			req.Headers.Add("X-Internal-Key", _key);
			using var r = await client.SendAsync(req);
			if (!r.IsSuccessStatusCode) return (false, 0);
			using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
			var root = doc.RootElement;
			return (root.TryGetProperty("canEdit", out var e) && e.ValueKind == JsonValueKind.True, root.TryGetProperty("universeId", out var u) ? u.GetInt64() : 0);
		}
		catch { return (false, 0); }
	}

	public async Task<InternalUser?> UserAsync(long id)
	{
		if (_seen.TryGetValue(id, out var u)) return u;
		if (_names.TryGetValue(id, out var hit) && DateTime.UtcNow - hit.at < NameTtl) { _seen[id] = hit.user; return hit.user; }
		try
		{
			u = await _users.GetByIdAsync(id); // deleted accounts come back null
			_names[id] = (DateTime.UtcNow, u);
		}
		catch { u = null; } // lookup failed, dont cache that
		_seen[id] = u;
		return u;
	}

	public async Task<(string name, string display)> NamesAsync(long id)
	{
		var u = await UserAsync(id);
		return u == null ? ("Account Deleted", "Account Deleted") : (u.Name, string.IsNullOrEmpty(u.DisplayName) ? u.Name : u.DisplayName);
	}

	// friends api statuses with the caller's own cookie, same answer the site shows
	public async Task<HashSet<long>> FriendsAmongAsync(string? cookie, long me, IEnumerable<long> ids)
	{
		var list = ids.Where(x => x != me).Distinct().ToList();
		var res = new HashSet<long>();
		if (list.Count == 0 || string.IsNullOrEmpty(cookie)) return res;
		try
		{
			var svc = await _resolver.GetServiceAsync("friends");
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(10);
			using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + "/v1/users/" + me + "/friends/statuses?userIds=" + string.Join(",", list));
			req.Headers.Add("Cookie", ".ROBLOSECURITY=" + cookie);
			using var r = await client.SendAsync(req);
			if (!r.IsSuccessStatusCode) return res;
			using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
			foreach (var x in doc.RootElement.GetProperty("data").EnumerateArray())
				if (x.GetProperty("status").GetString() == "Friends") res.Add(x.GetProperty("id").GetInt64());
		}
		catch { }
		return res;
	}

}
