using Microsoft.Extensions.Primitives;

namespace Roblox.Gateway.Middleware;

public class Cors
{

private readonly RequestDelegate _next;
private readonly string[] _origins;

public Cors(RequestDelegate next, IConfiguration config)
{
_next = next;
_origins = config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
_domain = (config["Site:Domain"] ?? "rophix.lol").ToLowerInvariant();
}

private readonly string _domain;

public async Task InvokeAsync(HttpContext context)
{
var origin = context.Request.Headers.Origin.ToString();
// the admin panel is same-origin only, no other site may read it with credentials
var adminHost = context.Request.Host.Host.StartsWith("admin.", StringComparison.OrdinalIgnoreCase);
var allowed = !adminHost && !string.IsNullOrEmpty(origin) && _origins.Any(o =>
string.Equals(o, origin, StringComparison.OrdinalIgnoreCase));

if (context.Request.Method == "OPTIONS" &&
!StringValues.IsNullOrEmpty(context.Request.Headers.AccessControlRequestMethod))
{
if (!allowed) { context.Response.StatusCode = 403; return; } // block unknown

WriteHeaders(context, origin); // short circuit
context.Response.StatusCode = 204;

var reqHeaders = context.Request.Headers.AccessControlRequestHeaders.ToString();
context.Response.Headers.AccessControlAllowHeaders = string.IsNullOrEmpty(reqHeaders)
? "Content-Type, X-CSRF-TOKEN, Authorization" : reqHeaders;
context.Response.Headers.AccessControlAllowMethods = "GET, POST, PUT, PATCH, DELETE, OPTIONS";
context.Response.Headers.AccessControlMaxAge = "86400";
return;
}

// csrf for everything at once: the session cookie is SameSite=None, so a form post from any site would carry it.
// browsers say where a write comes from (Origin, else Referer), clients / rcc / studio send neither and pass
if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) && !HttpMethods.IsOptions(context.Request.Method))
{
var from = !string.IsNullOrEmpty(origin) ? origin : context.Request.Headers.Referer.ToString();
if (!string.IsNullOrEmpty(from) && !Ours(from))
{
context.Response.StatusCode = 403;
context.Response.ContentType = "application/json";
await context.Response.WriteAsync("""{"errors":[{"code":0,"message":"Token Validation Failed"}]}""");
return;
}
}

if (allowed) WriteHeaders(context, origin); // set before body streams

await _next(context);
return;
}

// https://<domain> or any subdomain of it ("null" origins from sandboxed frames are not ours)
private bool Ours(string url)
{
if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return false;
var host = u.Host.ToLowerInvariant();
return host == _domain || host.EndsWith("." + _domain, StringComparison.Ordinal);
}

private static void WriteHeaders(HttpContext context, string origin)
{
context.Response.Headers.AccessControlAllowOrigin = origin;
context.Response.Headers.AccessControlAllowCredentials = "true";
context.Response.Headers.AccessControlExposeHeaders = "X-CSRF-TOKEN, rbx-authentication-ticket"; // ticket for game launch
context.Response.Headers.Append("Vary", "Origin");
}

}
