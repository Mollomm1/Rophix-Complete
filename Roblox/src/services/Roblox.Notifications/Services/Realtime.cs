using System.Text.Json;
using StackExchange.Redis;

namespace Roblox.Notifications.Services;

// 2021 NotificationStream signalr events (NewNotification, NotificationsRead...) through roblox.realtime
public class Realtime
{
	private readonly IConnectionMultiplexer _redis;
	private readonly ILogger<Realtime> _log;

	public Realtime(IConnectionMultiplexer redis, ILogger<Realtime> log)
	{
		_redis = redis;
		_log = log;
	}

	public async Task StreamAsync(long userId, string type, string? notificationId = null)
	{
		try
		{
			var payload = JsonSerializer.Serialize(new { userIds = new[] { userId }, @namespace = "NotificationStream", detail = new { Type = type, NotificationId = notificationId } });
			await _redis.GetSubscriber().PublishAsync(RedisChannel.Literal("rophix:realtime"), payload);
		}
		catch (Exception e) { _log.LogWarning(e, "realtime publish failed"); } // the bell refreshes on open anyway
	}
}
