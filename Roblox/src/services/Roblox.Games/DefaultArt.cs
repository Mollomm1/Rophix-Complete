using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Games.Database;
using Roblox.ServiceDiscovery;

namespace Roblox.Games;

/// <summary>
/// Roblox's 2017-2022 default game art: a game with no icon or no thumbnail of its own showed one of these premade
/// shots of the studio templates with the 2017 logo (not a render of its place). Files in Data/defaults: icon01-10
/// (the old ones, cut from the side by side comparison) and thumb01-12 (roblox.fandom.com/wiki/Thumbnail, 2017-2022).
/// Uploaded once as approved local image assets, their ids kept as StudioData (UserId 0, "rophix.defaultimages").
/// A game always gets the same one, picked at random from its id. Thumbnails draws them where the game has nothing (Games
/// /i1/universes defaultIconImageId / defaultThumbnailImageId); the game's own media list stays empty, like 2021.
/// </summary>
public class DefaultArt
{
	public const string Marker = "rophix.defaultimages";
	private const long SystemCreator = 1;

	private static long[]? _icons, _thumbs;
	private static readonly SemaphoreSlim Gate = new(1, 1);

	private readonly AppDbContext _db;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly IWebHostEnvironment _env;
	private readonly ILogger<DefaultArt> _log;
	private readonly string _key;

	public DefaultArt(AppDbContext db, IServiceResolver resolver, IHttpClientFactory http, IWebHostEnvironment env, IConfiguration config, ILogger<DefaultArt> log)
	{
		_db = db;
		_resolver = resolver;
		_http = http;
		_env = env;
		_log = log;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private class Ids
	{
		public long[] icons { get; set; } = Array.Empty<long>();
		public long[] thumbs { get; set; } = Array.Empty<long>();
		public Dictionary<string, string> hashes { get; set; } = new(); // file name -> sha256 of what was uploaded
	}

	// a new image asset, or a new version of assetId (same id, the file changed)
	private async Task<long?> UploadAsync(string file, long? assetId)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync("assetdelivery");
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromMinutes(1);
			using var req = new HttpRequestMessage(HttpMethod.Post, "http://" + ep.Host + ":" + ep.Port + "/i1/assets");
			req.Headers.Add("X-Internal-Key", _key);
			req.Content = JsonContent.Create(new
			{
				assetId,
				name = "Default " + (Path.GetFileName(file).StartsWith("icon") ? "Game Icon " : "Game Thumbnail ") + Path.GetFileNameWithoutExtension(file)[^2..],
				assetTypeId = 1, creatorId = SystemCreator, creatorType = 1, contentBase64 = Convert.ToBase64String(await File.ReadAllBytesAsync(file)),
				isUnlisted = true, approved = true, local = true
			});
			using var res = await client.SendAsync(req);
			if (!res.IsSuccessStatusCode) return null;
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			return doc.RootElement.TryGetProperty("assetId", out var v) ? v.GetInt64() : null;
		}
		catch { return null; }
	}

	// the uploaded ids, uploading them the first time. null while unavailable (assetdelivery down, another instance uploading)
	private async Task<(long[] icons, long[] thumbs)?> LoadAsync()
	{
		if (_icons != null && _thumbs != null) return (_icons, _thumbs);
		await Gate.WaitAsync();
		try
		{
			if (_icons != null && _thumbs != null) return (_icons, _thumbs);
			var row = await _db.StudioData.FirstOrDefaultAsync(x => x.UserId == 0 && x.ClientKey == Marker);
			var have = row != null && row.Value.Length > 0 ? JsonSerializer.Deserialize<Ids>(row.Value)! : null;
			if (have == null)
			{
				if (row != null && row.Updated > DateTime.UtcNow.AddMinutes(-5)) return null; // another instance is uploading
				if (row == null)
				{
					row = new Database.Models.StudioData { UserId = 0, ClientKey = Marker, Value = "", Updated = DateTime.UtcNow };
					_db.StudioData.Add(row);
					try { await _db.SaveChangesAsync(); }
					catch (DbUpdateException) { return null; } // the other instance claimed it first
				}
			}
			var dir = Path.Combine(_env.ContentRootPath, "Data", "defaults");
			var files = Directory.Exists(dir) ? Directory.GetFiles(dir).OrderBy(f => f, StringComparer.Ordinal).ToList() : new List<string>();
			var icons = new List<long>();
			var thumbs = new List<long>();
			var hashes = new Dictionary<string, string>();
			var uploaded = 0;
			foreach (var f in files)
			{
				var name = Path.GetFileName(f);
				var isIcon = name.StartsWith("icon");
				if (!isIcon && !name.StartsWith("thumb")) continue;
				var list = isIcon ? icons : thumbs;
				var old = isIcon ? have?.icons : have?.thumbs;
				long? id = old != null && list.Count < old.Length ? old[list.Count] : null;
				var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(f)));
				// new file, or its contents changed (the first thumbnails were webp gdi can't draw): upload, same id kept
				if (id == null || have == null || !have.hashes.TryGetValue(name, out var was) || was != hash)
				{
					var up = await UploadAsync(f, id);
					if (up == null)
					{
						_log.LogWarning("default art: uploading {File} failed, trying again later", name);
						if (have == null) { row!.Updated = DateTime.UtcNow.AddHours(-1); await _db.SaveChangesAsync(); return null; }
						hash = have.hashes.GetValueOrDefault(name, ""); // keeps the old version, retried next start
					}
					else { id = up; uploaded++; }
				}
				if (id == null) return null;
				list.Add(id.Value);
				hashes[name] = hash;
			}
			if (icons.Count == 0 || thumbs.Count == 0) { _log.LogWarning("default art: no files in {Dir}", dir); return null; }
			if (uploaded > 0)
			{
				row!.Value = JsonSerializer.Serialize(new Ids { icons = icons.ToArray(), thumbs = thumbs.ToArray(), hashes = hashes });
				row.Updated = DateTime.UtcNow;
				await _db.SaveChangesAsync();
				_log.LogInformation("default art: uploaded {Count} of {Icons} icons and {Thumbs} thumbnails", uploaded, icons.Count, thumbs.Count);
			}
			(_icons, _thumbs) = (icons.ToArray(), thumbs.ToArray());
			return (_icons, _thumbs);
		}
		finally { Gate.Release(); }
	}

	/// <summary>
	/// The default icon and thumbnail image ids of a game (0 while they aren't uploaded).
	/// </summary>
	public async Task<(long icon, long thumbnail)> ForAsync(long universeId)
	{
		var ids = await LoadAsync();
		if (ids == null) return (0, 0);
		var (icons, thumbs) = ids.Value;
		// random looking but fixed per game (splitmix64 of the id): neighbours don't get neighbouring images, and the icon
		// and thumbnail are picked independently
		var h = Mix((ulong)universeId);
		return (icons[(int)(h % (ulong)icons.Length)], thumbs[(int)(Mix(h) % (ulong)thumbs.Length)]);
	}

	private static ulong Mix(ulong z)
	{
		z += 0x9E3779B97F4A7C15UL;
		z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
		z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
		return z ^ (z >> 31);
	}
}
