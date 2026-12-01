using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Roblox.Authentication.Client;
using Roblox.Games.Database;
using Roblox.ServiceDiscovery;
using Roblox.ServiceDiscovery.Extensions;
using Roblox.ServiceDiscovery.Registrars;
using Roblox.ServiceDiscovery.Resolvers;
using Roblox.Users.Client;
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
	c.SwaggerDoc("v1", new() { Title = "Games Api", Version = "v1" });
	c.AddServer(new OpenApiServer { Url = "games.rophix.lol" });
});
builder.Services.AddScoped<AuthClient>();
builder.Services.AddScoped<UsersClient>();
builder.Services.AddScoped<Roblox.Games.CreatorNames>();
builder.Services.AddScoped<Roblox.Games.GameAccess>(); // playability, paid access, private server renewals
builder.Services.AddScoped<Roblox.Games.GameStats>(); // live playing counts, sort ranking
builder.Services.AddScoped<Roblox.Games.Controllers.AdsController>(); // games list uses its sponsored targeting/spend helpers
builder.Services.AddScoped<Roblox.Games.GameServerPool>(); // arbiter game servers
builder.Services.AddScoped<Roblox.Games.GamePresence>(); // in game presence from rcc joins/heartbeats
builder.Services.AddSingleton<Roblox.Games.JoinSigner>();
builder.Services.AddHostedService<Roblox.Games.GameServerSweeper>();
builder.Services.AddHostedService<Roblox.Games.TemplateWarmup>(); // template places at their end of 2020 versions
builder.Services.AddScoped<Roblox.Games.DefaultArt>(); // 2017-2022 premade default icon/thumbnail for games without
builder.Services.AddScoped<Roblox.Games.GameFactory>(); // new games: create page, studio publish, starter places
builder.Services.AddHostedService<Roblox.Games.StarterPlaces>(); // every account's "<name>'s Place"
builder.Services.AddSingleton<Roblox.Games.Controllers.AnticheatFlag>(); // FFlagLauncherAnticheatRequired + published launcher md5
builder.Services.AddHostedService<Roblox.Games.Controllers.AnticheatEnforcer>(); // FFlagLauncherAnticheatRequired: kick windows players with no launcher heartbeat
builder.Services.AddHttpClient();
builder.Services.AddScoped<Roblox.TextFilter.Client.TextFilterClient>(); // chat, names and descriptions go through textfilter
builder.Services.AddTransient<IServiceResolver, ConsulServiceResolver>();
builder.Services.AddServiceDiscovery();

var app = builder.Build();

app.UseSwagger(c => { c.RouteTemplate = "docs/{documentName}/json"; });
app.UseSwaggerUI(c =>
{
	c.RoutePrefix = "docs";
	c.SwaggerEndpoint("/docs/v1/json", "Games Api v1");
});

// studio's native http (team create toggle etc) posts json with no content type, roblox took it as json
app.Use(async (ctx, next) =>
{
	if (string.IsNullOrEmpty(ctx.Request.ContentType) && ctx.Request.Method is "POST" or "PATCH" or "PUT" or "DELETE")
		ctx.Request.ContentType = "application/json";
	await next();
});
app.UseAuthorization();
app.MapControllers();
app.MapServiceDiscovery();

await app.PrepareDatabaseAsync<AppDbContext>(); // tables on a fresh deploy, auto close off
await app.RunService("games", "http://127.0.0.1:0");
