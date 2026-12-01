using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Roblox.ServiceDiscovery;

// service to service trust. every service has its own key (Internal:AccessKey, sent as X-Internal-Key on its calls)
// and a list of who may call its internal endpoints (Internal:Callers:{service} = that service's key)
// a request carrying an allowed caller's key gets the header swapped to this service's own key, so the existing
// "header == my key" checks in controllers keep working; any other X-Internal-Key is dropped before routing
// no Callers configured = single shared key mode (only this service's own key is accepted)
public static class InternalTrust
{
	public const string Header = "X-Internal-Key";
	public const string CallerItem = "internalCaller";

	// fixed time, length leak only
	public static bool Same(string? a, string? b)
	{
		if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
		return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
	}

	public static IApplicationBuilder UseInternalTrust(this IApplicationBuilder app)
	{
		var config = app.ApplicationServices.GetRequiredService<IConfiguration>();
		var log = app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger("InternalTrust");
		var own = config["Internal:AccessKey"] ?? "";
		var callers = config.GetSection("Internal:Callers").GetChildren()
			.Where(c => !string.IsNullOrEmpty(c.Value))
			.Select(c => (name: c.Key, key: c.Value!))
			.ToList();
		if (callers.Count == 0 && own != "") callers.Add(("self", own)); // shared key mode
		if (own == "") log.LogWarning("Internal:AccessKey is not set, internal endpoints of this service will refuse every call");

		var tls = InternalTls.Enabled(config);
		return app.Use(async (ctx, next) =>
		{
			// cluster mode: nothing but the health check gets in without a cluster client cert (kestrel already checked the chain)
			if (tls && ctx.Connection.ClientCertificate == null && !ctx.Request.Path.Equals("/internal/health", StringComparison.OrdinalIgnoreCase))
			{
				ctx.Response.StatusCode = 403;
				return;
			}
			var sent = ctx.Request.Headers[Header].ToString();
			if (sent.Length > 0)
			{
				ctx.Request.Headers.Remove(Header);
				string? who = null;
				foreach (var (name, key) in callers)
					if (Same(sent, key)) who = name; // no early exit, same work for every key
				if (who != null && own != "")
				{
					ctx.Request.Headers[Header] = own;
					ctx.Items[CallerItem] = who;
				}
				else log.LogWarning("refused internal key on {Method} {Path} from {Ip}", ctx.Request.Method, ctx.Request.Path, ctx.Connection.RemoteIpAddress);
			}
			await next();
		});
	}
}
