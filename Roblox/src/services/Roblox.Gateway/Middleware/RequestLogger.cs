using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Roblox.Gateway.Middleware;

// one line per request: method, host, path, status, time. never bodies (logins carried passwords into the log and
// every upload got read into memory just to print it), query values that look like secrets masked
public class RequestLogger
{
	private static readonly Regex Secret = new(@"(?i)([?&](?:ticket|token|key|accesskey|password|code|apikey|secret|gameinfo)=)[^&]*", RegexOptions.Compiled);
	private readonly RequestDelegate _next;

	public RequestLogger(RequestDelegate next) => _next = next;

	public async Task InvokeAsync(HttpContext context)
	{
		var sw = Stopwatch.StartNew();
		try { await _next(context); }
		finally
		{
			var q = context.Request.QueryString.HasValue ? Secret.Replace(context.Request.QueryString.Value!, "$1***") : "";
			// rcc sends its registry AccessKey on every call, note it was there (never the value)
			var rcc = context.Request.Headers.ContainsKey("accesskey") ? " [rcc]" : "";
			Console.WriteLine($"[{context.Request.Method}] {context.Request.Host}{context.Request.Path}{q} {context.Response.StatusCode} {sw.ElapsedMilliseconds}ms{rcc}");
		}
	}
}
