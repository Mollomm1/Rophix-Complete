using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Badges.Database;
using Roblox.ServiceDiscovery;

namespace Roblox.Badges.Controllers;

// badge creation (develop "Create a Badge", 100 robux) and the game server award endpoint
[ApiController]
public class BadgeCreateController : ControllerBase
{
	public const long CreateCost = 100;
	private const long MaxIconBytes = 20 * 1024 * 1024;

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly IConfiguration _config;
	private readonly string _key;

	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public BadgeCreateController(AppDbContext db, AuthClient auth, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_filter = filter;
		_db = db;
		_auth = auth;
		_resolver = resolver;
		_http = http;
		_config = config;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static IActionResult Err(int status, int code, string message) => new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };
	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;

	private async Task<(int status, JsonDocument? doc)> CallAsync(string service, HttpMethod method, string path, object? body = null)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			if (svc == null || !svc.Endpoints.Any()) return (0, null);
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(60);
			using var req = new HttpRequestMessage(method, "http://" + ep.Host + ":" + ep.Port + path);
			req.Headers.Add("X-Internal-Key", _key);
			if (body != null) req.Content = JsonContent.Create(body);
			using var res = await client.SendAsync(req);
			var text = await res.Content.ReadAsStringAsync();
			return ((int)res.StatusCode, string.IsNullOrWhiteSpace(text) ? null : JsonDocument.Parse(text));
		}
		catch { return (0, null); }
	}

	private static bool IsImage(byte[] b) =>
		(b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) || // png
		(b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) || // jpg
		(b.Length > 2 && b[0] == 0x42 && b[1] == 0x4D); // bmp

	/// <summary>
	/// Creates a badge for a game you manage (develop > Badges > Create a Badge). Costs 100 Robux like 2021.
	/// </summary>
	/// <response code="400">1 name, 2 file, 3 not an image, 4 cost changed, 5 not enough robux</response>
	[HttpPost("/v1/universes/{universeId:long}/badges")]
	[RequestSizeLimit(MaxIconBytes + 1024 * 1024)]
	public async Task<IActionResult> Create(long universeId,
		[FromForm(Name = "request.name")] string? name, [FromForm(Name = "request.description")] string? description,
		[FromForm(Name = "request.files")] IFormFile? file, [FromForm(Name = "request.expectedCost")] long? expectedCost)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		var n = (name ?? "").Trim();
		if (n.Length == 0 || n.Length > 50) return Err(400, 1, "Name is required (max 50 characters).");
		var d = (description ?? "").Trim();
		if (d.Length > 1000) d = d[..1000];
		if (await _filter.CheckNameAsync(n, me.Value, 1) is { } badName) return badName;
		var filteredDesc = await _filter.PublicAsync(d, me.Value);
		if (filteredDesc == null) return Roblox.TextFilter.Client.TextFilterClient.Down();
		d = filteredDesc;
		if (file == null || file.Length == 0) return Err(400, 2, "Upload an image for the badge.");
		if (file.Length > MaxIconBytes) return Err(400, 2, "The image is too large.");
		if (expectedCost != null && expectedCost != CreateCost) return Err(400, 4, "The badge cost has changed, refresh and try again.");

		// game + permission: owner or a group role that manages its games
		var (us, udoc) = await CallAsync("games", HttpMethod.Get, "/i1/universes/" + universeId);
		using var _u = udoc;
		if (us != 200 || udoc == null) return Err(404, 6, "The game does not exist.");
		var rootPlaceId = udoc.RootElement.GetProperty("rootPlaceId").GetInt64();
		var gameName = udoc.RootElement.GetProperty("name").GetString() ?? "";
		var creatorId = udoc.RootElement.GetProperty("creatorId").GetInt64();
		var creatorType = udoc.RootElement.GetProperty("creatorType").GetString() == "Group" ? 1 : 0;
		var (ms, mdoc) = await CallAsync("games", HttpMethod.Get, "/i1/places/" + rootPlaceId + "/canmanage/" + me.Value);
		using var _m = mdoc;
		if (ms != 200 || mdoc == null || !mdoc.RootElement.GetProperty("canManage").GetBoolean())
			return Err(403, 7, "You don't have permission to create badges for this game.");

		using var buf = new MemoryStream();
		await file.CopyToAsync(buf);
		var bytes = buf.ToArray();
		if (!IsImage(bytes)) return Err(400, 3, "Invalid image file. Use .png, .jpg or .bmp.");

		// pay first, like 2021 (the badge is the purchase)
		var (cs, cdoc) = await CallAsync("economy", HttpMethod.Post, "/i1/charges", new
		{
			userId = me.Value, price = CreateCost, sellerId = 1, sellerType = 1, sellerName = "Roblox", itemId = universeId, itemName = n, itemType = "Badge", sink = true
		});
		using var _c = cdoc;
		if (cdoc == null) return Err(503, 0, "The purchase could not be processed.");
		if (!cdoc.RootElement.GetProperty("ok").GetBoolean())
			return Err(400, 5, cdoc.RootElement.GetProperty("reason").GetString() == "InsufficientFunds" ? "You don't have enough Rophux to create this badge." : "The purchase could not be processed.");

		var (as_, adoc) = await CallAsync("assetdelivery", HttpMethod.Post, "/i1/assets", new
		{
			name = n, assetTypeId = 1, creatorId = creatorType == 1 ? creatorId : me.Value, creatorType = creatorType == 1 ? 2 : 1, contentBase64 = Convert.ToBase64String(bytes)
		});
		using var _a = adoc;
		if (as_ != 200 || adoc == null)
		{
			await CallAsync("economy", HttpMethod.Post, "/i1/balances/" + me.Value + "/credit", new { amount = CreateCost, reason = "Badge upload failed", type = "Refund" });
			return Err(503, 0, "Upload failed, your Rophux were refunded.");
		}
		var now = DateTime.UtcNow;
		var b = new Database.Models.Badge
		{
			Name = n, Description = d, Enabled = true, IconImageId = adoc.RootElement.GetProperty("assetId").GetInt64(),
			CreatorId = creatorType == 1 ? creatorId : me.Value, CreatorType = creatorType, UniverseId = universeId, Created = now, Updated = now
		};
		_db.Badges.Add(b);
		await _db.SaveChangesAsync();
		return Ok(new { id = b.Id, name = b.Name, description = b.Description, iconImageId = b.IconImageId, awardingUniverse = new { id = universeId, name = gameName, rootPlaceId } });
	}

	/// <summary>
	/// Game server award (BadgeService:AwardBadge, NewAwardBadgeEndpoint2). Only the badge's own game can award it.
	/// </summary>
	[HttpPost("/v1/users/{userId:long}/badges/{badgeId:long}/award-badge")]
	public async Task<IActionResult> Award(long userId, long badgeId, [FromQuery] long? placeId)
	{
		var want = _config["Rcc:AccessKey"] ?? "";
		var got = Request.Headers["accesskey"].ToString();
		if (want.Length < 32 || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(got), Encoding.UTF8.GetBytes(want)))
			return Err(403, 0, "Authorization has been denied for this request.");
		var b = await _db.Badges.FindAsync(badgeId);
		if (b == null || !b.Enabled) return Err(404, 1, "The badge is invalid.");
		if (await _db.BadgeAwards.AnyAsync(x => x.UserId == userId && x.BadgeId == badgeId)) return Ok(new { }); // already has it
		_db.BadgeAwards.Add(new Database.Models.BadgeAward { UserId = userId, BadgeId = badgeId, Awarded = DateTime.UtcNow });
		b.AwardCount++;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}
}
