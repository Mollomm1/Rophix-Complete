using System.Collections.Concurrent;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.Configuration;

namespace Roblox.ServiceDiscovery;

// multi machine: services talk over the network with mutual tls, certs from the cluster ca (vault pki).
// Internal:Tls:Cert / Key / Ca = pem files (the watchdog writes them per node). unset = plain http on loopback like before
public static class InternalTls
{
	private static X509Certificate2? _cert;
	private static X509Certificate2Collection? _ca;
	private static bool _loaded;
	private static readonly object Gate = new();

	// host:port of every service endpoint consul handed out: those calls get upgraded to https
	public static readonly ConcurrentDictionary<string, byte> Endpoints = new(StringComparer.OrdinalIgnoreCase);

	public static bool Enabled(IConfiguration c) => !string.IsNullOrEmpty(c["Internal:Tls:Cert"]);

	public static X509Certificate2? Cert(IConfiguration c) { Load(c); return _cert; }

	private static void Load(IConfiguration c)
	{
		if (_loaded) return;
		lock (Gate)
		{
			if (_loaded) return;
			if (Enabled(c))
			{
				var pem = X509Certificate2.CreateFromPemFile(c["Internal:Tls:Cert"]!, c["Internal:Tls:Key"]);
				// schannel wants a persisted key, a pem-only key fails the handshake on windows
				_cert = new X509Certificate2(pem.Export(X509ContentType.Pkcs12));
				_ca = new X509Certificate2Collection();
				_ca.ImportFromPemFile(c["Internal:Tls:Ca"]!);
			}
			_loaded = true;
		}
	}

	// chains to our ca and nothing else (a public cert is not a cluster member)
	public static bool FromOurCa(X509Certificate2? cert, IConfiguration c)
	{
		Load(c);
		if (cert == null || _ca == null || _ca.Count == 0) return false;
		using var chain = new X509Chain();
		chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
		chain.ChainPolicy.CustomTrustStore.AddRange(_ca);
		chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck; // short lived certs instead
		return chain.Build(cert);
	}

	// kestrel: serve our cert, ask for a client cert (health checks come without one, the middleware decides)
	public static void Server(KestrelServerOptions o, IConfiguration c)
	{
		if (!Enabled(c)) return;
		o.ConfigureHttpsDefaults(h =>
		{
			h.ServerCertificate = Cert(c);
			h.ClientCertificateMode = ClientCertificateMode.AllowCertificate;
			h.ClientCertificateValidation = (cert, _, _) => FromOurCa(cert, c);
		});
	}

	// every outgoing client: present our cert, accept public certs as usual plus ours
	public static SocketsHttpHandler Apply(SocketsHttpHandler h, IConfiguration c)
	{
		// pooled connections get recycled, so machines joining / leaving consul are picked up without a restart
		if (h.PooledConnectionLifetime == Timeout.InfiniteTimeSpan) h.PooledConnectionLifetime = TimeSpan.FromMinutes(2);
		if (!Enabled(c)) return h;
		var cert = Cert(c);
		h.SslOptions.ClientCertificates = new X509CertificateCollection { cert! };
		h.SslOptions.LocalCertificateSelectionCallback = (_, _, _, _, _) => cert!;
		h.SslOptions.RemoteCertificateValidationCallback = (_, remote, _, errors) =>
			errors == SslPolicyErrors.None || (remote != null && FromOurCa(new X509Certificate2(remote), c)
				&& (errors & SslPolicyErrors.RemoteCertificateNameMismatch) == 0);
		return h;
	}
}

// http://host:port of a known service endpoint -> https when the cluster runs tls
public sealed class InternalSchemeHandler : DelegatingHandler
{
	private readonly bool _on;
	public InternalSchemeHandler(IConfiguration c) => _on = InternalTls.Enabled(c);

	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
	{
		if (_on && request.RequestUri is { Scheme: "http" } u && InternalTls.Endpoints.ContainsKey(u.Authority))
			request.RequestUri = new UriBuilder(u) { Scheme = "https" }.Uri;
		return base.SendAsync(request, token);
	}
}
