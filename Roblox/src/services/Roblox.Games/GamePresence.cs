using System.Net.Http.Json;
using Roblox.ServiceDiscovery;

namespace Roblox.Games;

/// <summary>
/// Tells presence who is in which game server. RCC reports joins/leaves and its heartbeat lists players.
/// </summary>
public class GamePresence
{
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;
	private readonly ILogger<GamePresence> _log;

	public GamePresence(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, ILogger<GamePresence> log)
	{
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
		_log = log;
	}

	private async Task PostAsync(string path, object body)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync("presence");
			if (svc == null || !svc.Endpoints.Any()) return;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(5);
			using var req = new HttpRequestMessage(HttpMethod.Post, "http://" + ep.Host + ":" + ep.Port + path);
			req.Headers.Add("X-Internal-Key", _key);
			req.Content = JsonContent.Create(body);
			using var res = await client.SendAsync(req);
		}
		catch (Exception e) { _log.LogWarning(e, "presence {Path} failed", path); } // presence never fails a game call
	}

	public Task InGameAsync(IEnumerable<long> userIds, long placeId, long rootPlaceId, long universeId, Guid gameId, string location) =>
		PostAsync("/i1/presence/game", new { userIds = userIds.ToList(), placeId, rootPlaceId, universeId, gameId = gameId.ToString(), location });

	public Task LeftAsync(long userId) => PostAsync("/i1/presence/game/leave", new { userId });
}
