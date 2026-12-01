using System.Text.Json;
using StackExchange.Redis;

namespace Roblox.Chat.Services;

// pushes 2021 ChatNotifications events through roblox.realtime (redis channel rophix:realtime)
public class Realtime
{

	private readonly IConnectionMultiplexer _redis;
	private readonly ILogger<Realtime> _log;

	public Realtime(IConnectionMultiplexer redis, ILogger<Realtime> log)
	{
		_redis = redis;
		_log = log;
	}

	// team create conversations go out as CloudEditChatNotifications, the namespace studio's team chat listens on
	public async Task ChatAsync(IEnumerable<long> userIds, object detail, string ns = "ChatNotifications")
	{
		var ids = userIds.Distinct().ToArray();
		if (ids.Length == 0) return;
		try
		{
			var payload = JsonSerializer.Serialize(new { userIds = ids, @namespace = ns, detail });
			await _redis.GetSubscriber().PublishAsync(RedisChannel.Literal("rophix:realtime"), payload);
		}
		catch (Exception e) { _log.LogWarning(e, "realtime publish failed"); } // clients fall back to polling
	}

}
