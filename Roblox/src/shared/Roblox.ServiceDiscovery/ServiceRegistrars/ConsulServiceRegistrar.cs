using Consul;
using System;
using System.Threading.Tasks;

namespace Roblox.ServiceDiscovery.Registrars;
/// <summary>
/// consul service registrar for consul needs
/// </summary>
public class ConsulServiceRegistrar : IServiceRegistrar
{
    private readonly IConsulClient consulClient;
    private readonly bool tls;

    public ConsulServiceRegistrar(Microsoft.Extensions.Configuration.IConfiguration config)
    {
        consulClient = new ConsulClient();
        tls = InternalTls.Enabled(config);
    }

    // returns the id of service
    public async Task<string> RegisterServiceAsync(string name, string host, ushort port)
    {
        // not like roblox but does the job 
        var id = $"{name}-{Guid.NewGuid():N}";
        await RegisterAsync(id, name, host, port);
        return id;
    }

    // consul drops a service whose health check has failed for a minute (a busy box, thread pool starvation) and
    // nothing puts it back: the process keeps running but the gateway answers "No Service Found". Checked every 15s.
    public async Task<bool> EnsureRegisteredAsync(string id, string name, string host, ushort port)
    {
        var services = await consulClient.Agent.Services();
        if (services.Response.ContainsKey(id)) return false;
        await RegisterAsync(id, name, host, port);
        return true;
    }

    private async Task RegisterAsync(string id, string name, string host, ushort port)
    {
        await consulClient.Agent.ServiceRegister(new AgentServiceRegistration
        {
            ID = id,
            Name = name,
            Address = host,
            Port = port,
            Meta = new Dictionary<string, string> { ["scheme"] = tls ? "https" : "http", ["node"] = Environment.MachineName },
            Check = new AgentServiceCheck
            {
                HTTP = $"{(tls ? "https" : "http")}://{host}:{port}/internal/health",
                TLSSkipVerify = tls, // health only, consul has no client cert; everything else needs one
                Interval = TimeSpan.FromSeconds(5),
                Timeout = TimeSpan.FromSeconds(5),
                // paging stalls freeze a copy for up to a minute: dropped after 1m it came back as "No Service Found".
                // a copy that really died is gone anyway (resolvers only use passing ones while any pass)
                DeregisterCriticalServiceAfter = TimeSpan.FromMinutes(5)
            }
        });
    }

    // deregisters service
    public async Task DeregisterServiceAsync(string id)
    {
        await consulClient.Agent.ServiceDeregister(id);
    }
}