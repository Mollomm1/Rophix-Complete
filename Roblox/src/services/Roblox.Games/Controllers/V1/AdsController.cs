using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Games.Database;

namespace Roblox.Games.Controllers;

/// <summary>
/// User ads (png advertising an asset or group, moderated, bid to run a day, served weighted by bid in the ad iframes) and sponsored games.
/// Clicks go through /userads/redirect so they get counted before landing on the target.
/// </summary>
[ApiController]
public class AdsController : ControllerBase
{
	public static readonly TimeSpan RunLength = TimeSpan.FromDays(1);
	public const long MinBid = 1;
	private static readonly (int w, int h)[] Sizes = { (0, 0), (728, 90), (160, 600), (300, 250) };
	private static readonly string[] SizeNames = { "", "Banner", "Skyscraper", "Rectangle" };

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly GameAccess _access;
	private readonly string _key;

	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public AdsController(AppDbContext db, AuthClient auth, GameAccess access, IConfiguration config, Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_filter = filter;
		_db = db;
		_auth = auth;
		_access = access;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;
	private static IActionResult Err(int status, int code, string message) => new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };
	private static string Stamp(DateTime? d) => d == null ? null! : DateTime.SpecifyKind(d.Value, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

	// click links are signed so the redirect can't be farmed with made up ids
	private static string Sign(string key, string data)
	{
		using var h = new HMACSHA256(Encoding.UTF8.GetBytes(key));
		return Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes(data)))[..16].ToLowerInvariant();
	}
	private string Sign(string data) => Sign(_key, data);
	public static string ClickUrl(string key, string kind, long id) => "/userads/redirect?data=" + kind + "-" + id + "-" + Sign(key, kind + "-" + id);
	private string ClickUrl(string kind, long id) => ClickUrl(_key, kind, id);

	// png signature + IHDR size
	private static (int w, int h)? PngSize(byte[] b)
	{
		if (b.Length < 24 || b[0] != 0x89 || b[1] != 0x50 || b[2] != 0x4E || b[3] != 0x47 || b[12] != 0x49 || b[13] != 0x48 || b[14] != 0x44 || b[15] != 0x52) return null;
		int Be(int o) => (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3];
		return (Be(16), Be(20));
	}

	private static bool Running(DateTime? end) => end != null && end > DateTime.UtcNow;

	// avatar shop types go to /catalog, the rest to /library
	private static readonly HashSet<int> CatalogTypes = new() { 2, 8, 11, 12, 17, 18, 19, 27, 28, 29, 30, 31, 32, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 61 };

	private async Task<bool> GroupCanAsync(long groupId, long me, params string[] perms)
	{
		var (st, g) = await _access.CallAsync("groups", HttpMethod.Get, "/i1/groups/" + groupId + "?userId=" + me);
		using var _g = g;
		if (st != 200 || g == null || !g.RootElement.TryGetProperty("permissions", out var p) || p.ValueKind != JsonValueKind.Object) return false;
		return perms.Any(k => p.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.True);
	}

	public record Target(string Type, long Id, string Name, string Url);

	// what an ad points at (2021 user-ads/create?targetId=&targetType=Asset|Group). me != null also checks you may advertise it:
	// your own asset, a group asset you can manage, a game you can manage, or a group with AdvertiseGroup
	private async Task<(Target? t, string? err)> TargetAsync(string? type, long id, long? me)
	{
		if (string.Equals(type, "Group", StringComparison.OrdinalIgnoreCase))
		{
			var (st, g) = await _access.CallAsync("groups", HttpMethod.Get, "/i1/groups/" + id);
			using var _g = g;
			if (st != 200 || g == null) return (null, "The group does not exist.");
			var name = g.RootElement.GetProperty("name").GetString() ?? "";
			if (me != null && !await GroupCanAsync(id, me.Value, "AdvertiseGroup")) return (null, "You don't have permission to advertise this group.");
			return (new Target("Group", id, name, "https://www.rophix.lol/groups/" + id + "/" + GamesController.Slug(name)), null);
		}
		if (!string.Equals(type, "Asset", StringComparison.OrdinalIgnoreCase)) return (null, "Invalid target type.");
		// places advertise their game
		var place = await _db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
		if (place != null)
		{
			var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == place.UniverseId);
			if (u == null) return (null, "The asset does not exist.");
			if (me != null && !await _access.CanManageAsync(me.Value, u)) return (null, "You don't have permission to advertise this game.");
			return (new Target("Asset", id, u.Name, "https://www.rophix.lol/games/" + u.RootPlaceId + "/" + GamesController.Slug(u.Name)), null);
		}
		var (sa, a) = await _access.CallAsync("assetdelivery", HttpMethod.Get, "/i1/assets/" + id);
		using var _a = a;
		if (sa != 200 || a == null) return (null, "The asset does not exist.");
		var r = a.RootElement;
		var aname = r.GetProperty("name").GetString() ?? "";
		var typeId = r.GetProperty("assetTypeId").GetInt32();
		var creatorId = r.GetProperty("creatorId").GetInt64();
		var creatorType = r.GetProperty("creatorType").GetInt32();
		if (me != null)
		{
			var ok = creatorType == 2 ? await GroupCanAsync(creatorId, me.Value, "ManageItems", "AdvertiseGroup") : creatorId == me.Value;
			if (!ok) return (null, "You don't have permission to advertise this item.");
		}
		var url = "https://www.rophix.lol/" + (CatalogTypes.Contains(typeId) ? "catalog/" : "library/") + id + "/" + GamesController.Slug(aname);
		return (new Target("Asset", id, aname, url), null);
	}

	// ads made before targets linked a url, move them over: /catalog|library/{id}, /games/{placeId}, /groups/{id}
	private async Task MoveOldAsync(Database.Models.UserAd a)
	{
		if (!string.IsNullOrEmpty(a.TargetType)) return;
		var m = System.Text.RegularExpressions.Regex.Match(a.TargetUrl ?? "", @"/(catalog|library|games|groups)/(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
		Target? t = null;
		if (m.Success) (t, _) = await TargetAsync(m.Groups[1].Value.ToLowerInvariant() == "groups" ? "Group" : "Asset", long.Parse(m.Groups[2].Value), null);
		if (t != null) { a.TargetType = t.Type; a.TargetId = t.Id; a.TargetName = t.Name; a.TargetUrl = t.Url; }
		else { a.TargetType = "Url"; a.TargetName = a.TargetUrl; } // nothing to point at, keeps its old link
		if (a.ModerationStatus == "") a.ModerationStatus = "Approved";
	}

	private object AdRow(Database.Models.UserAd a) => new
	{
		id = a.Id, name = a.Name, size = a.Size, sizeName = SizeNames[a.Size], width = Sizes[a.Size].w, height = Sizes[a.Size].h,
		imageAssetId = a.ImageAssetId, imageUrl = "https://assetdelivery.rophix.lol/v1/asset/?id=" + a.ImageAssetId,
		targetType = a.TargetType, targetId = a.TargetId, targetName = a.TargetName, targetUrl = a.TargetUrl, moderationStatus = a.ModerationStatus,
		isRunning = Running(a.RunEnd), bid = a.Bid, runStart = Stamp(a.RunStart), runEnd = Stamp(a.RunEnd), totalBid = a.TotalBid,
		impressions = a.Impressions, clicks = a.Clicks, runImpressions = a.RunImpressions, runClicks = a.RunClicks, created = Stamp(a.Created)
	};

	/// <summary>
	/// The authenticated user's ads.
	/// </summary>
	[HttpGet("/v1/user-ads")]
	public async Task<IActionResult> Mine()
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		var rows = await _db.UserAds.Where(a => a.CreatorId == me && !a.Deleted).OrderByDescending(a => a.Id).ToListAsync();
		foreach (var a in rows) await MoveOldAsync(a);
		await _db.SaveChangesAsync();
		return Ok(new { data = rows.Select(AdRow), minBid = MinBid });
	}

	/// <summary>
	/// Checks a create page target before you upload (name + whether you can advertise it).
	/// </summary>
	[HttpGet("/v1/user-ads/target")]
	public async Task<IActionResult> TargetInfo([FromQuery] long targetId, [FromQuery] string? targetType)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		var (t, err) = await TargetAsync(targetType, targetId, me);
		if (t == null) return Err(400, 3, err!);
		return Ok(new { targetType = t.Type, targetId = t.Id, name = t.Name, url = t.Url });
	}

	/// <summary>
	/// Creates an ad: png at 728x90, 160x600 or 300x250 (the size picks the slot). Waits for a moderator before it can run.
	/// </summary>
	/// <response code="400">1 name, 3 target, 4 file, 5 not png, 6 wrong dimensions</response>
	[HttpPost("/v1/user-ads")]
	[RequestSizeLimit(4 * 1024 * 1024)]
	public async Task<IActionResult> Create([FromForm] string? name, [FromForm] long targetId, [FromForm] string? targetType, [FromForm] IFormFile? file)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		var n = (name ?? "").Trim();
		if (n.Length == 0 || n.Length > 50) return Err(400, 1, "Name your ad (max 50 characters).");
		if (await _filter.CheckNameAsync(n, me.Value, 1) is { } badName) return badName;
		var (target, terr) = await TargetAsync(targetType, targetId, me);
		if (target == null) return Err(400, 3, terr!);
		if (file == null || file.Length == 0) return Err(400, 4, "Upload an ad image.");
		using var ms = new MemoryStream();
		await file.CopyToAsync(ms);
		var bytes = ms.ToArray();
		var dim = PngSize(bytes);
		if (dim == null) return Err(400, 5, "The ad has to be a PNG.");
		var size = Array.FindIndex(Sizes, s => s.w == dim.Value.w && s.h == dim.Value.h);
		if (size < 1) return Err(400, 6, "The ad has to be 728 x 90, 160 x 600 or 300 x 250 (yours is " + dim.Value.w + " x " + dim.Value.h + ").");

		var (st, doc) = await _access.CallAsync("assetdelivery", HttpMethod.Post, "/i1/assets", new
		{
			name = n, assetTypeId = 1, creatorId = me.Value, creatorType = 1, contentBase64 = Convert.ToBase64String(bytes)
		});
		using var _d = doc;
		if (st != 200 || doc == null) return Err(503, 0, "Upload failed, please try again.");
		var ad = new Database.Models.UserAd
		{
			CreatorId = me.Value, Name = n, Size = size, ImageAssetId = doc.RootElement.GetProperty("assetId").GetInt64(),
			TargetType = target.Type, TargetId = target.Id, TargetName = target.Name, TargetUrl = target.Url, ModerationStatus = "Approved", Created = DateTime.UtcNow // auto approved for now, admin queue can still decline
		};
		_db.UserAds.Add(ad);
		await _db.SaveChangesAsync();
		return Ok(AdRow(ad));
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) && string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	/// <summary>
	/// Admin queue: ads by moderation status.
	/// </summary>
	[HttpGet("/i1/user-ads")]
	public async Task<IActionResult> Queue([FromQuery] string? status)
	{
		if (!KeyOk()) return Err(403, 0, "Invalid access key");
		var s = string.IsNullOrEmpty(status) ? "Pending" : status;
		var rows = await _db.UserAds.AsNoTracking().Where(a => !a.Deleted && a.ModerationStatus == s).OrderBy(a => a.Id).Take(200).ToListAsync();
		return Ok(new { data = rows.Select(a => new { creatorId = a.CreatorId, row = AdRow(a) }) });
	}

	public class ModerateBody { public bool approve { get; set; } }

	/// <summary>
	/// Admin: approve or decline an ad.
	/// </summary>
	[HttpPost("/i1/user-ads/{id:long}/moderate")]
	public async Task<IActionResult> Moderate(long id, [FromBody] ModerateBody b)
	{
		if (!KeyOk()) return Err(403, 0, "Invalid access key");
		var ad = await _db.UserAds.FirstOrDefaultAsync(a => a.Id == id);
		if (ad == null) return Err(404, 1, "Ad not found.");
		ad.ModerationStatus = b.approve ? "Approved" : "Declined";
		if (!b.approve) ad.RunEnd = Running(ad.RunEnd) ? DateTime.UtcNow : ad.RunEnd; // pulled ads stop serving
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	public class BidBody { public long bid { get; set; } }

	private async Task<(bool ok, string reason)> ChargeAsync(long userId, long amount, long itemId, string itemName, string itemType)
	{
		var (st, doc) = await _access.CallAsync("economy", HttpMethod.Post, "/i1/charges", new
		{
			userId, price = amount, sellerId = 1, sellerType = 1, sellerName = "Roblox", itemId, itemName, itemType, sink = true
		});
		using var _d = doc;
		if (doc == null) return (false, "TransactionFailed");
		return (doc.RootElement.GetProperty("ok").GetBoolean(), doc.RootElement.GetProperty("reason").GetString() ?? "");
	}

	/// <summary>
	/// Runs an ad for a day with a robux bid (paid up front, no refunds).
	/// </summary>
	[HttpPost("/v1/user-ads/{id:long}/run")]
	public async Task<IActionResult> Run(long id, [FromBody] BidBody b)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		var ad = await _db.UserAds.FirstOrDefaultAsync(a => a.Id == id && a.CreatorId == me && !a.Deleted);
		if (ad == null) return Err(404, 1, "Ad not found.");
		await MoveOldAsync(ad);
		if (ad.ModerationStatus != "Approved") return Err(400, 5, ad.ModerationStatus == "Declined" ? "This ad was declined by a moderator." : "The ad needs to be approved by a Moderator before it can be launched.");
		if (Running(ad.RunEnd)) return Err(400, 2, "This ad is already running.");
		if (b.bid < MinBid) return Err(400, 3, "The minimum bid is " + MinBid + " Rophux.");
		var (ok, reason) = await ChargeAsync(me.Value, b.bid, ad.Id, ad.Name, "UserAd");
		if (!ok) return Err(400, 4, reason == "InsufficientFunds" ? "You don't have enough Rophux for this bid." : "The bid could not be processed.");
		ad.Bid = b.bid; ad.TotalBid += b.bid; ad.RunStart = DateTime.UtcNow; ad.RunEnd = DateTime.UtcNow + RunLength;
		ad.RunClicks = 0; ad.RunImpressions = 0;
		await _db.SaveChangesAsync();
		return Ok(AdRow(ad));
	}

	/// <summary>
	/// Deletes an ad that isn't running.
	/// </summary>
	[HttpPost("/v1/user-ads/{id:long}/delete")]
	public async Task<IActionResult> Delete(long id)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		var ad = await _db.UserAds.FirstOrDefaultAsync(a => a.Id == id && a.CreatorId == me && !a.Deleted);
		if (ad == null) return Err(404, 1, "Ad not found.");
		if (Running(ad.RunEnd)) return Err(400, 2, "Running ads can't be deleted.");
		ad.Deleted = true;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	// bid weighted pick among running rows
	public static T? Pick<T>(List<T> rows, Func<T, long> bid)
	{
		var total = rows.Sum(r => Math.Max(1, bid(r)));
		if (total <= 0) return default;
		var roll = Random.Shared.NextInt64(total);
		foreach (var r in rows)
		{
			roll -= Math.Max(1, bid(r));
			if (roll < 0) return r;
		}
		return rows.LastOrDefault();
	}

	/// <summary>
	/// Web's ad iframe asks for a running ad of a size (bid weighted, counts the impression). 204 = nobody's running one,
	/// web shows the default premium ad then (also when games doesn't answer).
	/// </summary>
	[HttpGet("/i1/user-ads/pick")]
	public async Task<IActionResult> PickInternal([FromQuery] int size)
	{
		if (!KeyOk()) return Err(403, 0, "Invalid access key");
		if (size < 1 || size > 3) return NoContent();
		var now = DateTime.UtcNow;
		var running = await _db.UserAds.Where(a => a.Size == size && !a.Deleted && a.ModerationStatus == "Approved" && a.RunEnd > now).ToListAsync();
		var ad = Pick(running, a => a.Bid);
		if (ad == null) return NoContent();
		ad.Impressions++; ad.RunImpressions++;
		await _db.SaveChangesAsync();
		return Ok(new
		{
			id = ad.Id, name = ad.Name, width = Sizes[size].w, height = Sizes[size].h,
			imageUrl = "https://assetdelivery.rophix.lol/v1/asset/?id=" + ad.ImageAssetId,
			clickUrl = ClickUrl("ad", ad.Id), reportUrl = "/abusereport/Asset?id=" + ad.ImageAssetId
		});
	}

	/// <summary>
	/// The ad iframe (1 banner, 2 skyscraper, 3 rectangle): a running ad picked by bid, else the house ad.
	/// </summary>
	[HttpGet("/user-sponsorship/{size:int}")]
	public async Task<IActionResult> Frame(int size, [FromQuery] string? theme)
	{
		if (size < 1 || size > 3) size = 3;
		var (w, h) = Sizes[size];
		var dark = string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase);
		var now = DateTime.UtcNow;
		var running = await _db.UserAds.Where(a => a.Size == size && !a.Deleted && a.ModerationStatus == "Approved" && a.RunEnd > now).ToListAsync();
		var ad = Pick(running, a => a.Bid);
		string inner;
		if (ad != null)
		{
			ad.Impressions++; ad.RunImpressions++;
			await _db.SaveChangesAsync();
			inner = "<a class=\"ad\" title=\"" + WebUtility.HtmlEncode(ad.Name) + "\" href=\"" + ClickUrl("ad", ad.Id) + "\" target=\"_top\">"
				+ "<img src=\"https://assetdelivery.rophix.lol/v1/asset/?id=" + ad.ImageAssetId + "\" alt=\"" + WebUtility.HtmlEncode(ad.Name) + "\" width=\"" + w + "\" height=\"" + h + "\"></a>";
		}
		else
		{
			// nobody's bidding, point at making one
			inner = "<a class=\"ad house-ad\" href=\"/develop/creations?View=ads\" target=\"_top\" style=\"width:" + w + "px;height:" + h + "px\"><span>Advertise here</span></a>";
		}
		var report = ad != null ? "/abusereport/Asset?id=" + ad.ImageAssetId : "/abusereport/Asset?id=0";
		var html = "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Advertisement</title><link rel=\"stylesheet\" href=\"/static/css/ad.css\"><style>"
			+ "html,body{background:transparent;margin:0}.dark-theme .ad-identification-text,.dark-theme .BadAdButton{color:#bdbebe}"
			+ ".house-ad{display:flex;align-items:center;justify-content:center;box-sizing:border-box;border:1px dashed #b8b8b8;font:500 14px 'Gotham SSm A','Gotham SSm B','Helvetica Neue',Helvetica,Arial,sans-serif;color:#606162;text-decoration:none;background:#fff}"
			+ ".dark-theme .house-ad{background:#393b3d;border-color:#656668;color:#bdbebe}"
			+ "</style></head><body class=\"" + (size == 1 ? "abp banner" : "abp other") + (dark ? " dark-theme" : " light-theme") + "\">"
			+ inner
			+ "<div class=\"ad-annotations\" style=\"width:" + w + "px\"><span class=\"ad-identification\"><span class=\"ad-identification-text\">Advertisement</span></span>"
			+ "<a class=\"BadAdButton\" target=\"_top\" href=\"" + report + "\" title=\"click to report an offensive ad\">Report</a></div>"
			+ "</body></html>";
		return Content(html, "text/html; charset=utf-8");
	}

	/// <summary>
	/// Counts a click on an ad or sponsored game and sends you to its target.
	/// </summary>
	[HttpGet("/userads/redirect")]
	public async Task<IActionResult> Click([FromQuery] string? data)
	{
		var parts = (data ?? "").Split('-');
		if (parts.Length != 3 || !long.TryParse(parts[1], out var id) || Sign(parts[0] + "-" + id) != parts[2]) return Redirect("/");
		if (parts[0] == "ad")
		{
			var ad = await _db.UserAds.FirstOrDefaultAsync(a => a.Id == id);
			if (ad == null) return Redirect("/");
			ad.Clicks++;
			if (Running(ad.RunEnd)) ad.RunClicks++;
			await _db.SaveChangesAsync();
			return Redirect(string.IsNullOrEmpty(ad.TargetUrl) ? "/" : ad.TargetUrl);
		}
		if (parts[0] == "sg")
		{
			var sg = await _db.SponsoredGames.FirstOrDefaultAsync(x => x.Id == id);
			var u = sg == null ? null : await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sg.UniverseId);
			if (sg == null || u == null) return Redirect("/games");
			sg.Clicks++;
			await _db.SaveChangesAsync();
			return Redirect("https://www.rophix.lol/games/" + u.RootPlaceId + "/" + GamesController.Slug(u.Name));
		}
		return Redirect("/");
	}

	// ---- sponsored experiences ----
	public const long TenthsPerImpression = 1; // 0.1 robux per impression (100 robux cpm)
	public static readonly string[] AllAges = { "Under13", "13Plus" };
	public static readonly string[] AllDevices = { "Computer", "Phone", "Tablet", "Console" };

	// 2021 eligibility: public game, not paid access
	public static bool Eligible(Database.Models.Universe u) => GameAccess.IsPublic(u) && !u.IsForSale;

	public static string SgStatus(Database.Models.SponsoredGame s)
	{
		var now = DateTime.UtcNow;
		if (s.Stopped) return "Stopped";
		if (now >= s.RunEnd || s.SpentTenths >= s.TotalBudget * 10) return "Completed";
		if (now < s.RunStart) return "Scheduled";
		return "Running";
	}

	// day rollover + refunding what's left once the ad is done
	[NonAction]
	public async Task SettleAsync(Database.Models.SponsoredGame s)
	{
		var today = DateTime.UtcNow.Date;
		if (s.SpendDay != today) { s.SpendDay = today; s.DaySpentTenths = 0; }
		var st = SgStatus(s);
		if ((st == "Completed" || st == "Stopped") && !s.Refunded)
		{
			s.Refunded = true;
			var left = s.TotalBudget - (s.SpentTenths + 9) / 10;
			if (left > 0)
			{
				var (_, d) = await _access.CallAsync("economy", HttpMethod.Post, "/i1/balances/" + s.UserId + "/credit", new { amount = left, reason = "Sponsored ad " + s.Name, type = "AdRefund" });
				d?.Dispose();
			}
		}
	}

	private static string Devices(string csv) => string.Join(", ", csv.Split(',', StringSplitOptions.RemoveEmptyEntries));

	private object SgRow(Database.Models.SponsoredGame r, Database.Models.Universe? u) => new
	{
		id = r.Id, name = r.Name, universeId = r.UniverseId, gameName = u?.Name ?? "", rootPlaceId = u?.RootPlaceId ?? 0,
		gender = r.Gender, ages = r.Ages.Split(',', StringSplitOptions.RemoveEmptyEntries), devices = r.Devices.Split(',', StringSplitOptions.RemoveEmptyEntries),
		startTime = Stamp(r.RunStart), endTime = Stamp(r.RunEnd), dailyBudget = r.Bid, totalBudget = r.TotalBudget, spent = (r.SpentTenths + 9) / 10,
		status = SgStatus(r), isRunning = SgStatus(r) == "Running", impressions = r.Impressions, clicks = r.Clicks
	};

	/// <summary>
	/// The authenticated user's sponsored experience ads.
	/// </summary>
	[HttpGet("/v1/sponsored-games")]
	public async Task<IActionResult> MySponsored()
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		var rows = await _db.SponsoredGames.Where(x => x.UserId == me).OrderByDescending(x => x.Id).Take(100).ToListAsync();
		foreach (var r in rows) await SettleAsync(r);
		await _db.SaveChangesAsync();
		var ids = rows.Select(r => r.UniverseId).Distinct().ToList();
		var unis = await _db.Universes.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
		return Ok(new { data = rows.Select(r => SgRow(r, unis.GetValueOrDefault(r.UniverseId))) });
	}

	/// <summary>
	/// Whether a game you manage can be sponsored right now.
	/// </summary>
	[HttpGet("/v1/sponsored-games/eligibility/{universeId:long}")]
	public async Task<IActionResult> Eligibility(long universeId)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null) return Err(404, 1, "The experience does not exist.");
		if (!await _access.CanManageAsync(me.Value, u)) return Err(403, 2, "You don't have permission to advertise this experience.");
		var (up, down) = (await _db.Votes.CountAsync(v => v.UniverseId == u.Id && v.Up), await _db.Votes.CountAsync(v => v.UniverseId == u.Id && !v.Up));
		return Ok(new { universeId = u.Id, name = u.Name, rootPlaceId = u.RootPlaceId, isEligible = Eligible(u), upVotes = up, downVotes = down });
	}

	public class SponsorBody
	{
		public long universeId { get; set; }
		public string? name { get; set; }
		public string? gender { get; set; }
		public string[]? ages { get; set; }
		public string[]? devices { get; set; }
		public DateTime startTime { get; set; }
		public DateTime endTime { get; set; }
		public long dailyBudget { get; set; }
	}

	/// <summary>
	/// Runs a sponsored experience ad. The whole budget (daily x days) is held in escrow, unspent robux come back when it ends.
	/// </summary>
	[HttpPost("/v1/sponsored-games")]
	public async Task<IActionResult> Sponsor([FromBody] SponsorBody b)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		var u = await _db.Universes.FirstOrDefaultAsync(x => x.Id == b.universeId);
		if (u == null) return Err(404, 1, "The experience does not exist.");
		if (!await _access.CanManageAsync(me.Value, u)) return Err(403, 2, "You don't have permission to advertise this experience.");
		if (!Eligible(u)) return Err(400, 3, "Your experience is currently not eligible for advertising.");
		var name = (b.name ?? "").Trim();
		if (name.Length == 0 || name.Length > 50) return Err(400, 4, "Name your ad (max 50 characters).");
		if (await _filter.CheckNameAsync(name, me.Value, 4) is { } badName) return badName;
		var gender = b.gender is "Male" or "Female" ? b.gender : "Any";
		var ages = (b.ages ?? Array.Empty<string>()).Where(AllAges.Contains).Distinct().ToArray();
		var devices = (b.devices ?? Array.Empty<string>()).Where(AllDevices.Contains).Distinct().ToArray();
		if (ages.Length == 0) return Err(400, 5, "Pick at least one age group.");
		if (devices.Length == 0) return Err(400, 6, "Pick at least one device.");
		var now = DateTime.UtcNow;
		var start = b.startTime.ToUniversalTime();
		var end = b.endTime.ToUniversalTime();
		if (start < now.AddMinutes(-5)) start = now;
		if (end <= start.AddHours(1)) return Err(400, 7, "The ad has to run for at least an hour.");
		if (end > start.AddDays(31)) return Err(400, 8, "Ads can run for at most 31 days.");
		if (b.dailyBudget < MinBid) return Err(400, 9, "The minimum daily budget is " + MinBid + " Rophux.");
		var days = (long)Math.Ceiling((end - start).TotalDays);
		var total = b.dailyBudget * days;
		var (ok, reason) = await ChargeAsync(me.Value, total, u.Id, name, "SponsoredGame");
		if (!ok) return Err(400, 10, reason == "InsufficientFunds" ? "You don't have enough Rophux for this budget." : "The ad could not be processed.");
		var s = new Database.Models.SponsoredGame
		{
			UniverseId = u.Id, UserId = me.Value, Name = name, Gender = gender!, Ages = string.Join(",", ages), Devices = string.Join(",", devices),
			Bid = b.dailyBudget, TotalBudget = total, SpendDay = now.Date, RunStart = start, RunEnd = end
		};
		_db.SponsoredGames.Add(s);
		await _db.SaveChangesAsync();
		return Ok(SgRow(s, u));
	}

	/// <summary>
	/// Stops a sponsored ad early, unspent budget is refunded.
	/// </summary>
	[HttpPost("/v1/sponsored-games/{id:long}/stop")]
	public async Task<IActionResult> StopSponsored(long id)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		var s = await _db.SponsoredGames.FirstOrDefaultAsync(x => x.Id == id && x.UserId == me);
		if (s == null) return Err(404, 1, "Ad not found.");
		if (SgStatus(s) is "Completed" or "Stopped") return Err(400, 2, "This ad already ended.");
		s.Stopped = true;
		await SettleAsync(s);
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	// viewer for targeting: gender/age from account info, device from the user agent
	[NonAction]
	public async Task<(string gender, int age, string device)> ViewerAsync(long? me, string ua)
	{
		var device = ua.Contains("iPad") || (ua.Contains("Android") && !ua.Contains("Mobile")) ? "Tablet"
			: ua.Contains("Xbox") ? "Console"
			: ua.Contains("Mobile") || ua.Contains("iPhone") || ua.Contains("Android") ? "Phone" : "Computer";
		if (me == null) return ("Any", -1, device);
		var (st, d) = await _access.CallAsync("accountinformation", HttpMethod.Get, "/i1/users/" + me + "/demographics");
		using var _d = d;
		if (st != 200 || d == null) return ("Any", -1, device);
		var g = d.RootElement.GetProperty("gender").GetInt32();
		return (g == 2 ? "Male" : g == 3 ? "Female" : "Any", d.RootElement.GetProperty("age").GetInt32(), device);
	}

	public static bool Targets(Database.Models.SponsoredGame s, (string gender, int age, string device) v)
	{
		if (s.Gender != "Any" && v.gender != "Any" && s.Gender != v.gender) return false;
		var ages = s.Ages.Split(',');
		if (v.age >= 0 && !ages.Contains(v.age < 13 ? "Under13" : "13Plus")) return false;
		return s.Devices.Split(',').Contains(v.device);
	}

	// today's spend left
	public static bool HasBudget(Database.Models.SponsoredGame s) =>
		s.SpentTenths + TenthsPerImpression <= s.TotalBudget * 10 && (s.SpendDay != DateTime.UtcNow.Date || s.DaySpentTenths + TenthsPerImpression <= s.Bid * 10);

	public static void Spend(Database.Models.SponsoredGame s)
	{
		var today = DateTime.UtcNow.Date;
		if (s.SpendDay != today) { s.SpendDay = today; s.DaySpentTenths = 0; }
		s.Impressions++;
		s.SpentTenths += TenthsPerImpression;
		s.DaySpentTenths += TenthsPerImpression;
	}
}
