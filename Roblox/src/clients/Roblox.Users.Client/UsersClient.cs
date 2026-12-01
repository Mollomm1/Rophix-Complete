using Microsoft.Extensions.Configuration;
using Roblox.ServiceDiscovery;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Roblox.Users.Client;

public class DiscordAccounts
{
    public long DiscordId { get; set; }
    public List<long> AccountIds { get; set; } = new();
    public int Count { get; set; }
}

public class InternalUser
{
	public long Id { get; set; }
	public string Name { get; set; } = "";
	public string DisplayName { get; set; } = "";
	public string Description { get; set; } = "";
	public DateTime Created { get; set; }
	public bool IsBanned { get; set; }
}

public class InternalError : Exception
{
	public int Code { get; }

	public InternalError(int code, string message) : base(message) => Code = code;
}

public class UsersClient
{

	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public UsersClient(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private async Task<HttpClient> ForUsersAsync()
	{
		var service = await _resolver.GetServiceAsync("users");
		var ep = service.PickEndpoint();
		var client = _http.CreateClient();
		client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
		client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
		return client; // internal call
	}

	public async Task<InternalUser?> GetByUsernameAsync(string username)
	{
		using var client = await ForUsersAsync();
		using var res = await client.PostAsync("/i1/users/by-username",
			new StringContent(JsonSerializer.Serialize(new { username }), Encoding.UTF8, "application/json"));
		if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
		res.EnsureSuccessStatusCode();

		using var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		var root = body.RootElement;
		return new InternalUser
		{
			Id = root.GetProperty("id").GetInt64(),
			Name = root.GetProperty("name").GetString() ?? "",
			DisplayName = root.TryGetProperty("displayName", out var d) ? (d.GetString() ?? "") : ""
		};
	}

	public async Task<InternalUser?> GetDetailedAsync(long userId)
	{
		using var client = await ForUsersAsync();
		using var res = await client.GetAsync("/v1/users/" + userId);
		if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
		res.EnsureSuccessStatusCode();

		using var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		var root = body.RootElement;
		DateTime created = default;
		if (root.TryGetProperty("created", out var c)) DateTime.TryParse(c.GetString(), out created);
		return new InternalUser
		{
			Id = root.GetProperty("id").GetInt64(),
			Name = root.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : "",
			DisplayName = root.TryGetProperty("displayName", out var d) ? (d.GetString() ?? "") : "",
			Description = root.TryGetProperty("description", out var e) ? (e.GetString() ?? "") : "",
			Created = created,
			IsBanned = root.TryGetProperty("isBanned", out var b) && b.GetBoolean()
		};
	}

	public async Task<InternalUser?> GetByIdAsync(long userId)
	{
		using var client = await ForUsersAsync();
		using var res = await client.GetAsync("/v1/users/" + userId);
		if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
		res.EnsureSuccessStatusCode();

		using var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		var root = body.RootElement;
		return new InternalUser
		{
			Id = root.GetProperty("id").GetInt64(),
			Name = root.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : "",
			DisplayName = root.TryGetProperty("displayName", out var d) ? (d.GetString() ?? "") : ""
		};
	}

	/// <param name="maxDiscordAccounts">With discordId: fail with InternalError code 9 when that Discord account already has this many accounts (checked atomically).</param>
	public async Task<long> CreateUserAsync(string username, string? displayName, long? discordId = null, int? maxDiscordAccounts = null, string? discordUsername = null)
	{
		using var client = await ForUsersAsync();
		using var res = await client.PostAsync("/i1/create-user",
			new StringContent(JsonSerializer.Serialize(new
			{
				username,
				displayName,
				discordId = discordId?.ToString(),
				maxDiscordAccounts,
				discordUsername
			}), Encoding.UTF8, "application/json"));

		var text = await res.Content.ReadAsStringAsync();
		if (!res.IsSuccessStatusCode)
		{
			int code = 0;
			string msg = "account creation failed";
			try
			{
				using var errorBody = JsonDocument.Parse(text);
				var err = errorBody.RootElement.GetProperty("errors")[0];
				code = err.GetProperty("code").GetInt32();
				msg = err.GetProperty("message").GetString() ?? msg;
			}
			catch { }

			throw new InternalError(code, msg);
		}

		try
		{
			using var body = JsonDocument.Parse(text);
			return body.RootElement.GetProperty("userId").GetInt64();
		}
		catch
		{
			throw new InvalidOperationException("account creation failed");
		}
	}

	public async Task<List<long>> GetAccountIdsByDiscordAsync(long discordId)
	{
		using var client = await ForUsersAsync();
		using var res = await client.GetAsync($"/i1/users/by-discord/{discordId}");
		res.EnsureSuccessStatusCode();

		using var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		return body.RootElement.GetProperty("accountIds")
			.EnumerateArray()
			.Select(x => x.GetInt64())
			.ToList();
	}

	/// <summary>The Discord account linked to a user: (null, null) when none, null when the user doesn't exist.</summary>
	public async Task<(long? DiscordId, string? DiscordUsername)?> GetDiscordAsync(long userId)
	{
		using var client = await ForUsersAsync();
		using var res = await client.GetAsync($"/i1/users/{userId}/discord");
		if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
		res.EnsureSuccessStatusCode();

		using var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		var root = body.RootElement;
		long? id = root.TryGetProperty("discordId", out var d) && d.ValueKind == JsonValueKind.String && long.TryParse(d.GetString(), out var v) ? v : null;
		string? name = root.TryGetProperty("discordUsername", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
		return (id, name);
	}

	/// <summary>Links a Discord account to a user. InternalError code 9: Discord account limit reached, 10: user already linked.</summary>
	public async Task LinkDiscordAsync(long userId, long discordId, string? discordUsername, int maxDiscordAccounts)
	{
		using var client = await ForUsersAsync();
		using var res = await client.PostAsync($"/i1/users/{userId}/discord/link",
			new StringContent(JsonSerializer.Serialize(new
			{
				discordId = discordId.ToString(),
				discordUsername,
				maxDiscordAccounts
			}), Encoding.UTF8, "application/json"));
		if (res.IsSuccessStatusCode) return;

		var text = await res.Content.ReadAsStringAsync();
		int code = 0;
		string msg = "linking failed";
		try
		{
			using var errorBody = JsonDocument.Parse(text);
			var err = errorBody.RootElement.GetProperty("errors")[0];
			code = err.GetProperty("code").GetInt32();
			msg = err.GetProperty("message").GetString() ?? msg;
		}
		catch { }
		throw new InternalError(code, msg);
	}

	/// <summary>Refreshes the stored Discord username on the accounts linked to a Discord account.</summary>
	public async Task SetDiscordUsernameAsync(long discordId, string? discordUsername)
	{
		using var client = await ForUsersAsync();
		using var res = await client.PostAsync($"/i1/users/by-discord/{discordId}/username",
			new StringContent(JsonSerializer.Serialize(new { discordUsername }), Encoding.UTF8, "application/json"));
		res.EnsureSuccessStatusCode();
	}

	/// <summary>Accounts linked to a Discord account, oldest first.</summary>
	public async Task<List<InternalUser>> GetAccountsByDiscordAsync(long discordId)
	{
		using var client = await ForUsersAsync();
		using var res = await client.GetAsync($"/i1/users/by-discord/{discordId}");
		res.EnsureSuccessStatusCode();

		using var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		return body.RootElement.GetProperty("accounts")
			.EnumerateArray()
			.Select(x => new InternalUser
			{
				Id = x.GetProperty("id").GetInt64(),
				Name = x.GetProperty("name").GetString() ?? "",
				DisplayName = x.GetProperty("displayName").GetString() ?? ""
			})
			.ToList();
	}

	public async Task<int> GetDiscordAccountCountAsync(long discordId)
	{
		using var client = await ForUsersAsync();
		using var res = await client.GetAsync($"/i1/users/by-discord/{discordId}/count");
		res.EnsureSuccessStatusCode();

		using var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		return body.RootElement.GetProperty("count").GetInt32();
	}
}
