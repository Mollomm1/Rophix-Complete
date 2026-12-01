using Microsoft.Extensions.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Roblox.ServiceDiscovery.Registrars;

namespace Roblox.ServiceDiscovery.Extensions;

public static class ConsulServiceCollectionExtensions
{
    public static IServiceCollection AddServiceDiscovery(this IServiceCollection services)
    {
        services.AddSingleton<IServiceRegistrar, ConsulServiceRegistrar>();
        services.AddSingleton<ServiceInfo>();
        services.AddTransient<IStartupFilter, InternalTrustStartup>(); // first in every pipeline
        services.AddInternalHttp();
        services.AddSingleton<HiddenAssets>(); // gift contents nobody may see yet (catalog /i1/gifts/hidden)
        // multi machine: kestrel serves the node cert and checks client certs against the cluster ca
        services.AddSingleton<IConfigureOptions<KestrelServerOptions>>(sp =>
            new ConfigureOptions<KestrelServerOptions>(o => InternalTls.Server(o, sp.GetRequiredService<IConfiguration>())));
        return services;
    }

    private sealed class InternalTrustStartup : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.UseInternalTrust();
            next(app);
        };
    }

    // outgoing http for every service (and the gateway): arbiter key, https upgrade for cluster endpoints, client cert
    public static IServiceCollection AddInternalHttp(this IServiceCollection services)
    {
        services.AddTransient<ArbiterAuthHandler>();
        services.AddTransient<InternalSchemeHandler>();
        services.ConfigureHttpClientDefaults(b =>
        {
            b.AddHttpMessageHandler<ArbiterAuthHandler>();
            b.AddHttpMessageHandler<InternalSchemeHandler>();
            b.ConfigurePrimaryHttpMessageHandler(sp => InternalTls.Apply(new SocketsHttpHandler(), sp.GetRequiredService<IConfiguration>()));
        });
        return services;
    }

    public static IEndpointRouteBuilder MapServiceDiscovery(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/internal/health", () => Results.Ok(new { status = "ok" })).ExcludeFromDescription();
        endpoints.MapGet("/docs", () => Results.Redirect("/docs/", permanent: true, preserveMethod: true)).ExcludeFromDescription();
        return endpoints;
    }

    public static async Task RunService(this WebApplication app, string name, string url)
    {
        // one box: loopback + random port (url as given). cluster: Service:Bind / Service:Port / Service:Advertise from the watchdog
        var c = app.Configuration;
        var bind = c["Service:Bind"];
        if (!string.IsNullOrEmpty(bind) || InternalTls.Enabled(c))
            url = (InternalTls.Enabled(c) ? "https" : "http") + "://" + (bind ?? "127.0.0.1") + ":" + (c["Service:Port"] ?? "0");
        app.Urls.Add(url);
        app.Start();

        var address = new Uri(app.Urls.First());
        var registrar = app.Services.GetService<IServiceRegistrar>();
        var info = app.Services.GetRequiredService<ServiceInfo>();

        info.Host = app.Configuration["Service:Advertise"] is { Length: > 0 } adv ? adv : address.Host; // what other machines dial
        info.Port = (ushort)address.Port;
        // consul can still be booting (or getting its acl token back) when we start. keep trying for as long as it takes:
        // crashing only made nomad restart us into the same wait, over and over
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                info.Uid = await registrar.RegisterServiceAsync(name, info.Host, info.Port);
                if (attempt > 1) Console.Error.WriteLine("consul register ok after " + attempt + " tries");
                break;
            }
            catch (Exception e)
            {
                if (attempt <= 5 || attempt % 20 == 0) Console.Error.WriteLine("consul register failed (" + e.Message + "), try " + attempt);
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(15, 2 * attempt)));
            }
        }

        // put ourselves back if consul dropped us (see ConsulServiceRegistrar.EnsureRegisteredAsync)
        var stopping = app.Lifetime.ApplicationStopping;
        _ = Task.Run(async () =>
        {
            while (!stopping.IsCancellationRequested)
            {
                try { await Task.Delay(TimeSpan.FromSeconds(15), stopping); }
                catch (OperationCanceledException) { break; }
                try
                {
                    if (await registrar.EnsureRegisteredAsync(info.Uid, name, info.Host, info.Port))
                        Console.Error.WriteLine("consul had dropped " + name + " (" + info.Uid + "), registered again");
                }
                catch (Exception e) { Console.Error.WriteLine("consul re-register check failed: " + e.Message); }
            }
        });

        await app.WaitForShutdownAsync();
    }
}