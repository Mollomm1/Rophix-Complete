using Microsoft.AspNetCore.Mvc;
using Roblox.Discord;
using Roblox.ServiceDiscovery;
using Roblox.ServiceDiscovery.Extensions;
using Roblox.ServiceDiscovery.Resolvers;

// everything that talks to Discord: the OAuth app (its secret) and the bot (its token).
// secrets come from the secret store (rophix.py set-discord), never appsettings.json
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.Configure<ApiBehaviorOptions>(o => o.InvalidModelStateResponseFactory = ctx =>
{
	var msg = string.Join(" ", ctx.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
	if (string.IsNullOrWhiteSpace(msg)) msg = "An unexpected error occurred.";
	return new BadRequestObjectResult(new { errors = new[] { new { code = 0, message = msg } } });
});
builder.Services.AddHttpClient();
builder.Services.AddSingleton<DiscordOAuthApi>();
builder.Services.AddSingleton<DiscordBot>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DiscordBot>());
builder.Services.AddTransient<IServiceResolver, ConsulServiceResolver>();
builder.Services.AddServiceDiscovery();

var app = builder.Build();

app.UseAuthorization();

app.MapControllers();
app.MapServiceDiscovery();

await app.RunService("discord", "http://127.0.0.1:0");
