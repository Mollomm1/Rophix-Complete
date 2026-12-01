using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Roblox.AccountInformation.Client;
using Roblox.Authentication.Database;
using Roblox.Authentication.Services;
using Roblox.ServiceDiscovery.Resolvers;
using Roblox.Users.Client;
using Roblox.ConsulKV.Extensions;
using Roblox.ServiceDiscovery;
using Roblox.ServiceDiscovery.Extensions;
using Roblox.ServiceDiscovery.Registrars;
using System;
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
    var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);

    c.IncludeXmlComments(xmlPath);
    c.SwaggerDoc("v1", new() { Title = "Authentication Api v1", Version = "v1" });
    c.SwaggerDoc("v2", new() { Title = "Authentication Api v2", Version = "v2" });
    c.SwaggerDoc("v3", new() { Title = "Authentication Api v3", Version = "v3" });
    c.SwaggerDoc("i1", new() { Title = "Authentication Api i1", Version = "i1" });
    c.AddServer(new OpenApiServer
    {
        Url = "auth.rophix.lol"
    });
});
builder.Services.AddServiceDiscovery();
builder.Services.AddConsulKV();
builder.Services.AddHttpContextAccessor(); // sessions record the device they were made on
builder.Services.AddScoped<AuthTokenService>();
builder.Services.AddScoped<Roblox.Discord.Client.DiscordClient>(); // the discord service holds the app secret + bot
builder.Services.AddScoped<DiscordOAuth>(); // discord signup, login, linking, password reset, username recovery
builder.Services.AddScoped<UsersClient>();
builder.Services.AddScoped<AccountInfoClient>();
builder.Services.AddHttpClient();
builder.Services.AddScoped<Roblox.TextFilter.Client.TextFilterClient>(); // chat, names and descriptions go through textfilter
builder.Services.AddTransient<IServiceResolver, ConsulServiceResolver>();
builder.Services.AddStackExchangeRedisCache(o =>
o.Configuration = builder.Configuration["Redis:Configuration"] ?? "127.0.0.1:6379"); // session store

var app = builder.Build();

app.UseSwagger(c =>
{
    c.RouteTemplate = "docs/{documentName}/json";
});

app.UseSwaggerUI(c =>
{
    c.RoutePrefix = "docs";
    c.SwaggerEndpoint("/docs/v1/json", "Authentication Api v1");
    c.SwaggerEndpoint("/docs/v2/json", "Authentication Api v2");
    c.SwaggerEndpoint("/docs/v3/json", "Authentication Api v3");
    c.SwaggerEndpoint("/docs/i1/json", "Authentication Api i1");
});

app.UseAuthorization();

app.MapControllers();
app.MapServiceDiscovery();

await app.PrepareDatabaseAsync<AppDbContext>(); // tables on a fresh deploy, auto close off
await app.RunService("auth", "http://127.0.0.1:0");