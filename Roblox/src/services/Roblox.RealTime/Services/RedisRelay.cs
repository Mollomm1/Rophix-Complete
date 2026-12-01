using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Roblox.RealTime.Hubs;
using StackExchange.Redis;

namespace Roblox.RealTime.Services;

// services publish { userIds, namespace, detail } on rophix:realtime, this pushes them to the users' sockets
public class RedisRelay : BackgroundService
{

	public const string Channel = "rophix:realtime";

	private readonly IConnectionMultiplexer _redis;
	private readonly IHubContext<NotificationHub> _hub;
	private readonly ILogger<RedisRelay> _log;

	public RedisRelay(IConnectionMultiplexer redis, IHubContext<NotificationHub> hub, ILogger<RedisRelay> log)
	{
		_redis = redis;
		_hub = hub;
		_log = log;
	}

	protected override async Task ExecuteAsync(CancellationToken stop)
	{
		var sub = _redis.GetSubscriber();
		var queue = await sub.SubscribeAsync(RedisChannel.Literal(Channel));
		queue.OnMessage(async msg => {
			try
			{
				using var doc = JsonDocument.Parse(msg.Message.ToString());
				var root = doc.RootElement;
				var ns = root.GetProperty("namespace").GetString() ?? "";
				var detail = root.GetProperty("detail").GetRawText();
				foreach (var id in root.GetProperty("userIds").EnumerateArray())
				{
					await _hub.Clients.Group(NotificationHub.UserGroup(id.GetInt64())).SendAsync("notification", ns, detail, stop);
					await LegacySignalR.NotifyAsync(id.GetInt64(), ns, detail); // studio / 2021 client
				}
			}
			catch (Exception e) { _log.LogWarning(e, "bad realtime message"); }
		});
		try { await Task.Delay(Timeout.Infinite, stop); }
		catch (TaskCanceledException) { }
		await sub.UnsubscribeAsync(RedisChannel.Literal(Channel));
	}

}
