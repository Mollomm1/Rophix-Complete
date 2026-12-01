using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;
using Roblox.ServiceDiscovery;

namespace Roblox.Presence.Services;

public class PresenceMark
{
	public DateTime LastOnline { get; set; }
	public DateTime LastStudio { get; set; }
	public string Location { get; set; } = "";
	public long PlaceId { get; set; }
	public long RootPlaceId { get; set; }
	public long UniverseId { get; set; }
	public string GameId { get; set; } = "";
	public DateTime LastGame { get; set; } // game server join/heartbeat
	public int LastType { get; set; } // what friends were last told
}

// one place for presence state: redis marks, type rules, change pushes to friends
public class PresenceStore
{
	// website heartbeats every 10s, studio has no heartbeat so it gets longer
	public static readonly TimeSpan WebWindow = TimeSpan.FromSeconds(15);
	public static readonly TimeSpan StudioWindow = TimeSpan.FromMinutes(5);
	public static readonly TimeSpan GameWindow = TimeSpan.FromSeconds(45); // rcc heartbeats every ~10s, a dead server drops out
	public const string ActiveSet = "presence:active"; // users the sweeper watches for expiry
	private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true }; // friends reads lastOnline too

	private readonly IConnectionMultiplexer _redis;
	private readonly IDistributedCache _cache; // marks stay in the cache format friends reads
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly ILogger<PresenceStore> _log;

	private readonly Roblox.AccountSettings.Client.PrivacyClient _privacy;
	private readonly string _key;

	public PresenceStore(IConnectionMultiplexer redis, IDistributedCache cache, IServiceResolver resolver, IHttpClientFactory http, ILogger<PresenceStore> log, IConfiguration config, Roblox.AccountSettings.Client.PrivacyClient privacy)
	{
		_privacy = privacy;
		_key = config["Internal:AccessKey"] ?? "";
		_redis = redis;
		_cache = cache;
		_resolver = resolver;
		_http = http;
		_log = log;
	}

	private static string Key(long userId) => "presence:" + userId;
	private IDatabase Db => _redis.GetDatabase();

	public async Task<PresenceMark?> ReadAsync(long userId)
	{
		try
		{
			var body = await _cache.GetStringAsync(Key(userId));
			return body == null ? null : JsonSerializer.Deserialize<PresenceMark>(body, Json);
		}
		catch { return null; }
	}

	private Task SaveAsync(long userId, PresenceMark mark) =>
		_cache.SetStringAsync(Key(userId), JsonSerializer.Serialize(mark, Json), new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(7) });

	// spec UserPresenceType: 0 Offline, 1 Online, 2 InGame, 3 InStudio
	public static int TypeOf(PresenceMark? mark)
	{
		if (mark == null) return 0;
		var now = DateTime.UtcNow;
		if (now - mark.LastGame < GameWindow) return 2; // in game even with no site open
		if (now - mark.LastStudio < StudioWindow) return 3;
		if (now - mark.LastOnline < WebWindow) return 1;
		return 0;
	}

	// canFollow false (the user's "who can join me" leaves the viewer out): in game, but no place, server or game name
	public static object Shape(long userId, PresenceMark? mark, bool canFollow = true)
	{
		var type = TypeOf(mark);
		if (type == 2 && !canFollow)
			return new { userPresenceType = type, lastLocation = "", placeId = (long?)null, rootPlaceId = (long?)null, gameId = (string?)null, universeId = (long?)null, userId, lastOnline = mark!.LastGame };
		var last = mark == null ? DateTime.MinValue : new[] { mark.LastOnline, mark.LastStudio, mark.LastGame }.Max();
		return new
		{
			userPresenceType = type,
			lastLocation = type == 3 ? "Studio" : type == 2 ? mark!.Location : type == 1 ? "Website" : "",
			placeId = type == 2 ? mark!.PlaceId : (long?)null,
			rootPlaceId = type == 2 ? mark!.RootPlaceId : (long?)null,
			gameId = type == 2 ? mark!.GameId : null,
			universeId = type == 2 ? mark!.UniverseId : (long?)null,
			userId,
			lastOnline = last
		};
	}

	// game server says these users are in its game (join or heartbeat)
	public async Task InGameAsync(long userId, long placeId, long rootPlaceId, long universeId, string gameId, string location)
	{
		var mark = await ReadAsync(userId) ?? new PresenceMark();
		var moved = mark.GameId != gameId;
		mark.LastGame = DateTime.UtcNow;
		mark.PlaceId = placeId;
		mark.RootPlaceId = rootPlaceId;
		mark.UniverseId = universeId;
		mark.GameId = gameId;
		mark.Location = location;
		if (moved) mark.LastType = -1; // new server, friends get the new place even if they already saw in game
		await SettleAsync(userId, mark);
		await Db.SetAddAsync(ActiveSet, userId);
	}

	public async Task LeftGameAsync(long userId)
	{
		var mark = await ReadAsync(userId);
		if (mark == null) return;
		mark.LastGame = DateTime.UtcNow - GameWindow; // expired now, lastOnline still says when they left
		mark.GameId = "";
		await SettleAsync(userId, mark);
	}

	// web heartbeat or studio request
	public async Task TouchAsync(long userId, bool studio)
	{
		var mark = await ReadAsync(userId) ?? new PresenceMark();
		if (studio) mark.LastStudio = DateTime.UtcNow;
		else mark.LastOnline = DateTime.UtcNow;
		await SettleAsync(userId, mark);
		await Db.SetAddAsync(ActiveSet, userId);
	}

	public async Task DisconnectAsync(long userId)
	{
		var mark = await ReadAsync(userId) ?? new PresenceMark();
		mark.LastOnline = DateTime.MinValue;
		await SettleAsync(userId, mark);
	}

	// saves and tells friends when the visible type changed
	public async Task SettleAsync(long userId, PresenceMark mark)
	{
		var type = TypeOf(mark);
		var changed = type != mark.LastType;
		mark.LastType = type;
		await SaveAsync(userId, mark);
		if (changed) await PushAsync(userId, mark);
	}

	private async Task PushAsync(long userId, PresenceMark mark)
	{
		try
		{
			var friends = await FriendIdsAsync(userId);
			if (friends.Count == 0) return;
			// only friends hear this, so every level but NoOne lets them see the server (unknown = hidden)
			var open = TypeOf(mark) != 2 || (await _privacy.FollowMeLevelAsync(userId) is string level && level != "NoOne");
			var payload = JsonSerializer.Serialize(new { userIds = friends, @namespace = "PresenceBulkNotifications", detail = new[] { Shape(userId, mark, open) } });
			await _redis.GetSubscriber().PublishAsync(RedisChannel.Literal("rophix:realtime"), payload);
		}
		catch (Exception e) { _log.LogWarning(e, "presence push failed"); } // pages still poll
	}

	private async Task<List<long>> FriendIdsAsync(long userId)
	{
		var svc = await _resolver.GetServiceAsync("friends");
		var ep = svc.PickEndpoint();
		using var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromSeconds(5);
		client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
		// ids only: the public friends list asks presence about every friend, which looped back here and timed out
		var json = await client.GetStringAsync("http://" + ep.Host + ":" + ep.Port + "/i1/users/" + userId + "/friends");
		using var doc = JsonDocument.Parse(json);
		return doc.RootElement.GetProperty("friendIds").EnumerateArray().Select(x => x.GetInt64()).ToList();
	}

	public async Task<long[]> ActiveAsync() => (await Db.SetMembersAsync(ActiveSet)).Select(v => (long)v).ToArray();
	public Task ForgetAsync(long userId) => Db.SetRemoveAsync(ActiveSet, userId);
}

// marks users offline when their heartbeat stops, so friends hear about it
public class PresenceSweeper : BackgroundService
{
	private readonly IServiceProvider _services;
	public PresenceSweeper(IServiceProvider services) { _services = services; }

	protected override async Task ExecuteAsync(CancellationToken stop)
	{
		while (!stop.IsCancellationRequested)
		{
			try
			{
				using var scope = _services.CreateScope();
				var store = scope.ServiceProvider.GetRequiredService<PresenceStore>();
				foreach (var id in await store.ActiveAsync())
				{
					var mark = await store.ReadAsync(id);
					if (mark == null) { await store.ForgetAsync(id); continue; }
					if (PresenceStore.TypeOf(mark) != mark.LastType) await store.SettleAsync(id, mark);
					if (mark.LastType == 0) await store.ForgetAsync(id);
				}
			}
			catch { } // next tick
			await Task.Delay(TimeSpan.FromSeconds(3), stop);
		}
	}
}
