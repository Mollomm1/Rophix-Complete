using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;
using Roblox.ApiProxy.Services;
using Roblox.Authentication.Client;
using Roblox.ServiceDiscovery;
using Roblox.ServiceDiscovery.Extensions;
using Roblox.ServiceDiscovery.Registrars;
using Roblox.ServiceDiscovery.Resolvers;
using Roblox.Users.Client;
using System.Reflection;

var builder = WebApplication.CreateBuilder(args);

// api.roblox.com is PascalCase, game scripts read info.PriceInRobux
builder.Services.AddControllers().AddJsonOptions(o => o.JsonSerializerOptions.PropertyNamingPolicy = null);
builder.Services.Configure<ApiBehaviorOptions>(o => o.InvalidModelStateResponseFactory = ctx =>
{
	var msg = string.Join(" ", ctx.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage));
	if (string.IsNullOrWhiteSpace(msg)) msg = "An unexpected error occurred.";
	return new BadRequestObjectResult(new { errors = new[] { new { code = 0, message = msg } } });
});
builder.Services.AddSingleton<Db>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
	c.SupportNonNullableReferenceTypes();
	c.CustomSchemaIds(type => type.FullName);
	var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
	var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
	c.IncludeXmlComments(xmlPath);
	c.SwaggerDoc("v1", new() { Title = "ApiProxy Api", Version = "v1" });
	c.AddServer(new OpenApiServer { Url = "api.rophix.lol" });
});
builder.Services.AddScoped<AuthClient>();
builder.Services.AddScoped<UsersClient>();
builder.Services.AddHttpClient();
builder.Services.AddTransient<IServiceResolver, ConsulServiceResolver>();
builder.Services.AddServiceDiscovery();

var app = builder.Build();

app.UseSwagger(c => { c.RouteTemplate = "docs/{documentName}/json"; });
app.UseSwaggerUI(c =>
{
	c.RoutePrefix = "docs";
	c.SwaggerEndpoint("/docs/v1/json", "ApiProxy Api v1");
});

app.UseAuthorization();
app.MapControllers();
app.MapServiceDiscovery();

// own tables
using (var scope = app.Services.CreateScope())
{
	await scope.ServiceProvider.GetRequiredService<Db>().EnsureOwnTablesAsync();
}

await app.RunService("apiproxy", "http://127.0.0.1:0");
