using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Roblox.Authentication.Client;
using Roblox.Chat.Database;
using Roblox.Chat.Services;
using Roblox.ServiceDiscovery;
using Roblox.ServiceDiscovery.Extensions;
using Roblox.ServiceDiscovery.Resolvers;
using Roblox.Users.Client;
using StackExchange.Redis;
using System.Reflection;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<AppDbContext>(options =>
{
	options.UseSqlServer(builder.Configuration.GetConnectionString("Default"));
});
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
	c.IncludeXmlComments(Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml"));
	c.SwaggerDoc("v2", new() { Title = "Chat Api v2", Version = "v2" });
	c.AddServer(new OpenApiServer { Url = "chat.rophix.lol" });
});
builder.Services.AddScoped<AuthClient>();
builder.Services.AddScoped<Roblox.AccountSettings.Client.PrivacyClient>(); // privacy + blocks
builder.Services.AddScoped<UsersClient>();
builder.Services.AddScoped<People>();
builder.Services.AddScoped<Realtime>();
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
	ConnectionMultiplexer.Connect((builder.Configuration["Redis:Configuration"] ?? "127.0.0.1:6379") + ",abortConnect=false")); // realtime publishes
builder.Services.AddHttpClient();
builder.Services.AddScoped<Roblox.TextFilter.Client.TextFilterClient>(); // chat, names and descriptions go through textfilter
builder.Services.AddTransient<IServiceResolver, ConsulServiceResolver>();
builder.Services.AddServiceDiscovery();
builder.Services.AddStackExchangeRedisCache(o =>
	o.Configuration = builder.Configuration["Redis:Configuration"] ?? "127.0.0.1:6379"); // typing flags

var app = builder.Build();

app.UseSwagger(c => { c.RouteTemplate = "docs/{documentName}/json"; });
app.UseSwaggerUI(c =>
{
	c.RoutePrefix = "docs";
	c.SwaggerEndpoint("/docs/v2/json", "Chat Api v2");
});

app.UseAuthorization();

app.MapControllers();
app.MapServiceDiscovery();

await app.PrepareDatabaseAsync<AppDbContext>(); // tables on a fresh deploy, auto close off
await app.RunService("chat", "http://127.0.0.1:0");
