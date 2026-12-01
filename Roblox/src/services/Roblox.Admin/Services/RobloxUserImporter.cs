using System.Net.Http.Json;
using System.Text.Json;

namespace Roblox.Admin.Services;

/// <summary>
/// Copies a roblox user: same username, no password (claimed later in admin), every worn asset imported and owned,
/// avatar (colors, scales, rig, worn items) copied. Dynamic heads are skipped, 2021 has none.
/// </summary>
public class RobloxUserImporter
{
	private const int DynamicHead = 79;
	// what a 2021 avatar can wear: tshirt, hat, shirt, pants, gear, head, face, body parts, accessories, animations
	private static readonly HashSet<int> Wearable = new() { 2, 8, 11, 12, 17, 18, 19, 27, 28, 29, 30, 31, 41, 42, 43, 44, 45, 46, 47, 48, 50, 51, 52, 53, 54, 55 };

	private readonly IHttpClientFactory _http;
	private readonly Internal _internal;
	private readonly RobloxImporter _importer;

	public RobloxUserImporter(IHttpClientFactory http, Internal @internal, RobloxImporter importer)
	{
		_http = http;
		_internal = @internal;
		_importer = importer;
	}

	private async Task<JsonElement?> RobloxAsync(HttpMethod method, string url, object? body = null)
	{
		using var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromSeconds(30);
		using var req = new HttpRequestMessage(method, url);
		if (body != null) req.Content = JsonContent.Create(body);
		using var res = await client.SendAsync(req);
		if (!res.IsSuccessStatusCode) return null;
		using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		return doc.RootElement.Clone();
	}

	/// <summary>query: roblox username, user id, or a roblox.com/users/ID url</summary>
	public async Task<bool> ImportAsync(string query, Action<string> log, CancellationToken ct)
	{
		query = query.Trim();
		var m = System.Text.RegularExpressions.Regex.Match(query, @"users/(\d+)");
		long robloxId = m.Success ? long.Parse(m.Groups[1].Value) : long.TryParse(query, out var n) ? n : 0;
		JsonElement? user;
		if (robloxId > 0) user = await RobloxAsync(HttpMethod.Get, "https://users.roblox.com/v1/users/" + robloxId);
		else
		{
			var r = await RobloxAsync(HttpMethod.Post, "https://users.roblox.com/v1/usernames/users", new { usernames = new[] { query }, excludeBannedUsers = false });
			user = r?.GetProperty("data").EnumerateArray().FirstOrDefault();
			if (user?.ValueKind != JsonValueKind.Object) user = null;
		}
		if (user == null) { log("roblox user " + query + " not found"); return false; }
		robloxId = user.Value.GetProperty("id").GetInt64();
		var name = user.Value.GetProperty("name").GetString() ?? "";
		var display = user.Value.TryGetProperty("displayName", out var dn) ? dn.GetString() ?? name : name;
		log("roblox user " + name + " (" + robloxId + ")");

		var avatar = await RobloxAsync(HttpMethod.Get, "https://avatar.roblox.com/v1/users/" + robloxId + "/avatar");
		if (avatar == null) { log("could not read their avatar"); return false; }

		// local account, no credentials row so nobody can log in until it's claimed
		var created = await _internal.PostAsync("users", "/i1/create-user", new { username = name, displayName = display });
		if (!created.Ok || created.Body is not { } cb)
		{
			var msg = created.Body is { } eb && eb.TryGetProperty("errors", out var errs) ? errs[0].GetProperty("message").GetString() : "status " + created.Status;
			log("could not create local user " + name + ": " + msg);
			return false;
		}
		var userId = cb.GetProperty("userId").GetInt64();
		log("created local user " + name + " (id " + userId + "), unclaimed");
		await _internal.PostAsync("avatar", "/i1/avatars/ensure", new { userId });

		var opt = new RobloxImporter.Options { List = true, ForSale = false, Recursive = true };
		var worn = new List<object>();
		foreach (var a in avatar.Value.GetProperty("assets").EnumerateArray())
		{
			ct.ThrowIfCancellationRequested();
			var id = a.GetProperty("id").GetInt64();
			var typeId = a.GetProperty("assetType").GetProperty("id").GetInt32();
			var assetName = a.GetProperty("name").GetString() ?? "";
			if (typeId == DynamicHead) { log(id + " " + assetName + ": dynamic head, skipped"); continue; }
			log("importing " + id + " " + assetName);
			bool ok;
			var one = new RobloxImporter.Options { List = opt.List, ForSale = opt.ForSale, Recursive = true, RootTypeHint = typeId, Prerender = true };
			try { ok = await _importer.ImportAsync(id, one, l => log("  " + l), ct); }
			catch (OperationCanceledException) { throw; }
			catch (Exception e) { log("  FAILED, " + e.Message); ok = false; }
			if (!ok) continue;
			var grant = await _internal.PostAsync("inventory", "/i1/ownerships", new { userId, assetId = id, assetTypeId = typeId, name = assetName, limited = false });
			if (!grant.Ok) log("  could not grant " + id);
			if (Wearable.Contains(typeId)) worn.Add(new { id, typeId, name = assetName });
			else log("  " + id + " is type " + typeId + ", not wearable in 2021, owned only");
		}

		var colors = new Dictionary<string, int>();
		foreach (var c in avatar.Value.GetProperty("bodyColors").EnumerateObject()) colors[c.Name] = c.Value.GetInt32();
		var scales = new Dictionary<string, double>();
		foreach (var s in avatar.Value.GetProperty("scales").EnumerateObject()) scales[s.Name] = s.Value.GetDouble();
		var set = await _internal.PostAsync("avatar", "/i1/avatars/" + userId + "/set", new
		{
			playerAvatarType = avatar.Value.GetProperty("playerAvatarType").GetString(),
			bodyColors = colors,
			scales,
			assets = worn
		});
		log(set.Ok ? "avatar copied, wearing " + worn.Count + " items" : "could not set avatar (status " + set.Status + ")");
		return set.Ok;
	}
}
