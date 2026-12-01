using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Roblox.ServiceDiscovery;

namespace Roblox.AccountSettings.Client;

// asks accountsettings whether one user may reach another. fails closed: no answer = not allowed
public class PrivacyClient
{

	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly ILogger<PrivacyClient> _log;
	private readonly string _key;

	public PrivacyClient(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, ILogger<PrivacyClient> log)
	{
		_resolver = resolver;
		_http = http;
		_log = log;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private async Task<JsonElement?> GetAsync(string path)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync("accountsettings");
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(10);
			client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
			using var res = await client.GetAsync("http://" + ep.Host + ":" + ep.Port + path);
			if (!res.IsSuccessStatusCode) return null;
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			return doc.RootElement.Clone();
		}
		catch (Exception e) { _log.LogWarning(e, "accountsettings call failed"); return null; }
	}

	/// <summary>setting: privateMessage, appChat, gameChat, inventory, trade, followMe. reason: Blocked or Privacy.</summary>
	public async Task<(bool allowed, string reason)> CheckAsync(string setting, long actorUserId, long targetUserId)
	{
		if (actorUserId == targetUserId) return (true, "");
		var r = await GetAsync("/i1/privacy/check?setting=" + setting + "&actorUserId=" + actorUserId + "&targetUserId=" + targetUserId);
		if (r == null) return (false, "Unavailable");
		return (r.Value.GetProperty("allowed").GetBoolean(), r.Value.GetProperty("reason").GetString() ?? "");
	}

	/// <summary>level: a PrivacyLevel name stored by the calling service.</summary>
	public async Task<(bool allowed, string reason)> CheckLevelAsync(string level, long actorUserId, long targetUserId)
	{
		if (actorUserId == targetUserId) return (true, "");
		var r = await GetAsync("/i1/privacy/check-level?level=" + Uri.EscapeDataString(level) + "&actorUserId=" + actorUserId + "&targetUserId=" + targetUserId);
		if (r == null) return (false, "Unavailable");
		return (r.Value.GetProperty("allowed").GetBoolean(), r.Value.GetProperty("reason").GetString() ?? "");
	}

	/// <summary>The user's "who can join me" level, null when accountsettings did not answer.</summary>
	public async Task<string?> FollowMeLevelAsync(long userId)
	{
		var r = await GetAsync("/i1/users/" + userId + "/follow-me-privacy");
		return r?.GetProperty("followMePrivacy").GetString();
	}

	public async Task<bool> BlockedAsync(long userId, long otherUserId)
	{
		var r = await GetAsync("/i1/blocks/between?userId=" + userId + "&otherUserId=" + otherUserId);
		return r == null || r.Value.GetProperty("blocked").GetBoolean();
	}

}
