using Roblox.Admin.Services;
using Roblox.Authentication.Client;
using Roblox.ServiceDiscovery;
using Roblox.ServiceDiscovery.Extensions;
using Roblox.ServiceDiscovery.Resolvers;
using Roblox.Users.Client;
using System.Net;

var builder = WebApplication.CreateBuilder(args);

// panel database first: admins/roles/audit live there and its settings overlay the config below
var sql = new Sql(builder.Configuration);
var store = new AdminStore(sql, Microsoft.Extensions.Logging.Abstractions.NullLogger<AdminStore>.Instance);
store.Ensure(builder.Configuration.GetSection("Admin:UserIds").Get<long[]>() ?? Array.Empty<long>()); // first run only
((IConfigurationBuilder)builder.Configuration).Add(new SettingsConfig(store.SettingsSync));

// dapper rows serialize as dictionaries, camelCase their column names like every other property
builder.Services.AddControllers().AddJsonOptions(o => o.JsonSerializerOptions.DictionaryKeyPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);
builder.Services.AddScoped<AuthClient>();
builder.Services.AddScoped<UsersClient>();
builder.Services.AddHttpClient();
// importer talks to the open internet, decompress and follow cdn redirects
builder.Services.AddHttpClient("roblox", c =>
{
	c.Timeout = TimeSpan.FromSeconds(60);
	c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) ROPHIX-Importer/1.0");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
	AutomaticDecompression = DecompressionMethods.All,
	AllowAutoRedirect = true,
	UseCookies = false,
	ConnectTimeout = TimeSpan.FromSeconds(10) // a firewalled wayback drops the syn, dont sit on it for 20s+
});
// thumbnail proxy: a not-yet-rendered image redirects to the pending placeholder, the panel wants to see that as "not ready"
builder.Services.AddHttpClient("thumbs", c => c.Timeout = TimeSpan.FromSeconds(30))
	.ConfigurePrimaryHttpMessageHandler(sp => InternalTls.Apply(new SocketsHttpHandler { AllowAutoRedirect = false }, sp.GetRequiredService<IConfiguration>())); // internal, needs the cluster cert
builder.Services.AddTransient<IServiceResolver, ConsulServiceResolver>();
builder.Services.AddServiceDiscovery();
builder.Services.AddSingleton<Sql>();
builder.Services.AddSingleton<AdminStore>();
builder.Services.AddSingleton<AdminMfa>();
builder.Services.AddSingleton<Deployments>();
builder.Services.AddScoped<Internal>();
builder.Services.AddScoped<RobloxImporter>();
builder.Services.AddScoped<RobloxUserImporter>();
builder.Services.AddScoped<RobloxGameImporter>();
builder.Services.AddSingleton<ImportJobs>();
builder.Services.AddSingleton<RobloxScraper>();
builder.Services.AddSingleton<Wayback>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Wayback>());
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = 2L * 1024 * 1024 * 1024); // client builds
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 2L * 1024 * 1024 * 1024);

var app = builder.Build();
// importer mesh conversion, draco cores go through tools/meshdecode (node)
Roblox.Admin.Services.MeshConverter.DracoScript = builder.Configuration["Importer:MeshDecodeScript"]
	?? Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..", "..", "..", "..", "tools", "meshdecode", "decode.js"));

// read wwwroot straight off disk, the dev static assets manifest only knows files from build time
var web = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(Path.Combine(app.Environment.ContentRootPath, "wwwroot"));
// index.html always revalidates, app.js/css are ?v=build so a fresh index pulls the new build
var staticOpts = new StaticFileOptions
{
	FileProvider = web,
	OnPrepareResponse = c =>
	{
		if (c.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) c.Context.Response.Headers.CacheControl = "no-cache";
	}
};
app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = web });
app.UseStaticFiles(staticOpts);
app.UseRouting(); // after static files, else the spa fallback endpoint swallows app.js
app.UseAuthorization();
app.MapControllers();
app.MapServiceDiscovery();
// panel is a spa, anything that is not the api gets index.html
app.MapFallbackToFile("{**path:regex(^(?!api/).*$)}", "index.html", staticOpts);

await app.RunService("admin", "http://127.0.0.1:0");
