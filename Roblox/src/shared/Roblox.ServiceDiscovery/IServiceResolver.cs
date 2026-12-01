namespace Roblox.ServiceDiscovery;
public interface IServiceResolver
{
    Task<Service> GetServiceAsync(string name);
}