namespace Roblox.ServiceDiscovery;
public class Service : IService
{
    public string Name => name;
    public IEnumerable<ServiceEndpoint> Endpoints => endpoints;


    private string name;

    private List<ServiceEndpoint> endpoints;

    public Service(string name, List<ServiceEndpoint> endpoints)
    {
        this.name = name;
        this.endpoints = endpoints;
    }

    public ServiceEndpoint PickEndpoint()
    {
        return endpoints[Random.Shared.Next(endpoints.Count)];
    }
}