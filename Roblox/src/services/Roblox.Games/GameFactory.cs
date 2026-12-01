using System.Net.Http.Json;
using System.Text.Json;
using Roblox.Games.Database;
using Roblox.ServiceDiscovery;

namespace Roblox.Games;

/// <summary>
/// Makes games: the website create page, studio's publish as new game and every account's starter place.
/// A new game is its own copy of a place (a template's or an uploaded file) with no art of its own: like 2017-2022 it
/// shows roblox's premade default icon and thumbnail (DefaultArt) until the developer uploads some.
/// </summary>
public class GameFactory
{
	private readonly AppDbContext _db;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public GameFactory(AppDbContext db, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_db = db;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	public static bool IsPlaceFile(byte[] b) =>
		(b.Length > 14 && System.Text.Encoding.ASCII.GetString(b, 0, 8) == "<roblox!") ||
		(b.Length > 8 && System.Text.Encoding.ASCII.GetString(b, 0, Math.Min(64, b.Length)).TrimStart().StartsWith("<roblox", StringComparison.Ordinal));

	// raw answer of an internal call, null on any failure
	private async Task<byte[]?> BytesAsync(string service, HttpMethod method, string path, TimeSpan timeout, object? body = null)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = timeout;
			using var req = new HttpRequestMessage(method, "http://" + ep.Host + ":" + ep.Port + path);
			req.Headers.Add("X-Internal-Key", _key);
			if (body != null) req.Content = JsonContent.Create(body);
			using var res = await client.SendAsync(req);
			return res.IsSuccessStatusCode ? await res.Content.ReadAsByteArrayAsync() : null;
		}
		catch { return null; }
	}

	private async Task<JsonDocument?> JsonAsync(string service, HttpMethod method, string path, object? body = null)
	{
		var b = await BytesAsync(service, method, path, TimeSpan.FromMinutes(2), body);
		try { return b == null ? null : JsonDocument.Parse(b); } catch { return null; }
	}

	private async Task<bool> StoredAsync(long assetId)
	{
		using var doc = await JsonAsync("assetdelivery", HttpMethod.Get, "/i1/assets/" + assetId);
		return doc != null;
	}

	/// <summary>
	/// Roblox assets (template places, their art) come in through the admin importer the first time, by way of
	/// assetdelivery (games is not one of admin's allowed callers, deploy/internal-acl.json).
	/// </summary>
	public async Task<bool> EnsureImportedAsync(long assetId) =>
		await StoredAsync(assetId) || await BytesAsync("assetdelivery", HttpMethod.Post, "/i1/assets/" + assetId + "/import", TimeSpan.FromMinutes(4)) != null;

	/// <summary>
	/// A template's place file as imported from roblox (its newest version by end of 2020, TemplateWarmup keeps it so).
	/// </summary>
	public async Task<byte[]?> TemplatePlaceAsync(long placeId)
	{
		if (!await StoredAsync(placeId) && await BytesAsync("assetdelivery", HttpMethod.Post,
			"/i1/assets/" + placeId + "/import?cutoff=" + Uri.EscapeDataString(GameTemplates.PlaceCutoff.ToString("o")), TimeSpan.FromMinutes(4)) == null)
			return null;
		var b = await BytesAsync("assetdelivery", HttpMethod.Get, "/i1/assets/" + placeId + "/content", TimeSpan.FromMinutes(1));
		return b != null && IsPlaceFile(b) ? b : null;
	}

	/// <summary>
	/// Stores a place file as a new local place (placeId null) or a new version of one.
	/// </summary>
	public async Task<long?> StorePlaceAsync(long? placeId, string name, string creatorType, long creatorId, byte[] content, bool prerender = true)
	{
		using var doc = await JsonAsync("assetdelivery", HttpMethod.Post, "/i1/assets", new
		{
			assetId = placeId, name, assetTypeId = 9, creatorId, creatorType = creatorType == "Group" ? 2 : 1,
			contentBase64 = Convert.ToBase64String(content), isUnlisted = true, local = true, prerender
		});
		return doc?.RootElement.TryGetProperty("assetId", out var v) == true ? v.GetInt64() : null;
	}

	/// <summary>
	/// A new private game holding its own copy of the place. Null when the place couldn't be stored.
	/// </summary>
	public async Task<Database.Models.Universe?> NewGameAsync(string name, string description, string creatorType, long creatorId, byte[] place, GameTemplates.Template? template, bool prerender = true)
	{
		var placeId = await StorePlaceAsync(null, name, creatorType, creatorId, place, prerender);
		if (placeId == null) return null;
		var now = DateTime.UtcNow;
		var u = new Database.Models.Universe
		{
			Name = name, Description = description, CreatorId = creatorId, CreatorType = creatorType,
			RootPlaceId = placeId.Value, IsActive = false, Created = now, Updated = now
		};
		_db.Universes.Add(u);
		await _db.SaveChangesAsync();
		_db.Places.Add(new Database.Models.Place { Id = placeId.Value, UniverseId = u.Id, Name = name, Description = description, Created = now, Updated = now });
		await _db.SaveChangesAsync();
		return u; // no art of its own: thumbnails draws the 2017-2022 default art (DefaultArt)
	}
}
