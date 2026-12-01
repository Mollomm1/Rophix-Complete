using Microsoft.Extensions.FileProviders;
using Roblox.ServiceDiscovery.Extensions;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddServiceDiscovery();
builder.Services.AddTransient<Roblox.ServiceDiscovery.IServiceResolver, Roblox.ServiceDiscovery.Resolvers.ConsulServiceResolver>(); // ad iframe asks games for a user ad
builder.Services.AddControllersWithViews();
builder.Services.AddHttpClient();
builder.Services.AddSingleton<Roblox.Web.Embeds>();

var app = builder.Build();

app.UseDefaultFiles(new DefaultFilesOptions
{
    FileProvider = new PhysicalFileProvider(Path.Combine(app.Environment.ContentRootPath, "webpack"))
});

var webpackDir = Path.Combine(app.Environment.ContentRootPath, "webpack");
var types = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();

// build writes .br/.gz next to every js/css: hand those out instead of compressing per request.
// brotli for browsers that take it, gzip for the ie11 lua app webview
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path.Value ?? "";
    var ext = Path.GetExtension(path);
    if ((HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method)) && ext is ".js" or ".css" or ".svg" or ".json" && !path.Contains(".."))
    {
        var accept = ctx.Request.Headers.AcceptEncoding.ToString();
        var full = Path.Combine(webpackDir, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
        string? enc = null;
        if (accept.Contains("br") && File.Exists(full + ".br")) enc = "br";
        else if (accept.Contains("gzip") && File.Exists(full + ".gz")) enc = "gzip";
        if (enc != null)
        {
            types.TryGetContentType(path, out var ct);
            ctx.Request.Path = path + (enc == "br" ? ".br" : ".gz");
            ctx.Response.OnStarting(() =>
            {
                ctx.Response.Headers.ContentEncoding = enc;
                ctx.Response.Headers.ContentType = ct ?? "application/octet-stream";
                ctx.Response.Headers.Vary = "Accept-Encoding";
                return Task.CompletedTask;
            });
        }
    }
    await next();
});

// hashed names: [contenthash].js/css, [name].[contenthash].js/css, images/fonts with a hash. never change, cache for a year
var hashed = new System.Text.RegularExpressions.Regex(@"(^|[./])[0-9a-f]{16,}\.(js|css|png|jpe?g|gif|svg|webp|woff2?|ttf|eot)(\.br|\.gz)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

// debug: Development environment, or a dev webpack build (only prod builds write the .br copies). files change all
// the time then, so nothing gets the long cache. checked per request, swapping builds needs no restart
var debugCheckedAt = DateTime.MinValue;
var debugBuild = false;
bool DebugBuild()
{
	if (app.Environment.IsDevelopment()) return true;
	if (DateTime.UtcNow - debugCheckedAt > TimeSpan.FromSeconds(10)) // dir scan at most every 10s
	{
		debugBuild = !Directory.EnumerateFiles(webpackDir, "*.br").Any();
		debugCheckedAt = DateTime.UtcNow;
	}
	return debugBuild;
}

// html must revalidate or browsers keep an old page pointing at old bundles, hashed js/css can cache
void NoCacheHtml(Microsoft.AspNetCore.StaticFiles.StaticFileResponseContext ctx)
{
    // same for unhashed /js files like roblox-3d.js
    if (ctx.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || ctx.Context.Request.Path.StartsWithSegments("/js"))
        ctx.Context.Response.Headers.CacheControl = "no-cache";
    else if (DebugBuild())
        ctx.Context.Response.Headers.CacheControl = "no-cache";
    else if (hashed.IsMatch(ctx.File.Name))
        ctx.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
}

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(webpackDir),
    OnPrepareResponse = NoCacheHtml,
    ServeUnknownFileTypes = true // the .br/.gz copies, real type is set above
});

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(Path.Combine(app.Environment.ContentRootPath, "Content")),
    RequestPath = "/static"
});

app.MapControllers();

// detail pages (games, profiles, items, groups...) get their own link preview, see Embeds.cs. everything else, or
// anything that fails, is the plain index.html like before
var embeds = app.Services.GetRequiredService<Roblox.Web.Embeds>();
var botUa = new System.Text.RegularExpressions.Regex(@"bot|crawl|spider|facebookexternalhit|embedly|slack|telegram|whatsapp|discord|twitter|skype|preview|mastodon|iframely", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
app.Use(async (ctx, next) =>
{
    var match = (HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method)) ? Roblox.Web.Embeds.Match(ctx.Request.Path.Value ?? "") : null;
    var index = Path.Combine(webpackDir, "index.html");
    if (match is { } m && File.Exists(index))
    {
        // previewers can wait, people shouldn't
        var budget = botUa.IsMatch(ctx.Request.Headers.UserAgent.ToString()) ? TimeSpan.FromSeconds(3) : TimeSpan.FromMilliseconds(400);
        var e = await embeds.GetAsync(m.kind, m.id, budget);
        if (e != null)
        {
            var html = Roblox.Web.Embeds.Inject(await File.ReadAllTextAsync(index), e, "https://www.rophix.lol" + ctx.Request.Path); // gateway rewrites Host to the internal port
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-cache";
            if (HttpMethods.IsHead(ctx.Request.Method)) return;
            await ctx.Response.WriteAsync(html);
            return;
        }
    }
    await next();
});

app.MapFallbackToFile("index.html", new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(Path.Combine(app.Environment.ContentRootPath, "webpack")),
    OnPrepareResponse = NoCacheHtml
});

app.MapServiceDiscovery();

await app.RunService("web", "http://127.0.0.1:0");