using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Games.Database;

namespace Roblox.Games.Controllers;

/// <summary>
/// Game icon and game page thumbnails (2021: images plus one YouTube video, the video slot costs 500 Robux).
/// games.roblox.com /v2/games/{universeId}/media, publish.roblox.com /v1/games/{gameId}/thumbnail/image, develop configure.
/// </summary>
[ApiController]
public class GameMediaController : ControllerBase
{
	public const int MaxThumbnails = 10; // video included
	public const long VideoPrice = 500;
	private const long MaxImageBytes = 4L * 1024 * 1024;
	private static readonly Regex YouTubeId = new(@"(?:youtube\.com/(?:watch\?(?:.*&)?v=|embed/|shorts/|v/)|youtu\.be/)([A-Za-z0-9_-]{11})", RegexOptions.IgnoreCase);

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly GameAccess _access;
	private readonly IHttpClientFactory _http;

	public GameMediaController(AppDbContext db, AuthClient auth, GameAccess access, IHttpClientFactory http)
	{
		_db = db;
		_auth = auth;
		_access = access;
		_http = http;
	}

	private static IActionResult Err(int status, int code, string message) => new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };
	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;

	private async Task<(Database.Models.Universe? u, long me, IActionResult? err)> ManagedUniverseAsync(long universeId)
	{
		var me = await MeAsync();
		if (me == null) return (null, 0, Err(401, 0, "Authorization has been denied for this request."));
		var u = await _db.Universes.FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null) return (null, 0, Err(404, 4, "Target item is invalid or does not exist."));
		bool ok;
		if (u.CreatorType == "User") ok = u.CreatorId == me;
		else
		{
			var (st, g) = await _access.CallAsync("groups", HttpMethod.Get, "/i1/groups/" + u.CreatorId + "?userId=" + me);
			using var _g = g;
			ok = st == 200 && g != null && g.RootElement.TryGetProperty("permissions", out var p) && p.ValueKind == JsonValueKind.Object
				&& p.TryGetProperty("ManageGroupGames", out var v) && v.ValueKind == JsonValueKind.True;
		}
		return ok ? (u, me.Value, null) : (null, 0, Err(403, 5, "You do not have permission to manage this item."));
	}

	private static bool IsImage(byte[] b) =>
		(b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) || // png
		(b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8) || // jpeg
		(b.Length > 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F') ||
		(b.Length > 2 && b[0] == 'B' && b[1] == 'M');

	// reads the posted image (publish sends "request.files"), null + error when it isn't one
	private async Task<(byte[]? bytes, IActionResult? err)> ReadImageAsync(IFormFile? f)
	{
		if (f == null || f.Length == 0) return (null, Err(400, 2, "File not present in request."));
		if (f.Length > MaxImageBytes) return (null, Err(400, 1, "The image is too large."));
		using var ms = new MemoryStream();
		await f.CopyToAsync(ms);
		var b = ms.ToArray();
		return IsImage(b) ? (b, null) : (null, Err(400, 1, "File uploaded does not match known image format. Try converting to png."));
	}

	private async Task<long?> StoreImageAsync(string name, Database.Models.Universe u, byte[] content)
	{
		var (st, doc) = await _access.CallAsync("assetdelivery", HttpMethod.Post, "/i1/assets", new
		{
			name, assetTypeId = 1, creatorId = u.CreatorId, creatorType = u.CreatorType == "Group" ? 2 : 1,
			contentBase64 = Convert.ToBase64String(content), isUnlisted = true
		});
		using var _d = doc;
		return st == 200 && doc != null && doc.RootElement.TryGetProperty("assetId", out var v) ? v.GetInt64() : null;
	}

	private static object Item(Database.Models.GameMedia m) => new
	{
		id = m.Id, assetTypeId = m.AssetTypeId, assetType = m.AssetTypeId == 33 ? "YouTubeVideo" : "Image",
		imageId = m.AssetTypeId == 33 ? (long?)null : m.ImageId, videoHash = m.AssetTypeId == 33 ? m.VideoHash : null,
		videoTitle = m.AssetTypeId == 33 ? m.VideoTitle : null, approved = true
	};

	private Task<List<Database.Models.GameMedia>> MediaAsync(long universeId) =>
		_db.Media.Where(x => x.UniverseId == universeId).OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToListAsync();

	private Task<int> NextOrderAsync(long universeId) =>
		_db.Media.Where(x => x.UniverseId == universeId).Select(x => (int?)x.SortOrder).MaxAsync().ContinueWith(t => (t.Result ?? -1) + 1);

	/// <summary>
	/// Gets the game media data (images and the video, in order).
	/// </summary>
	/// <response code="404">2: The requested universe does not exist.</response>
	[HttpGet("/v1/games/{universeId:long}/media")]
	[HttpGet("/v2/games/{universeId:long}/media")]
	public async Task<IActionResult> Media(long universeId)
	{
		if (!await _db.Universes.AnyAsync(x => x.Id == universeId)) return Err(404, 2, "The requested universe does not exist.");
		return Ok(new { data = (await MediaAsync(universeId)).Select(Item) });
	}

	/// <summary>
	/// Uploads a game thumbnail.
	/// </summary>
	[HttpPost("/v1/games/{gameId:long}/thumbnail/image")]
	[HttpPost("/v1/universes/{gameId:long}/thumbnails/image")]
	[RequestSizeLimit(MaxImageBytes + 1024 * 1024)]
	public async Task<IActionResult> UploadThumbnail(long gameId, [FromForm(Name = "request.files")] IFormFile? files, [FromForm] IFormFile? file)
	{
		var (u, _, err) = await ManagedUniverseAsync(gameId);
		if (err != null) return err;
		var (bytes, ierr) = await ReadImageAsync(files ?? file);
		if (ierr != null) return ierr;
		if (await _db.Media.CountAsync(x => x.UniverseId == gameId) >= MaxThumbnails) return Err(400, 6, "This game already has " + MaxThumbnails + " thumbnails.");
		var image = await StoreImageAsync(u!.Name + " Thumbnail", u, bytes!);
		if (image == null) return Err(503, 0, "Upload failed, please try again.");
		_db.Media.Add(new Database.Models.GameMedia { UniverseId = gameId, AssetTypeId = 1, ImageId = image.Value, SortOrder = await NextOrderAsync(gameId), Created = DateTime.UtcNow });
		u.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { targetId = image.Value });
	}

	public class VideoBody { public string? url { get; set; } public long? expectedPrice { get; set; } }

	/// <summary>
	/// Adds the game's YouTube video (one per game, counts as a thumbnail, 500 Robux).
	/// </summary>
	[HttpPost("/v1/universes/{universeId:long}/thumbnails/video")]
	public async Task<IActionResult> AddVideo(long universeId, [FromBody] VideoBody b)
	{
		var (u, me, err) = await ManagedUniverseAsync(universeId);
		if (err != null) return err;
		var m = YouTubeId.Match(b.url ?? "");
		if (!m.Success) return Err(400, 7, "Enter a YouTube video url.");
		var media = await MediaAsync(universeId);
		if (media.Any(x => x.AssetTypeId == 33)) return Err(400, 8, "This game already has a video.");
		if (media.Count >= MaxThumbnails) return Err(400, 6, "This game already has " + MaxThumbnails + " thumbnails.");
		if (b.expectedPrice != null && b.expectedPrice != VideoPrice) return Err(400, 9, "The price has changed.");
		var hash = m.Groups[1].Value;
		// the video has to exist (oEmbed 404s for missing or private videos), its title shows on the game page
		string title;
		try
		{
			var c = _http.CreateClient();
			c.Timeout = TimeSpan.FromSeconds(10);
			using var res = await c.GetAsync("https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString("https://www.youtube.com/watch?v=" + hash));
			if (!res.IsSuccessStatusCode) return Err(400, 10, "That YouTube video could not be found.");
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			title = doc.RootElement.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
		}
		catch { return Err(503, 0, "Could not reach YouTube, please try again."); }
		var (ok, reason, _) = await _access.ChargeAsync(me, VideoPrice, u!, u!.RootPlaceId, u!.Name + " Video", "GameVideo", sink: true);
		if (!ok) return reason == "InsufficientFunds" ? Err(400, 11, "You don't have enough Rophux.") : Err(503, 0, "The purchase failed, please try again.");
		var item = new Database.Models.GameMedia { UniverseId = universeId, AssetTypeId = 33, VideoHash = hash, VideoTitle = title.Length > 200 ? title[..200] : title, SortOrder = await NextOrderAsync(universeId), Created = DateTime.UtcNow };
		_db.Media.Add(item);
		u.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(Item(item));
	}

	/// <summary>
	/// Removes a thumbnail or the video (a removed video slot is not refunded).
	/// </summary>
	[HttpDelete("/v1/universes/{universeId:long}/thumbnails/{thumbnailId:long}")]
	public async Task<IActionResult> Remove(long universeId, long thumbnailId)
	{
		var (u, _, err) = await ManagedUniverseAsync(universeId);
		if (err != null) return err;
		var m = await _db.Media.FirstOrDefaultAsync(x => x.UniverseId == universeId && (x.Id == thumbnailId || (x.AssetTypeId == 1 && x.ImageId == thumbnailId)));
		if (m == null) return Err(404, 4, "Target item is invalid or does not exist.");
		_db.Media.Remove(m);
		u!.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	public class OrderBody { public long[]? thumbnailIds { get; set; } }

	/// <summary>
	/// Sets the thumbnail order (media ids, first is shown first).
	/// </summary>
	[HttpPost("/v1/universes/{universeId:long}/thumbnails/order")]
	public async Task<IActionResult> Order(long universeId, [FromBody] OrderBody b)
	{
		var (_, _, err) = await ManagedUniverseAsync(universeId);
		if (err != null) return err;
		var media = await MediaAsync(universeId);
		var ids = (b.thumbnailIds ?? Array.Empty<long>()).ToList();
		var i = 0;
		foreach (var id in ids)
		{
			var m = media.FirstOrDefault(x => x.Id == id || (x.AssetTypeId == 1 && x.ImageId == id));
			if (m != null) m.SortOrder = i++;
		}
		foreach (var m in media.Where(x => !ids.Contains(x.Id) && !(x.AssetTypeId == 1 && ids.Contains(x.ImageId)))) m.SortOrder = i++;
		await _db.SaveChangesAsync();
		return Ok(new { data = media.OrderBy(x => x.SortOrder).Select(Item) });
	}

	/// <summary>
	/// The game icon (studio game settings), null image = the auto generated one.
	/// </summary>
	[HttpGet("/v1/universes/{universeId:long}/icon")]
	public async Task<IActionResult> GetIcon(long universeId)
	{
		var (u, _, err) = await ManagedUniverseAsync(universeId);
		if (err != null) return err;
		return Ok(new { imageId = u!.IconImageId > 0 ? u.IconImageId : (long?)null, isApproved = true });
	}

	/// <summary>
	/// Uploads the game icon.
	/// </summary>
	[HttpPost("/v1/universes/{universeId:long}/icon")]
	[HttpPost("/v1/games/{universeId:long}/icon")] // publish.* (studio game settings)
	[RequestSizeLimit(MaxImageBytes + 1024 * 1024)]
	public async Task<IActionResult> UploadIcon(long universeId, [FromForm(Name = "request.files")] IFormFile? files, [FromForm] IFormFile? file)
	{
		var (u, _, err) = await ManagedUniverseAsync(universeId);
		if (err != null) return err;
		var (bytes, ierr) = await ReadImageAsync(files ?? file);
		if (ierr != null) return ierr;
		var image = await StoreImageAsync(u!.Name + " Icon", u, bytes!);
		if (image == null) return Err(503, 0, "Upload failed, please try again.");
		u.IconImageId = image.Value;
		u.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { targetId = image.Value });
	}

	/// <summary>
	/// Goes back to the auto generated icon.
	/// </summary>
	[HttpDelete("/v1/universes/{universeId:long}/icon")]
	public async Task<IActionResult> ResetIcon(long universeId)
	{
		var (u, _, err) = await ManagedUniverseAsync(universeId);
		if (err != null) return err;
		u!.IconImageId = 0;
		u.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}
}
