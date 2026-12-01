using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Roblox.Authentication.Client;
using Roblox.Friends.Database;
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
	c.SwaggerDoc("v1", new() { Title = "Friends Api", Version = "v1" });
	c.AddServer(new OpenApiServer
	{
		Url = "friends.rophix.lol"
	});
});
builder.Services.AddScoped<AuthClient>();
builder.Services.AddScoped<Roblox.AccountSettings.Client.PrivacyClient>(); // privacy + blocks
builder.Services.AddScoped<UsersClient>();
builder.Services.AddScoped<Roblox.Friends.StreamNotifier>(); // nav bell entries
builder.Services.AddHttpClient();
builder.Services.AddTransient<IServiceResolver, ConsulServiceResolver>();
builder.Services.AddStackExchangeRedisCache(o =>
o.Configuration = builder.Configuration["Redis:Configuration"] ?? "127.0.0.1:6379"); // presence peek
builder.Services.AddServiceDiscovery();

var app = builder.Build();

app.UseSwagger(c =>
{
	c.RouteTemplate = "docs/{documentName}/json";
});

app.UseSwaggerUI(c =>
{
	c.RoutePrefix = "docs";
	c.SwaggerEndpoint("/docs/v1/json", "Friends Api v1");
});

app.UseAuthorization();

app.MapControllers();
app.MapServiceDiscovery();

await app.PrepareDatabaseAsync<AppDbContext>(); // tables on a fresh deploy, auto close off
await app.RunService("friends", "http://127.0.0.1:0");
