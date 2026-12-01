using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Roblox.Authentication.Client;
using Roblox.ServiceDiscovery;
using Roblox.ServiceDiscovery.Extensions;
using Roblox.ServiceDiscovery.Registrars;
using Roblox.ServiceDiscovery.Resolvers;
using Roblox.Users.Database;
using Roblox.Users.Services;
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
    c.SwaggerDoc("v1", new() { Title = "Users Api", Version = "v1" });
    c.SwaggerDoc("i1", new() { Title = "Users Api i1", Version = "i1" });
    c.AddServer(new OpenApiServer
    {
        Url = "users.rophix.lol"
    });
});
builder.Services.AddScoped<UsersService>();
builder.Services.AddScoped<AuthClient>();
builder.Services.AddScoped<Roblox.AccountInformation.Client.AccountInfoClient>();
builder.Services.AddHttpClient();
builder.Services.AddScoped<Roblox.TextFilter.Client.TextFilterClient>(); // chat, names and descriptions go through textfilter
builder.Services.AddStackExchangeRedisCache(o =>
	o.Configuration = builder.Configuration["Redis:Configuration"] ?? "127.0.0.1:6379"); // deleted:{id} flags from usermoderation
builder.Services.AddTransient<IServiceResolver, ConsulServiceResolver>();
builder.Services.AddServiceDiscovery();

var app = builder.Build();

app.UseSwagger(c =>
{
    c.RouteTemplate = "docs/{documentName}/json";
});

app.UseSwaggerUI(c =>
{
    c.RoutePrefix = "docs";
    c.SwaggerEndpoint("/docs/v1/json", "Users Api v1");
    c.SwaggerEndpoint("/docs/i1/json", "Users Api i1");
});

app.UseAuthorization();

app.MapControllers();
app.MapServiceDiscovery();

await app.PrepareDatabaseAsync<AppDbContext>(); // tables on a fresh deploy, auto close off
await app.RunService("users", "http://127.0.0.1:0");