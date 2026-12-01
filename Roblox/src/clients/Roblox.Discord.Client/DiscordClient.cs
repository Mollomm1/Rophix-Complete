using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Roblox.ServiceDiscovery;

namespace Roblox.Discord.Client;

/// <summary>The discord service is down, or its OAuth app / bot isn't set up (rophix.py set-discord).</summary>
public class DiscordUnavailableException : Exception
{
	public DiscordUnavailableException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// Calls the discord service (Roblox.Discord), which holds the Discord app secret and the bot token.
/// </summary>
public class DiscordClient
{
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public DiscordClient(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	/// <summary>The Discord account that approved an OAuth code: its id and username (the handle).</summary>
	public record Identity(long Id, string? Username);

	public enum DmResult { Sent, CannotDm }

	private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null)
	{
		HttpClient client;
		try
		{
			var service = await _resolver.GetServiceAsync("discord");
			if (service == null || !service.Endpoints.Any()) throw new DiscordUnavailableException("The discord service isn't running.");
			var ep = service.PickEndpoint();
			client = _http.CreateClient();
			client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
			client.Timeout = TimeSpan.FromSeconds(15); // the exchange itself waits up to 10s on discord.com
			client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
		}
		catch (DiscordUnavailableException) { throw; }
		catch (Exception e) { throw new DiscordUnavailableException("The discord service can't be found.", e); }

		using var request = new HttpRequestMessage(method, path);
		if (body != null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

		HttpResponseMessage res;
		try { res = await client.SendAsync(request); }
		catch (Exception e) { throw new DiscordUnavailableException("The discord service didn't answer.", e); }
		finally { client.Dispose(); }

		if (res.StatusCode == HttpStatusCode.ServiceUnavailable || res.StatusCode == HttpStatusCode.Forbidden || (int)res.StatusCode >= 500)
		{
			var status = (int)res.StatusCode;
			res.Dispose();
			throw new DiscordUnavailableException("The discord service returned HTTP " + status + ".");
		}
		return res;
	}

	/// <summary>The Discord authorize URL for a one-use state token.</summary>
	/// <param name="joinServer">Also ask for guilds.join: the exchange then adds the user to the Rophix server.</param>
	public async Task<string> AuthorizeUrlAsync(string state, bool joinServer = false)
	{
		using var res = await SendAsync(HttpMethod.Get, "/i1/oauth/authorize-url?state=" + Uri.EscapeDataString(state) +
			(joinServer ? "&join=true" : ""));
		if (!res.IsSuccessStatusCode) throw new DiscordUnavailableException("Bad authorize request (HTTP " + (int)res.StatusCode + ").");
		using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		return doc.RootElement.GetProperty("url").GetString() ?? throw new DiscordUnavailableException("No authorize URL.");
	}

	/// <summary>Exchanges an OAuth code. null: Discord refused it (expired, reused, wrong app).</summary>
	public async Task<Identity?> ExchangeAsync(string code)
	{
		using var res = await SendAsync(HttpMethod.Post, "/i1/oauth/exchange", new { code });
		if (!res.IsSuccessStatusCode) return null;
		using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		var root = doc.RootElement;
		if (!long.TryParse(root.GetProperty("id").GetString(), out var id) || id <= 0) return null;
		var name = root.TryGetProperty("username", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
		return new Identity(id, name);
	}

	/// <summary>DMs a Discord user from the bot. CannotDm: they don't share a server with it or block DMs.</summary>
	public async Task<DmResult> SendDmAsync(long discordUserId, string content)
	{
		using var res = await SendAsync(HttpMethod.Post, "/i1/dm", new { userId = discordUserId.ToString(), content });
		return res.IsSuccessStatusCode ? DmResult.Sent : DmResult.CannotDm;
	}
}
