using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Roblox.ServiceDiscovery;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Roblox.AccountInformation.Client;

public class AccountInfoClient
{

	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly ILogger<AccountInfoClient> _log;
	private readonly string _key;

	public AccountInfoClient(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, ILogger<AccountInfoClient> log)
	{
		_resolver = resolver;
		_http = http;
		_log = log;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private async Task<HttpClient> ForAccountInfoAsync()
	{
		var service = await _resolver.GetServiceAsync("accountinformation");
		var ep = service.PickEndpoint();
		var client = _http.CreateClient();
		client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
		client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
		return client; // internal call
	}

	public async Task<bool> SetBirthdateAsync(long userId, int month, int day, int year, int? gender = null)
	{
		try
		{
			using var client = await ForAccountInfoAsync();
			using var res = await client.PostAsync("/i1/users/" + userId + "/birthdate",
				new StringContent(JsonSerializer.Serialize(new { birthMonth = month, birthDay = day, birthYear = year, gender }), Encoding.UTF8, "application/json"));
			return res.IsSuccessStatusCode;
		}
		catch (Exception e) { _log.LogWarning(e, "set birthdate failed"); return false; }
	}

	public async Task<string> GetDescriptionAsync(long userId)
	{
		try
		{
			using var client = await ForAccountInfoAsync();
			using var res = await client.GetAsync("/i1/users/" + userId + "/description");
			if (!res.IsSuccessStatusCode) return "";
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			return doc.RootElement.GetProperty("description").GetString() ?? "";
		}
		catch (Exception e) { _log.LogWarning(e, "get description failed"); return ""; }
	}

}
