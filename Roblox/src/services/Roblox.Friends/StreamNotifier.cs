using System.Net.Http.Json;
using Roblox.ServiceDiscovery;

namespace Roblox.Friends;

// friend request entries in the notification stream (nav bell), best effort
public class StreamNotifier
{
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly ILogger<StreamNotifier> _log;
	private readonly string _key;

	public StreamNotifier(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, ILogger<StreamNotifier> log)
	{
		_resolver = resolver;
		_http = http;
		_log = log;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private async Task PostAsync(string path, object body)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync("notifications");
			if (svc == null || !svc.Endpoints.Any()) return;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(10);
			using var req = new HttpRequestMessage(HttpMethod.Post, "http://" + ep.Host + ":" + ep.Port + path) { Content = JsonContent.Create(body) };
			req.Headers.Add("X-Internal-Key", _key);
			using var _ = await client.SendAsync(req);
		}
		catch (Exception e) { _log.LogWarning(e, "notification stream post failed"); }
	}

	// target gets "X sent you a friend request."
	public Task RequestReceivedAsync(long targetId, long senderId, string senderName, string senderDisplayName) =>
		PostAsync("/i1/notifications", new
		{
			userId = targetId, sourceType = "FriendRequestReceived", refId = senderId,
			metadata = new { SenderUserId = senderId, SenderUserName = senderName, SenderDisplayName = senderDisplayName, IsAccepted = false }
		});

	// requester gets "X accepted your friend request.", the accepter's own entry flips to accepted
	public async Task AcceptedAsync(long requesterId, long accepterId, string accepterName, string accepterDisplayName)
	{
		await PostAsync("/i1/notifications", new
		{
			userId = requesterId, sourceType = "FriendRequestAccepted", refId = accepterId,
			metadata = new { AccepterUserId = accepterId, AccepterUserName = accepterName, AccepterDisplayName = accepterDisplayName }
		});
		await PostAsync("/i1/notifications/accepted", new { userId = accepterId, refId = requesterId });
	}

	// declined or cancelled, the card goes away
	public Task RevokeRequestAsync(long targetId, long senderId) =>
		PostAsync("/i1/notifications/revoke", new { userId = targetId, sourceType = "FriendRequestReceived", refId = senderId });
}
