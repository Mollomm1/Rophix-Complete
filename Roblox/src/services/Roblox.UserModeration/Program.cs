using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Roblox.Authentication.Client;
using Roblox.ServiceDiscovery;
using Roblox.ServiceDiscovery.Extensions;
using Roblox.ServiceDiscovery.Resolvers;
using Roblox.UserModeration.Database;
using Roblox.UserModeration.Services;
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
	var xmlPath = Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml");
	c.IncludeXmlComments(xmlPath);
	c.SwaggerDoc("v1", new() { Title = "UserModeration Api v1", Version = "v1" });
	c.SwaggerDoc("i1", new() { Title = "UserModeration Api i1", Version = "i1" });
	c.AddServer(new OpenApiServer { Url = "usermoderation.rophix.lol" });
});
builder.Services.AddScoped<AuthClient>();
builder.Services.AddScoped<ModerationService>();
builder.Services.AddSingleton<PurgeWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PurgeWorker>());
builder.Services.AddHttpClient();
builder.Services.AddTransient<IServiceResolver, ConsulServiceResolver>();
builder.Services.AddServiceDiscovery();
builder.Services.AddStackExchangeRedisCache(o =>
	o.Configuration = builder.Configuration["Redis:Configuration"] ?? "127.0.0.1:6379"); // shares flags with auth

var app = builder.Build();

// flags back into redis in case it got flushed
using (var scope = app.Services.CreateScope())
{
	try { await scope.ServiceProvider.GetRequiredService<ModerationService>().SyncAllAsync(); }
	catch (Exception e) { app.Logger.LogWarning(e, "flag sync failed"); }
}

app.UseSwagger(c => { c.RouteTemplate = "docs/{documentName}/json"; });
app.UseSwaggerUI(c =>
{
	c.RoutePrefix = "docs";
	c.SwaggerEndpoint("/docs/v1/json", "UserModeration Api v1");
	c.SwaggerEndpoint("/docs/i1/json", "UserModeration Api i1");
});

app.UseAuthorization();

app.MapControllers();
app.MapServiceDiscovery();

await app.PrepareDatabaseAsync<AppDbContext>(); // tables on a fresh deploy, auto close off
await app.RunService("usermoderation", "http://127.0.0.1:0");
