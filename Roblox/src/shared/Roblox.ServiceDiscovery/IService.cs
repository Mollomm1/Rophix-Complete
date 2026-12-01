namespace Roblox.ServiceDiscovery;
public interface IService
{
    string Name { get; }
    IEnumerable<ServiceEndpoint> Endpoints { get; }

    ServiceEndpoint PickEndpoint();
}