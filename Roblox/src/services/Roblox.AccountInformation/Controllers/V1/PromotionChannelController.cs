using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Roblox.AccountInformation.Database;
using Roblox.AccountSettings.Client;
using Roblox.Authentication.Client;

namespace Roblox.AccountInformation.Controllers;

// social networks on the settings page + profile (2021 promotion channels)
[ApiController]
[Route("/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class PromotionChannelController : ControllerBase
{

	private static readonly string[] Levels = { "NoOne", "Friends", "FriendsAndFollowing", "FriendsFollowingAndFollowers", "AllUsers" };
	// what the 2021 page accepted, empty clears a channel
	private static readonly Regex FacebookRx = new(@"^(https?://)?(www\.)?facebook\.com/[A-Za-z0-9.\-]{1,50}/?$", RegexOptions.IgnoreCase);
	private static readonly Regex TwitterRx = new(@"^@?[A-Za-z0-9_]{1,15}$");
	private static readonly Regex YoutubeRx = new(@"^(https?://)?(www\.)?youtube\.com/(user/|channel/|c/|@)?[A-Za-z0-9_\-]{1,64}/?$", RegexOptions.IgnoreCase);
	private static readonly Regex TwitchRx = new(@"^(https?://)?(www\.)?twitch\.tv/[A-Za-z0-9_]{1,25}(/profile)?/?$", RegexOptions.IgnoreCase);

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly PrivacyClient _privacy;

	public PromotionChannelController(AppDbContext db, AuthClient auth, PrivacyClient privacy)
	{
		_db = db;
		_auth = auth;
		_privacy = privacy;
	}

	private static IActionResult Fail(int code, string message, int status = 400) => new ObjectResult(
		new { errors = new[] { new { code, message } } }) { StatusCode = status };

	public class PromotionChannelsRequest
	{
		public string? facebook { get; set; }
		public string? twitter { get; set; }
		public string? youtube { get; set; }
		public string? twitch { get; set; }
		public string? promotionChannelsVisibilityPrivacy { get; set; }
	}

	/// <summary>
	/// Get the user's promotion channels
	/// </summary>
	/// <response code="400">1: User not found.</response>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	[HttpGet("promotion-channels")]
	public async Task<IActionResult> Get()
	{
		var s = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		if (s == null) return Fail(0, "Authorization has been denied for this request.", 401);
		var info = await _db.AccountInfos.FindAsync(s.UserId);
		if (info == null) return Fail(1, "User not found.");
		return Ok(new
		{
			promotionChannelsVisibilityPrivacy = info.PromotionChannelsVisibility,
			facebook = info.Facebook,
			twitter = info.Twitter,
			youtube = info.Youtube,
			twitch = info.Twitch
		});
	}

	/// <summary>
	/// Update the user's promotion channels
	/// </summary>
	/// <response code="400">2: The request was empty.<br />11: The Facebook profile url is invalid.<br />12: The Twitter handle is invalid.<br />13: The YouTube url is invalid.<br />14: The Twitch profile url is invalid.</response>
	/// <response code="401">0: Authorization has been denied for this request.</response>
	/// <response code="403">0: Token Validation Failed</response>
	[HttpPost("promotion-channels")]
	public async Task<IActionResult> Set([FromBody] PromotionChannelsRequest? r)
	{
		var s = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		if (s == null) return Fail(0, "Authorization has been denied for this request.", 401);
		if (!string.IsNullOrEmpty(s.CsrfToken) && Request.Headers["X-CSRF-TOKEN"].ToString() != s.CsrfToken)
		{
			Response.Headers["x-csrf-token"] = s.CsrfToken;
			return Fail(0, "Token Validation Failed", 403);
		}
		if (r == null) return Fail(2, "The request was empty.");
		var info = await _db.AccountInfos.FindAsync(s.UserId);
		if (info == null) return Fail(1, "User not found.");

		string fb = (r.facebook ?? "").Trim(), tw = (r.twitter ?? "").Trim(), yt = (r.youtube ?? "").Trim(), tv = (r.twitch ?? "").Trim();
		if (fb != "" && !FacebookRx.IsMatch(fb)) return Fail(11, "The Facebook profile url is invalid.");
		if (tw != "" && !TwitterRx.IsMatch(tw)) return Fail(12, "The Twitter handle is invalid.");
		if (yt != "" && !YoutubeRx.IsMatch(yt)) return Fail(13, "The YouTube url is invalid.");
		if (tv != "" && !TwitchRx.IsMatch(tv)) return Fail(14, "The Twitch profile url is invalid.");
		var vis = r.promotionChannelsVisibilityPrivacy;
		if (!string.IsNullOrEmpty(vis))
		{
			if (Array.IndexOf(Levels, vis) < 0) return Fail(0, "The privacy level is invalid.");
			info.PromotionChannelsVisibility = vis;
		}

		info.Facebook = fb;
		info.Twitter = tw.TrimStart('@');
		info.Youtube = yt;
		info.Twitch = tv;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Get promotion channels for a given user ID, empty when the visibility setting hides them from the viewer
	/// </summary>
	/// <response code="400">1: User not found.</response>
	[HttpGet("users/{userId}/promotion-channels")]
	public async Task<IActionResult> ForUser(long userId)
	{
		var info = await _db.AccountInfos.FindAsync(userId);
		if (info == null) return Fail(1, "User not found.");
		var none = new { facebook = (string?)null, twitter = (string?)null, youtube = (string?)null, twitch = (string?)null };
		if (info.Facebook == "" && info.Twitter == "" && info.Youtube == "" && info.Twitch == "") return Ok(none);

		long viewer = 0;
		var s = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		if (s != null) viewer = s.UserId;
		var (allowed, _) = await _privacy.CheckLevelAsync(info.PromotionChannelsVisibility, viewer, userId);
		if (!allowed) return Ok(none);

		static string? Url(string v, string prefix) => v == "" ? null : v.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? v : prefix + v.Replace("www.", "");
		return Ok(new
		{
			facebook = Url(info.Facebook, "https://"),
			twitter = info.Twitter == "" ? null : "https://twitter.com/" + info.Twitter,
			youtube = Url(info.Youtube, "https://"),
			twitch = Url(info.Twitch, "https://")
		});
	}

}
