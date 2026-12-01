using Microsoft.Extensions.Configuration;

namespace Roblox.ServiceDiscovery;

// adds X-Arbiter-Key (Arbiter:Key) to every outgoing call aimed at the arbiter (Arbiter:BaseUrl / GameServers:ArbiterUrl),
// so no call site has to remember it. other hosts never see the key
public sealed class ArbiterAuthHandler : DelegatingHandler
{
	public const string Header = "X-Arbiter-Key";
	private readonly string _key;
	private readonly HashSet<string> _targets;

	public ArbiterAuthHandler(IConfiguration config)
	{
		_key = config["Arbiter:Key"] ?? "";
		_targets = new[] { config["Arbiter:BaseUrl"], config["GameServers:ArbiterUrl"], "http://127.0.0.1:64990" }
			.Where(u => !string.IsNullOrEmpty(u) && Uri.TryCreate(u, UriKind.Absolute, out _))
			.Select(u => new Uri(u!).Authority.ToLowerInvariant())
			.ToHashSet();
	}

	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
	{
		if (_key != "" && request.RequestUri is { } u && _targets.Contains(u.Authority.ToLowerInvariant()) && !request.Headers.Contains(Header))
			request.Headers.TryAddWithoutValidation(Header, _key);
		return base.SendAsync(request, token);
	}
}
