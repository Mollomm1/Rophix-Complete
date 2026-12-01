using Roblox.Gateway;
using Roblox.Gateway.Routing;
using Roblox.ServiceDiscovery;
using System.IO.Compression;
using System.Net.WebSockets;

namespace Roblox.Gateway.Middleware;

public class Router
{
    private static readonly HashSet<string> SkipHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Connection", "Keep-Alive", "Proxy-Authenticate", "Proxy-Authorization",
        "TE", "Trailer", "Transfer-Encoding", "Upgrade",
        "X-Forwarded-For", "X-Forwarded-Proto", "X-Forwarded-Host",
        // service keys never come from outside, services talk to each other directly
        "X-Internal-Key",
        // ClientWebSocket makes its own handshake, copying the browser's breaks it
        "Sec-WebSocket-Key", "Sec-WebSocket-Version", "Sec-WebSocket-Extensions", "Sec-WebSocket-Accept"
    };
    private readonly RequestDelegate _next;
    private readonly IServiceResolver _requestService;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly List<GatewayRoute> _routes;

    public Router(RequestDelegate next, IServiceResolver requestService, IHttpClientFactory httpClientFactory, List<GatewayRoute> routes, IConfiguration config)
    {
        _next = next;
        _requestService = requestService;
        _httpClientFactory = httpClientFactory;
        _routes = routes;
        _config = config;
        // host -> its routes, longest path first (same order the old per request linq produced, ties keep config order)
        _byHost = routes.SelectMany(r => r.Hosts.Select(h => (h, r)))
            .GroupBy(x => x.h, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.r).OrderByDescending(r => r.Path?.Length ?? 0).ToArray(), StringComparer.OrdinalIgnoreCase);
    }

    private readonly Dictionary<string, GatewayRoute[]> _byHost;

    private readonly IConfiguration _config;

    public async Task InvokeAsync(HttpContext context)
    {
        var host = context.Request.Host.Host;
        var path = context.Request.Path.Value ?? "/";

        GatewayRoute? route = null;
        if (_byHost.TryGetValue(host, out var candidates))
            foreach (var x in candidates)
                if (string.IsNullOrEmpty(x.Path) || path.StartsWith(x.Path, StringComparison.OrdinalIgnoreCase)) { route = x; break; }

        if (route == null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "text/html; charset=utf-8";

            await context.Response.WriteAsync("""
<html><body><h1>404 File Not Found</h1>
File Not Found <^)))<
</body></html>
""");

            return;
        }

        // internal endpoints are never reachable through the gateway (also // and %2F spellings of them)
        if (IsInternalPath(path) || (route.Rewrite != null && IsInternalPath(route.Rewrite + path.Substring(Math.Min(path.Length, route.Path?.Length ?? 0)))))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync("""{"errors":[{"code":0,"message":"NotFound"}]}""");
            return;
        }

        Service? service;

        try
        {
            service = await _requestService.GetServiceAsync(route.Service);
        }
        catch
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "text/html";
            await context.Response.WriteAsync("""{"errors":[{"code":9009,"message":"No Service Found"}]}""");

            return;
        }

        if (service == null || !service.Endpoints.Any())
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.ContentType = "text/html";
            await context.Response.WriteAsync("""{"errors":[{"code":9009,"message":"No Service Found"}]}""");

            return;
        }

        var proxy = service.PickEndpoint();
        var proxyPath = path;

        if (!string.IsNullOrEmpty(route.Path) && !string.IsNullOrEmpty(route.Rewrite))
            proxyPath = route.Rewrite + path.Substring(route.Path.Length);

        var connector = "http://" + proxy.Host + ":" + proxy.Port + proxyPath + context.Request.QueryString;

        if (context.WebSockets.IsWebSocketRequest)
        {
            await ProxyWebSocket(context, proxy.Host, proxy.Port, proxyPath, _config);
            return;
        }

        using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), connector);

        // the mobile lua app gzips post bodies, services only read plain json
        var encoding = context.Request.Headers.ContentEncoding.ToString();
        var unzip = encoding.Equals("gzip", StringComparison.OrdinalIgnoreCase) || encoding.Equals("deflate", StringComparison.OrdinalIgnoreCase);

        if (unzip)
        {
            var body = new MemoryStream();
            await using (var z = encoding.Equals("gzip", StringComparison.OrdinalIgnoreCase)
                ? (Stream)new GZipStream(context.Request.Body, CompressionMode.Decompress)
                : new ZLibStream(context.Request.Body, CompressionMode.Decompress))
                await z.CopyToAsync(body);
            body.Position = 0;
            request.Content = new StreamContent(body);
        }
        else if (context.Request.ContentLength > 0)
            request.Content = new StreamContent(context.Request.Body);

        foreach (var header in context.Request.Headers)
        {
            if (SkipHeaders.Contains(header.Key))
                continue;
            if (unzip && (header.Key.Equals("Content-Encoding", StringComparison.OrdinalIgnoreCase) || header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)))
                continue;

            if (!request.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray()))
                request.Content?.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
        }

        request.Headers.TryAddWithoutValidation("X-Forwarded-For", RateLimit.ClientIp(context)); // the real visitor (apache appends it last), services log and allowlist on it
        request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", context.Request.Scheme);
        request.Headers.TryAddWithoutValidation("X-Forwarded-Host", context.Request.Host.ToString());

        using var response = await _httpClientFactory.CreateClient("GatewayProxy").SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            context.RequestAborted);

        context.Response.StatusCode = (int)response.StatusCode;

        foreach (var header in response.Headers)
        {
            if (SkipHeaders.Contains(header.Key))
                continue;
            if (string.Equals(header.Key, "Set-Cookie", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var value in header.Value)
                    context.Response.Headers.Append(header.Key, value);

                continue;
            }

            context.Response.Headers[header.Key] = header.Value.ToArray();
        }

        foreach (var header in response.Content.Headers)
        {
            if (SkipHeaders.Contains(header.Key))
                continue;

            context.Response.Headers[header.Key] = header.Value.ToArray();
        }

        await response.Content.CopyToAsync(context.Response.Body);
    }

    public static bool IsInternalPath(string path)
    {
        // what a backend router would see: decoded slashes, empty segments dropped, dot segments ignored
        var p = path.Replace("%2f", "/", StringComparison.OrdinalIgnoreCase).Replace('\\', '/');
        var segs = p.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(s => s != ".").ToList();
        if (segs.Count == 0) return false;
        var first = segs[0].ToLowerInvariant();
        if (first == "i1") return true;
        if (first == "internal") return !(segs.Count == 2 && segs[1].Equals("health", StringComparison.OrdinalIgnoreCase));
        return false;
    }

    private static async Task ProxyWebSocket(HttpContext context, string host, int port, string path, IConfiguration config)
    {
        using var client = new ClientWebSocket();
        var tls = InternalTls.Enabled(config);
        if (tls)
        {
            // cluster: wss with the node cert, server must chain to our ca
            client.Options.ClientCertificates.Add(InternalTls.Cert(config)!);
            client.Options.RemoteCertificateValidationCallback = (_, cert, _, errors) =>
                errors == System.Net.Security.SslPolicyErrors.None || (cert != null && InternalTls.FromOurCa(new System.Security.Cryptography.X509Certificates.X509Certificate2(cert), config));
        }

        foreach (var header in context.Request.Headers)
        {
            if (SkipHeaders.Contains(header.Key))
                continue;

            client.Options.SetRequestHeader(header.Key, header.Value.ToString());
        }

        var uri = new Uri((tls ? "wss://" : "ws://") + host + ":" + port + path + context.Request.QueryString);

        await client.ConnectAsync(uri, context.RequestAborted);

        using var socket = await context.WebSockets.AcceptWebSocketAsync();

        var a = Relay(socket, client, context.RequestAborted);
        var b = Relay(client, socket, context.RequestAborted);

        // one side closing is only half the handshake: wait for the other side's close to come back through,
        // else both sockets are dropped and the android signalr client aborts the app on the failed read
        await Task.WhenAny(a, b);
        await Task.WhenAny(Task.WhenAll(a, b), Task.Delay(TimeSpan.FromSeconds(5)));
    }

    private static async Task Relay(WebSocket from, WebSocket to, CancellationToken token)
    {
        var buffer = new byte[64 * 1024];

        try
        {
            // CloseSent too: after passing one side's close on, the reply still has to be read and sent back
            while (from.State is WebSocketState.Open or WebSocketState.CloseSent)
            {
                var result = await from.ReceiveAsync(buffer, token);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    if (to.State is WebSocketState.Open or WebSocketState.CloseReceived)
                        await to.CloseOutputAsync(result.CloseStatus ?? WebSocketCloseStatus.NormalClosure, result.CloseStatusDescription, token);
                    break;
                }

                if (to.State is WebSocketState.Open or WebSocketState.CloseReceived)
                    await to.SendAsync(
                        new ArraySegment<byte>(buffer, 0, result.Count),
                        result.MessageType,
                        result.EndOfMessage,
                        token);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException) { } // a side dropped, the other gets disposed
    }
}
