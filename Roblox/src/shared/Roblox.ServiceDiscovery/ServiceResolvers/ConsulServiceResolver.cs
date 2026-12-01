using Consul;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Roblox.ServiceDiscovery.Resolvers;
/// <summary>
/// consul service resolver for consul needs
/// </summary>
public class ConsulServiceResolver : IServiceResolver
{
	// one client + cache per process. this is registered transient, a client per instance leaked a connection pool
	// per request and ran consul out of connections (http_max_conns_per_client)
	private static readonly IConsulClient consulClient = new ConsulClient();
	private static readonly Dictionary<string, (DateTime at, Service service)> cache = new();
	private static readonly object gate = new();

	public ConsulServiceResolver()
	{
	}

	public async Task<Service> GetServiceAsync(string name)
	{
		(DateTime at, Service service) last = default;
		lock (gate)
		{
			if (cache.TryGetValue(name, out last) && DateTime.UtcNow - last.at < TimeSpan.FromSeconds(5))
				return last.service; // cached endpoints
		}
		var known = last.service != null && last.service.Endpoints.Any();

		List<ServiceEndpoint> eps;
		try
		{
			eps = Endpoints(await consulClient.Health.Service(name, null, true));
			// none passing: a box stalled by paging fails every health check for a while, the copies are still there
			// and answer once it's over. trying them beats "No Service Found"
			if (eps.Count == 0) eps = Endpoints(await consulClient.Health.Service(name, null, false));
		}
		catch when (known)
		{
			// consul restarting, slow, or its acls not back yet: keep using the last endpoints it gave
			// (and don't pay the failed lookup on every request meanwhile)
			lock (gate) { cache[name] = (DateTime.UtcNow, last.service!); }
			return last.service!;
		}
		// a fresh consul that lost its catalog: the copies put themselves back within 15s
		if (eps.Count == 0 && known && DateTime.UtcNow - last.at < TimeSpan.FromMinutes(5))
			return last.service!;

		var service = new Service(name, eps);
		foreach (var ep in service.Endpoints) InternalTls.Endpoints.TryAdd(ep.Host + ":" + ep.Port, 0); // these get https in tls mode
		lock (gate) { cache[name] = (DateTime.UtcNow, service); }
		return service;
	}

	private static List<ServiceEndpoint> Endpoints(QueryResult<ServiceEntry[]> result) =>
		result.Response.Select(x => new ServiceEndpoint { Host = string.IsNullOrWhiteSpace(x.Service.Address) ? x.Node.Address : x.Service.Address, Port = (ushort)Math.Clamp(x.Service.Port, 0, 65535) }).ToList();
}
