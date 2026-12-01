using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;
using Roblox.Authentication.Client;
using Roblox.ServiceDiscovery;
using Roblox.ServiceDiscovery.Extensions;
using Roblox.ServiceDiscovery.Registrars;
using Roblox.ServiceDiscovery.Resolvers;
using System.Reflection;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.Configure<ApiBehaviorOptions>(o => o.InvalidModelStateResponseFactory = ctx =>
{
	var msg = string.Join(" ", ctx.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
	if (string.IsNullOrWhiteSpace(msg)) msg = "An unexpected error occurred.";
	return new BadRequestObjectResult(new { errors = new[] { new { code = 0, message = msg } } });
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
	c.SupportNonNullableReferenceTypes();
	c.CustomSchemaIds(type => type.FullName);
	var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
	var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);

	c.IncludeXmlComments(xmlPath);
	c.SwaggerDoc("v1", new() { Title = "Presence Api", Version = "v1" });
	c.AddServer(new OpenApiServer
	{
		Url = "presence.rophix.lol"
	});
});
builder.Services.AddScoped<AuthClient>();
builder.Services.AddScoped<Roblox.AccountSettings.Client.PrivacyClient>(); // who can see which server a user is in
builder.Services.AddScoped<Roblox.Presence.Services.PresenceStore>();
builder.Services.AddHostedService<Roblox.Presence.Services.PresenceSweeper>(); // offline pushes when heartbeats stop
builder.Services.AddSingleton<StackExchange.Redis.IConnectionMultiplexer>(_ =>
	StackExchange.Redis.ConnectionMultiplexer.Connect((builder.Configuration["Redis:Configuration"] ?? "127.0.0.1:6379") + ",abortConnect=false")); // active set + realtime publish
builder.Services.AddHttpClient();
builder.Services.AddTransient<IServiceResolver, ConsulServiceResolver>();
builder.Services.AddStackExchangeRedisCache(o =>
o.Configuration = builder.Configuration["Redis:Configuration"] ?? "127.0.0.1:6379"); // presence store
builder.Services.AddServiceDiscovery();

var app = builder.Build();

app.UseSwagger(c =>
{
	c.RouteTemplate = "docs/{documentName}/json";
});

app.UseSwaggerUI(c =>
{
	c.RoutePrefix = "docs";
	c.SwaggerEndpoint("/docs/v1/json", "Presence Api v1");
});

app.UseAuthorization();

app.MapControllers();
app.MapServiceDiscovery();

await app.RunService("presence", "http://127.0.0.1:0");
