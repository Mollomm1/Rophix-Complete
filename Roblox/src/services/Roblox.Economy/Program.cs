using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using Roblox.Authentication.Client;
using Roblox.Economy.Database;
using Roblox.ServiceDiscovery;
using Roblox.ServiceDiscovery.Extensions;
using Roblox.ServiceDiscovery.Registrars;
using Roblox.ServiceDiscovery.Resolvers;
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
	c.SwaggerDoc("v1", new() { Title = "Economy Api", Version = "v1" });
	c.SwaggerDoc("v2", new() { Title = "Economy Api", Version = "v2" });
	c.AddServer(new OpenApiServer
	{
		Url = "economy.rophix.lol"
	});
});
builder.Services.AddScoped<AuthClient>();
builder.Services.AddScoped<Roblox.AccountSettings.Client.PrivacyClient>(); // privacy + blocks
builder.Services.AddHttpClient();
builder.Services.AddTransient<IServiceResolver, ConsulServiceResolver>();
builder.Services.AddServiceDiscovery();
// sales, affiliate sales and group revenue are pending this long before they reach a balance (Payouts.cs)
Roblox.Economy.Payouts.Hold = TimeSpan.FromHours(builder.Configuration.GetValue("Economy:PendingHours", 24.0));
builder.Services.AddHostedService<Roblox.Economy.PendingRelease>();
// Premium bought at checkout: monthly renewals from Roblox Credit, premiumfeatures kept in step (Premium.cs)
builder.Services.AddScoped<Roblox.Economy.ServiceCalls>();
builder.Services.AddHostedService<Roblox.Economy.SubscriptionRenewals>();
// card payments: Stripe:SecretKey and Stripe:WebhookSecret from the environment (Stripe__SecretKey), never from a file in git
builder.Services.AddScoped<Roblox.Economy.StripeApi>();
// crypto payments through NOWPayments: NowPayments:ApiKey and NowPayments:IpnSecret from the environment too (NowPayments__ApiKey)
builder.Services.AddScoped<Roblox.Economy.NowPaymentsApi>();

var app = builder.Build();

app.UseSwagger(c =>
{
	c.RouteTemplate = "docs/{documentName}/json";
});

app.UseSwaggerUI(c =>
{
	c.RoutePrefix = "docs";
	c.SwaggerEndpoint("/docs/v1/json", "Economy Api v1");
	c.SwaggerEndpoint("/docs/v2/json", "Economy Api v2");
});

app.UseAuthorization();

app.MapControllers();
app.MapServiceDiscovery();

await app.PrepareDatabaseAsync<AppDbContext>(); // tables on a fresh deploy, auto close off
await app.RunService("economy", "http://127.0.0.1:0");
