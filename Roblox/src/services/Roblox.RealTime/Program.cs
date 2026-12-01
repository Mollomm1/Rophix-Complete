using Roblox.Authentication.Client;
using Roblox.RealTime.Hubs;
using Roblox.RealTime.Services;
using Roblox.ServiceDiscovery;
using Roblox.ServiceDiscovery.Extensions;
using Roblox.ServiceDiscovery.Resolvers;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSignalR(o =>
{
	o.KeepAliveInterval = TimeSpan.FromSeconds(15);
	o.ClientTimeoutInterval = TimeSpan.FromSeconds(40);
});
builder.Services.AddScoped<AuthClient>();
builder.Services.AddHttpClient();
builder.Services.AddTransient<IServiceResolver, ConsulServiceResolver>();
builder.Services.AddServiceDiscovery();
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
	ConnectionMultiplexer.Connect((builder.Configuration["Redis:Configuration"] ?? "127.0.0.1:6379") + ",abortConnect=false"));
builder.Services.AddHostedService<RedisRelay>();
// the gateway answers preflights, this covers direct hits on the service
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
	.WithOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>())
	.AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

var app = builder.Build();

app.UseWebSockets();
app.UseCors();
app.MapHub<NotificationHub>("/notifications");
LegacySignalR.Map(app); // old signalr (clientProtocol=1.4): studio, 2021 client
app.MapServiceDiscovery();

await app.RunService("realtime", "http://127.0.0.1:0");
