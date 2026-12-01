namespace Roblox.ServiceDiscovery;
public interface IServiceRegistrar
{
    Task<string> RegisterServiceAsync(string name, string host, ushort port);
    Task DeregisterServiceAsync(string id);

    // registers the service again (same id) if the registry dropped it; true when it had to
    Task<bool> EnsureRegisteredAsync(string id, string name, string host, ushort port) => Task.FromResult(false);
}