using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Roblox.Authentication.Client;

namespace Roblox.RealTime.Services;

// old asp.net signalr (protocol 1.4) for studio and the 2021 client: team create chat and in game notifications
// come over this, the website uses the core hub. Only the webSockets transport, server -> client pushes of
// UserNotificationHub.notification(namespace, detail, sequenceNumber), same feed as the core hub.
public static class LegacySignalR
{
	private static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(10);
	// exact key casing: studio's c++ signalr client reads "ConnectionId", "Response" etc case sensitively and
	// aborts the whole process when a key is missing (Results.Json camelCases by default)
	private static readonly JsonSerializerOptions Exact = new() { PropertyNamingPolicy = null };
	// frames: plain \" escapes like asp.net signalr sent, not "
	private static readonly JsonSerializerOptions Frames = new() { PropertyNamingPolicy = null, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

	private class Conn
	{
		public required WebSocket Socket { get; init; }
		public required string Hub { get; init; }
		public SemaphoreSlim Lock { get; } = new(1, 1);
		public long MessageId;
	}

	private static readonly ConcurrentDictionary<long, ConcurrentDictionary<Guid, Conn>> Users = new();

	private static string Base(HttpContext ctx) => ctx.Request.Path.Value!.StartsWith("/notifications/signalr", StringComparison.OrdinalIgnoreCase) ? "/notifications/signalr" : "/notifications";

	private static string HubName(HttpContext ctx)
	{
		// connectionData=[{"Name":"UserNotificationHub"}]
		try
		{
			using var doc = JsonDocument.Parse(ctx.Request.Query["connectionData"].ToString());
			foreach (var h in doc.RootElement.EnumerateArray())
				if (h.TryGetProperty("Name", out var n) || h.TryGetProperty("name", out n)) return n.GetString() ?? "UserNotificationHub";
		}
		catch { }
		return "UserNotificationHub";
	}

	public static void Map(WebApplication app)
	{
		foreach (var b in new[] { "/notifications/signalr", "/notifications" })
		{
			app.MapGet(b + "/negotiate", Negotiate);
			app.MapGet(b + "/connect", Connect);
			app.MapGet(b + "/reconnect", Connect);
			app.MapGet(b + "/start", () => Results.Json(new { Response = "started" }, Exact));
			app.MapGet(b + "/ping", () => Results.Json(new { Response = "pong" }, Exact));
			app.MapMethods(b + "/abort", new[] { "GET", "POST" }, () => Results.Ok());
		}
	}

	// names only (never values): studio's signalr client may not attach the login cookie, this shows what it does send
	private static string What(HttpContext ctx) =>
		"cookies[" + string.Join(",", ctx.Request.Cookies.Keys) + "] headers[" + string.Join(",", ctx.Request.Headers.Keys) + "]";

	private static async Task<IResult> Negotiate(HttpContext ctx, AuthClient auth, ILoggerFactory logs)
	{
		// no 401 here: studio gives up for good on a failed negotiate, the user is resolved on connect
		var session = await auth.ValidateSessionAsync(ctx.Request.Cookies[".ROBLOSECURITY"]);
		if (session == null) logs.CreateLogger("LegacySignalR").LogWarning("legacy signalr negotiate without a session: {What}", What(ctx));
		var id = Guid.NewGuid();
		return Results.Json(new
		{
			Url = Base(ctx), ConnectionToken = id.ToString("N"), ConnectionId = id.ToString(),
			KeepAliveTimeout = 20.0, DisconnectTimeout = 30.0, ConnectionTimeout = 110.0, TryWebSockets = true,
			ProtocolVersion = "1.4", TransportConnectTimeout = 30.0, LongPollDelay = 0.0
		}, Exact);
	}

	private static async Task Connect(HttpContext ctx, AuthClient auth, ILoggerFactory logs)
	{
		var log = logs.CreateLogger("LegacySignalR");
		if (!ctx.WebSockets.IsWebSocketRequest || ctx.Request.Query["transport"] != "webSockets")
		{
			ctx.Response.StatusCode = 400; // longPolling/serverSentEvents not served, clients fall back to retrying sockets
			return;
		}
		var session = await auth.ValidateSessionAsync(ctx.Request.Cookies[".ROBLOSECURITY"]);
		var userId = session?.UserId ?? 0; // 0 = connected but not tied to a user (gets no notifications)
		if (session == null) log.LogWarning("legacy signalr connect without a session: {What}", What(ctx));
		using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
		var conn = new Conn { Socket = socket, Hub = HubName(ctx) };
		var key = Guid.NewGuid();
		Users.GetOrAdd(userId, _ => new()).TryAdd(key, conn);
		log.LogInformation("legacy signalr user {User} connected ({Hub}) ua={Ua}", userId, conn.Hub, ctx.Request.Headers.UserAgent.ToString());
		var opened = DateTime.UtcNow;
		try
		{
			await SendAsync(conn, "{\"C\":\"d-0,0\",\"S\":1,\"M\":[]}"); // init message
			// roblox's realtime announces the subscription right after connecting; studio's heartbeat reads that state
			// (sequence numbers) ~5s in and the process died exactly then without it
			var status = JsonSerializer.Serialize(new { MillisecondsBeforeHandlingReconnect = 0, SequenceNumber = 0, NamespaceSequenceNumbers = new Dictionary<string, long>() }, Frames);
			await SendAsync(conn, JsonSerializer.Serialize(new
			{
				C = "d-" + Interlocked.Increment(ref conn.MessageId),
				M = new[] { new { H = conn.Hub, M = "subscriptionStatus", A = new[] { "Subscribed", status } } }
			}, Frames));
			using var stop = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
			var keepAlive = Task.Run(async () =>
			{
				while (!stop.IsCancellationRequested && socket.State == WebSocketState.Open)
				{
					await Task.Delay(KeepAlive, stop.Token);
					await SendAsync(conn, "{}");
				}
			});
			var buffer = new byte[8192];
			while (socket.State == WebSocketState.Open)
			{
				var r = await socket.ReceiveAsync(buffer, ctx.RequestAborted);
				if (r.MessageType == WebSocketMessageType.Close)
				{
					log.LogInformation("legacy signalr user {User} closed by client: {Status} {Desc} after {Secs:0.0}s", userId, r.CloseStatus, r.CloseStatusDescription, (DateTime.UtcNow - opened).TotalSeconds);
					// answer with our close frame: the android client (websocketpp) gets a failed read without it and
					// the unobserved exception in its signalr task aborts the app right as a game starts
					await CloseAsync(conn, WebSocketCloseStatus.NormalClosure);
					break;
				}
				var text = Encoding.UTF8.GetString(buffer, 0, r.Count);
				log.LogInformation("legacy signalr user {User} sent: {Frame}", userId, text.Length > 400 ? text[..400] : text);
				// hub invocations from the client ({"H","M","A","I"}): nothing to call, ack the id so it doesn't hang
				try
				{
					using var doc = JsonDocument.Parse(text);
					if (doc.RootElement.TryGetProperty("I", out var i)) await SendAsync(conn, JsonSerializer.Serialize(new { I = i.ToString() }));
				}
				catch { }
			}
			stop.Cancel();
			try { await keepAlive; } catch { }
		}
		catch (Exception e) when (e is WebSocketException or OperationCanceledException)
		{
			log.LogInformation("legacy signalr user {User} dropped after {Secs:0.0}s: {Error}", userId, (DateTime.UtcNow - opened).TotalSeconds, e.Message);
		}
		finally
		{
			if (Users.TryGetValue(userId, out var mine)) mine.TryRemove(key, out _);
			await CloseAsync(conn, WebSocketCloseStatus.NormalClosure);
		}
	}

	// finishes the close handshake from either side: Open sends close and waits for theirs, CloseReceived only answers
	private static async Task CloseAsync(Conn c, WebSocketCloseStatus status)
	{
		await c.Lock.WaitAsync();
		try
		{
			using var t = new CancellationTokenSource(TimeSpan.FromSeconds(5));
			if (c.Socket.State == WebSocketState.CloseReceived) await c.Socket.CloseOutputAsync(status, "", t.Token);
			else if (c.Socket.State == WebSocketState.Open) await c.Socket.CloseAsync(status, "", t.Token);
		}
		catch { }
		finally { c.Lock.Release(); }
	}

	private static async Task SendAsync(Conn c, string text)
	{
		await c.Lock.WaitAsync();
		try
		{
			if (c.Socket.State == WebSocketState.Open)
				await c.Socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);
		}
		catch { }
		finally { c.Lock.Release(); }
	}

