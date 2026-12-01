using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Roblox.Discord;

/// <summary>
/// The Discord OAuth app (signup, login, linking, password reset). The client secret lives only in this service:
/// auth asks for the authorize URL and hands codes over to be exchanged.
/// </summary>
public class DiscordOAuthApi
{
	private readonly IConfiguration _config;
	private readonly IHttpClientFactory _http;
	private readonly ILogger<DiscordOAuthApi> _logger;

	public DiscordOAuthApi(IConfiguration config, IHttpClientFactory http, ILogger<DiscordOAuthApi> logger)
	{
		_config = config;
		_http = http;
		_logger = logger;
	}

	private string? ApplicationId => _config["Discord:ApplicationId"];
	private string? ClientSecret => _config["Discord:ClientSecret"];
	private string? RedirectUri => _config["Discord:RedirectUri"];

	public bool Configured =>
		!string.IsNullOrWhiteSpace(ApplicationId) &&
		!string.IsNullOrWhiteSpace(ClientSecret) &&
		!string.IsNullOrWhiteSpace(RedirectUri);

	private string? BotToken => _config["Discord:BotToken"];

	/// <summary>The server signups get added to: Discord:JoinGuildId, else the first Discord:AllowedGuildIds.</summary>
	private ulong JoinGuildId
	{
		get
		{
			var raw = _config["Discord:JoinGuildId"];
			if (string.IsNullOrWhiteSpace(raw))
				raw = (_config["Discord:AllowedGuildIds"] ?? "").Split(',', ';', ' ').FirstOrDefault(s => s.Length > 0);
			return ulong.TryParse(raw?.Trim(), out var id) ? id : 0;
		}
	}

	/// <param name="joinServer">Also ask for guilds.join ("Join servers for you"); the exchange then adds them to the server.</param>
	public string AuthorizeUrl(string state, bool joinServer = false) =>
		"https://discord.com/oauth2/authorize" +
		"?client_id=" + Uri.EscapeDataString(ApplicationId!) +
		"&redirect_uri=" + Uri.EscapeDataString(RedirectUri!) +
		"&response_type=code" +
		"&scope=" + Uri.EscapeDataString(joinServer ? "identify guilds.join" : "identify") +
		"&state=" + Uri.EscapeDataString(state);

	public record Identity(string Id, string? Username);

	private class TokenResponse { public string? access_token { get; set; } public string? scope { get; set; } }
	private class UserResponse { public string? id { get; set; } public string? username { get; set; } }

	/// <summary>Exchanges an authorization code for the Discord account that approved it, or null.</summary>
	public async Task<Identity?> ExchangeAsync(string code)
	{
		var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromSeconds(10); // don't hang a signup on a slow discord

		try
		{
			using var tokenRes = await client.PostAsync("https://discord.com/api/oauth2/token",
				new FormUrlEncodedContent(new Dictionary<string, string>
				{
					["client_id"] = ApplicationId!,
					["client_secret"] = ClientSecret!,
					["grant_type"] = "authorization_code",
					["code"] = code,
					["redirect_uri"] = RedirectUri!
				}));

			if (!tokenRes.IsSuccessStatusCode)
			{
				_logger.LogWarning("Discord token exchange returned HTTP {StatusCode}.", (int)tokenRes.StatusCode);
				return null;
			}

			var token = await tokenRes.Content.ReadFromJsonAsync<TokenResponse>();
			if (string.IsNullOrWhiteSpace(token?.access_token)) return null;

			using var userReq = new HttpRequestMessage(HttpMethod.Get, "https://discord.com/api/users/@me");
			userReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.access_token);
			using var userRes = await client.SendAsync(userReq);

			if (!userRes.IsSuccessStatusCode)
			{
				_logger.LogWarning("Discord user lookup returned HTTP {StatusCode}.", (int)userRes.StatusCode);
				return null;
			}

			var user = await userRes.Content.ReadFromJsonAsync<UserResponse>();
			if (!ulong.TryParse(user?.id, out var id) || id == 0) return null;

			if ((token.scope ?? "").Split(' ').Contains("guilds.join"))
				await JoinServerAsync(client, id, token.access_token);

			return new Identity(user!.id!, user.username);
		}
		catch (Exception e)
		{
			_logger.LogError(e, "Discord OAuth exchange failed.");
			return null;
		}
	}

	/// <summary>
	/// Adds the user to the Rophix server with the bot (needs the bot in that server with Create Invite).
	/// Best effort: a failure never blocks the signup.
	/// </summary>
	private async Task JoinServerAsync(HttpClient client, ulong userId, string accessToken)
	{
		var guildId = JoinGuildId;
		if (guildId == 0 || string.IsNullOrWhiteSpace(BotToken)) return;

		try
		{
			using var req = new HttpRequestMessage(HttpMethod.Put, $"https://discord.com/api/v10/guilds/{guildId}/members/{userId}")
			{
				Content = JsonContent.Create(new { access_token = accessToken })
			};
			req.Headers.Authorization = new AuthenticationHeaderValue("Bot", BotToken);
			using var res = await client.SendAsync(req);

			// 201 = added, 204 = already a member
			if (!res.IsSuccessStatusCode)
				_logger.LogWarning("Adding Discord user {UserId} to server {GuildId} returned HTTP {StatusCode}: {Body}",
					userId, guildId, (int)res.StatusCode, await res.Content.ReadAsStringAsync());
		}
		catch (Exception e)
		{
			_logger.LogWarning(e, "Could not add Discord user {UserId} to server {GuildId}.", userId, guildId);
		}
	}
}
