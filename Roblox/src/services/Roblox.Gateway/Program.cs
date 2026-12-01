using Roblox.ServiceDiscovery.Extensions;
using Roblox.Gateway.Localization;
using Roblox.Gateway.Middleware;
using Roblox.Gateway.Routing;
using Roblox.ServiceDiscovery;
using Roblox.ServiceDiscovery.Resolvers;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
// A gateway must relay browser cookies; it must not retain upstream cookies in a
// shared handler and send them on a later, unrelated request.
builder.Services.AddHttpClient("GatewayProxy")
    .ConfigurePrimaryHttpMessageHandler(sp => InternalTls.Apply(new SocketsHttpHandler
    {
        UseCookies = false,
        AllowAutoRedirect = false // relay redirects, never follow
    }, sp.GetRequiredService<IConfiguration>()));
builder.Services.AddInternalHttp(); // cluster tls + https upgrade for service endpoints, same as the services
builder.Services.AddTransient<IServiceResolver, ConsulServiceResolver>();
builder.Services.AddHttpClient();
var routes = builder.Configuration.GetSection("Routes").Get<List<GatewayRoute>>() ?? new();
builder.Services.AddSingleton(routes);
builder.Services.AddSingleton(new Translator(Path.Combine(AppContext.BaseDirectory, "Localization"))); // api text in the visitor's language

var app = builder.Build();
app.UseWebSockets();
app.UseMiddleware<RequestLogger>();
app.UseMiddleware<Cors>();
app.UseMiddleware<SiteFlags>(); // admin panel site flags: maintenance + feature switches
app.UseMiddleware<PresencePing>(); // activity -> online / in studio
app.UseMiddleware<Localizer>();
app.UseMiddleware<RateLimit>(); // 429 on spammy writes (uploads, publish, signup, chat...)
app.UseMiddleware<Router>();

app.Run(builder.Configuration["Gateway:Listen"] ?? "http://127.0.0.1:5000"); // apache on this box proxies *.domain, set Gateway:Listen only if the proxy lives elsewhere