	// what studio's UserNotificationClient handles: its chat widgets only know NewMessage / NewMessageBySelf, anything
	// else (read receipts, typing, site notifications) is the website's and stays off these connections
	private static bool ForStudio(string ns, string detail)
	{
		if (ns == "ChatPrivacySettingNotifications") return true;
		if (ns is not ("ChatNotifications" or "CloudEditChatNotifications")) return false;
		try
		{
			using var doc = JsonDocument.Parse(detail);
			return doc.RootElement.TryGetProperty("Type", out var t) && t.GetString() is "NewMessage" or "NewMessageBySelf";
		}
		catch { return false; }
	}

	// the redis relay calls this for every notification
	public static async Task NotifyAsync(long userId, string ns, string detail)
	{
		if (!Users.TryGetValue(userId, out var conns) || !ForStudio(ns, detail)) return;
		foreach (var c in conns.Values)
		{
			// strings only: studio's UserNotificationClient reads every arg as a string and aborts the process on a
			// number (the old 3rd sequence arg crashed it right after connecting)
			var msg = JsonSerializer.Serialize(new
			{
				C = "d-" + Interlocked.Increment(ref c.MessageId),
				M = new[] { new { H = c.Hub, M = "notification", A = new[] { ns, detail } } }
			}, Frames);
			await SendAsync(c, msg);
		}
	}
}
