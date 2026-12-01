using Microsoft.Extensions.Hosting;
using System.Threading;
using System.Threading.Tasks;

namespace Roblox.ServiceDiscovery.Services;
/// <summary>
/// Standard hosted service so you can register with any thing
/// </summary>
/// <param name="registrar">the registrar</param>
/// <param name="serviceName">the name of service</param>
/// <param name="host">hostname</param>
/// <param name="port">port</param>
public class SDHostedService(IServiceRegistrar registrar, string serviceName, string host, ushort port) : IHostedService
{
    private readonly IServiceRegistrar _registrar = registrar;
    private readonly string _serviceName = serviceName;
    private readonly string _host = host;
    private readonly ushort _port = port;
    private string? _serviceId;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // registrar when app starts
        _serviceId = await _registrar.RegisterServiceAsync(_serviceName, _host, _port);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(_serviceId))
        {
            // cleanup on stop
            await _registrar.DeregisterServiceAsync(_serviceId);
        }
    }
}