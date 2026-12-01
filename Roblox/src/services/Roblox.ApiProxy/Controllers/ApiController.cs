using Microsoft.AspNetCore.Mvc;
using Roblox.ApiProxy.Services;
using Roblox.Authentication.Client;
using Roblox.ServiceDiscovery;
using Roblox.Users.Client;
using System.Text;
using System.Text.Json;

namespace Roblox.ApiProxy.Controllers;

[ApiController]
public class ApiController : ControllerBase
{

	private readonly Db _own;
	private readonly AuthClient _auth;
	private readonly UsersClient _users;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public ApiController(Db own, AuthClient auth, UsersClient users,
		IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_own = own;
		_auth = auth;
		_users = users;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	private static IActionResult Missing(string what = "The item is invalid.") => new ObjectResult(
		new { errors = new[] { new { code = 0, message = what } } }) { StatusCode = 404 };

	private async Task<long?> MeAsync()
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]); // check session
		return check?.UserId;
	}

	// talks to owning services, never their databases
	private async Task<JsonDocument?> CallAsync(string service, string method, string path, object? body = null)
	{
		Service? svc;
		try { svc = await _resolver.GetServiceAsync(service); }
		catch { return null; }
		if (svc == null || !svc.Endpoints.Any()) return null;
		var ep = svc.PickEndpoint();
		using var client = _http.CreateClient();
		client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
		client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
		using var req = new HttpRequestMessage(new HttpMethod(method), path);
		if (body != null)
			req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
		using var res = await client.SendAsync(req);
		if (!res.IsSuccessStatusCode) return null;
		return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
	}

	private async Task<InternalUser?> UserAsync(long id)
	{
		try { return await _users.GetByIdAsync(id); }
		catch { return null; }
	}

	private static long G(JsonElement e, string name) =>
		e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;

	private static string GS(JsonElement e, string name) =>
		e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

	private static string Stamp(string? v)
	{
		if (DateTime.TryParse(v, out var d)) return d.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
		return "";
	}

	public class MultiFollowRequest { public long userId { get; set; } public long[]? otherUserIds { get; set; } }

	/// <summary>
	/// Follow relations between one player and everyone else in the server (ServerSocialScript, game server side).
	/// </summary>
	[HttpPost("/user/multi-following-exists")]
	public async Task<IActionResult> MultiFollowing([FromBody] MultiFollowRequest body)
	{
		var others = (body?.otherUserIds ?? Array.Empty<long>()).Where(x => x > 0 && x != body!.userId).Distinct().Take(200).ToArray();
		if (body == null || body.userId <= 0) return Ok(new { success = false, FollowingDetails = Array.Empty<object>() });
		var rows = await Task.WhenAll(others.Select(async o =>
		{
			using var r = await CallAsync("friends", "GET", "/i1/relations?userId=" + body.userId + "&otherUserId=" + o);
			var a = r != null && r.RootElement.TryGetProperty("userFollowsOther", out var x) && x.ValueKind == JsonValueKind.True;
			var b = r != null && r.RootElement.TryGetProperty("otherFollowsUser", out var y) && y.ValueKind == JsonValueKind.True;
			return (object)new { UserId1 = body.userId, UserId2 = o, User1FollowsUser2 = a, User2FollowsUser1 = b };
		}));
		return Ok(new { success = true, FollowingDetails = rows });
	}

	/// <summary>
	/// Gets a user by id.
	/// </summary>
	[HttpGet("/users/{userId:long}")]
	public async Task<IActionResult> User(long userId)
	{
		var u = await UserAsync(userId);
		if (u == null) return Missing("The user is invalid.");
		return Ok(new { Id = u.Id, Username = u.Name });
	}

	/// <summary>
	/// Gets a user by name. Unknown names answer 200 with success=false like 2021 (studio game settings
	/// permissions and GetUserIdFromNameAsync both read that).
	/// </summary>
	[HttpGet("/users/get-by-username")]
	public async Task<IActionResult> ByName([FromQuery] string? username)
	{
		InternalUser? u = null;
		if (!string.IsNullOrWhiteSpace(username))
			try { u = await _users.GetByUsernameAsync(username.Trim()); } catch { }
		if (u == null) return Ok(new { success = false, errorMessage = "User not found" });
		return Ok(new { Id = u.Id, Username = u.Name, AvatarUri = (string?)null, AvatarFinal = false, IsOnline = false });
	}

	/// <summary>
	/// Gets friends page.
	/// </summary>
	[HttpGet("/users/{userId:long}/friends")]
	public async Task<IActionResult> Friends(long userId, [FromQuery] int? page)
	{
		if (await UserAsync(userId) == null) return Missing("The user is invalid.");
		using var doc = await CallAsync("friends", "GET", "/i1/users/" + userId + "/friends");
		if (doc == null) return Ok(Array.Empty<object>());
		var ids = doc.RootElement.GetProperty("friendIds").EnumerateArray().Select(x => x.GetInt64()).ToList();
		var out_ = new List<object>();
		foreach (var id in ids.Skip(Math.Max(0, (page ?? 1) - 1) * 100).Take(100))
		{
			var f = await UserAsync(id);
			if (f != null) out_.Add(new { Id = f.Id, Username = f.Name, AvatarUri = "", AvatarFinal = true, IsOnline = false });
		}
		return Ok(out_);
	}

	/// <summary>
	/// Sends a friend request.
	/// </summary>
	[HttpPost("/user/request-friendship")]
	public async Task<IActionResult> RequestFriend([FromQuery] long? recipientUserId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (recipientUserId == null || recipientUserId == me || await UserAsync(recipientUserId.Value) == null)
			return Missing("The user is invalid.");
		using var doc = await CallAsync("friends", "GET", "/i1/users/" + me.Value + "/friends");
		var already = doc != null && doc.RootElement.GetProperty("friendIds").EnumerateArray().Any(x => x.GetInt64() == recipientUserId.Value);
		if (!already)
			await CallAsync("friends", "POST", "/i1/requests", new { a = me.Value, b = recipientUserId.Value });
		return Ok(new { success = true, message = "Success" });
	}

	/// <summary>
	/// Accepts a friend request.
	/// </summary>
	[HttpPost("/user/accept-friend-request")]
	public async Task<IActionResult> AcceptFriend([FromQuery] long? requesterUserId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (requesterUserId == null) return Missing();
		await CallAsync("friends", "DELETE", "/i1/requests", new { a = requesterUserId.Value, b = me.Value });
		await CallAsync("friends", "POST", "/i1/friendships", new { a = me.Value, b = requesterUserId.Value });
		return Ok(new { success = true, message = "Success" });
	}

	/// <summary>
	/// Declines a friend request.
	/// </summary>
	[HttpPost("/user/decline-friend-request")]
	public async Task<IActionResult> DeclineFriend([FromQuery] long? requesterUserId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (requesterUserId == null) return Missing();
		await CallAsync("friends", "DELETE", "/i1/requests", new { a = requesterUserId.Value, b = me.Value });
		return Ok(new { success = true, message = "Success" });
	}

	/// <summary>
	/// Removes a friend.
	/// </summary>
	[HttpPost("/user/unfriend")]
	public async Task<IActionResult> Unfriend([FromQuery] long? friendUserId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (friendUserId == null) return Missing();
		await CallAsync("friends", "DELETE", "/i1/friendships", new { a = me.Value, b = friendUserId.Value });
		return Ok(new { success = true, message = "Success" });
	}

	/// <summary>
	/// Counts friends.
	/// </summary>
	[HttpGet("/user/get-friendship-count")]
	public async Task<IActionResult> FriendCount([FromQuery] long? userId)
	{
		if (userId == null) return Missing();
		using var doc = await CallAsync("friends", "GET", "/i1/users/" + userId.Value + "/friend-count");
		return Ok(new { success = true, message = "Success", count = doc == null ? 0 : G(doc.RootElement, "count") });
	}

	/// <summary>
	/// Checks following.
	/// </summary>
	[HttpGet("/user/following-exists")]
	public async Task<IActionResult> FollowingExists([FromQuery] long? userId, [FromQuery] long? followerUserId)
	{
		if (userId == null || followerUserId == null)
			return Ok(new { success = true, message = "Success", isFollowing = false });
		using var doc = await CallAsync("friends", "GET",
			"/i1/follows/exists?followerId=" + followerUserId.Value + "&followeeId=" + userId.Value);
		var on = doc != null && doc.RootElement.TryGetProperty("following", out var v) && v.ValueKind == JsonValueKind.True;
		return Ok(new { success = true, message = "Success", isFollowing = on });
	}

	/// <summary>
	/// Follows a user.
	/// </summary>
	[HttpPost("/user/follow")]
	public async Task<IActionResult> Follow([FromQuery] long? followedUserId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (followedUserId == null || followedUserId == me) return Missing();
		await CallAsync("friends", "POST", "/i1/follows", new { a = me.Value, b = followedUserId.Value });
		return Ok(new { success = true, message = "Success" });
	}

	/// <summary>
	/// Unfollows a user.
	/// </summary>
	[HttpPost("/user/unfollow")]
	public async Task<IActionResult> Unfollow([FromQuery] long? followedUserId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (followedUserId == null) return Missing();
		await CallAsync("friends", "DELETE", "/i1/follows", new { a = me.Value, b = followedUserId.Value });
		return Ok(new { success = true, message = "Success" });
	}

	/// <summary>
	/// Gets groups.
	/// </summary>
	[HttpGet("/users/{userId:long}/groups")]
	public async Task<IActionResult> UserGroups(long userId)
	{
		using var doc = await CallAsync("groups", "GET", "/i1/users/" + userId + "/groups");
		if (doc == null) return Ok(Array.Empty<object>());
		var out_ = new List<object>();
		foreach (var m in doc.RootElement.GetProperty("data").EnumerateArray())
		{
			var g = m.GetProperty("group");
			var r = m.GetProperty("role");
			out_.Add(new
			{
				Id = G(g, "id"),
				Name = GS(g, "name"),
				EmblemId = G(g, "emblemId"),
				EmblemUrl = "http://www.rophix.lol/asset/?id=" + G(g, "emblemId"),
				Rank = (int)G(r, "rank"),
				Role = GS(r, "name"),
				IsInClan = false,
				IsPrimary = m.TryGetProperty("isPrimary", out var p) && p.ValueKind == JsonValueKind.True
			});
		}
		return Ok(out_);
	}

	/// <summary>
	/// Gets a group.
	/// </summary>
	[HttpGet("/groups/{groupId}")]
	public async Task<IActionResult> Group(long groupId)
	{
		using var doc = await CallAsync("groups", "GET", "/i1/groups/" + groupId + "/members");
		if (doc == null || doc.RootElement.GetProperty("group").ValueKind == JsonValueKind.Null)
			return Missing("The group is invalid.");
		var g = doc.RootElement.GetProperty("group");
		var ownerId = G(g, "ownerId");
		var owner = await UserAsync(ownerId);
		return Ok(new
		{
			Name = GS(g, "name"),
			Id = G(g, "id"),
			Owner = new { Name = owner == null ? "" : owner.Name, Id = ownerId },
			EmblemUrl = "http://www.rophix.lol/asset/?id=" + G(g, "emblemId"),
			Description = GS(g, "description"),
			Roles = new[] { new { Name = "Owner", Rank = 255 }, new { Name = "Member", Rank = 1 } }
		});
	}

	/// <summary>
	/// Gets allies.
	/// </summary>
	[HttpGet("/groups/{groupId}/allies")]
	public IActionResult Allies(long groupId) =>
		Ok(new { Groups = Array.Empty<object>(), FinalPage = true });

	/// <summary>
	/// Gets enemies.
	/// </summary>
	[HttpGet("/groups/{groupId}/enemies")]
	public IActionResult Enemies(long groupId) =>
		Ok(new { Groups = Array.Empty<object>(), FinalPage = true });

	/// <summary>
	/// Gets own robux.
	/// </summary>
	[HttpGet("/my/balance")]
	public async Task<IActionResult> Balance()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		using var doc = await CallAsync("economy", "GET", "/i1/balances/" + me.Value);
		return Ok(new { robux = doc == null ? 0 : G(doc.RootElement, "robux") });
	}

	/// <summary>
	/// Gets incoming counts.
	/// </summary>
	[HttpGet("/incoming-items/counts")]
	public async Task<IActionResult> Incoming()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		using var fr = await CallAsync("friends", "GET", "/i1/requests/incoming?userId=" + me.Value);
		using var pm = await CallAsync("privatemessages", "GET", "/i1/unread-count?userId=" + me.Value);
		return Ok(new
		{
			unreadMessageCount = pm == null ? 0 : G(pm.RootElement, "count"),
			friendRequestsCount = fr == null ? 0 : G(fr.RootElement, "count")
		});
	}

	private static readonly Dictionary<int, string> TypeNames = new()
	{
		{ 1, "Image" }, { 2, "TeeShirt" }, { 3, "Audio" }, { 4, "Mesh" }, { 5, "Lua" },
		{ 8, "Hat" }, { 9, "Place" }, { 10, "Model" }, { 11, "Shirt" }, { 12, "Pants" },
		{ 13, "Decal" }, { 17, "Head" }, { 18, "Face" }, { 19, "Gear" }, { 21, "Badge" },
		{ 24, "Animation" }, { 27, "Torso" }, { 28, "RightArm" }, { 29, "LeftArm" },
		{ 30, "LeftLeg" }, { 31, "RightLeg" }, { 32, "Package" }, { 34, "GamePass" },
	};

	/// <summary>
	/// Gets marketplace product info.
	/// </summary>
	[HttpGet("/marketplace/productinfo")]
	public async Task<IActionResult> ProductInfo([FromQuery] long? assetId)
	{
		if (assetId == null) return Missing();
		if (await HttpContext.RequestServices.GetRequiredService<HiddenAssets>().IsHiddenAsync(assetId.Value)) return Missing("The asset is invalid."); // next version of an unopened gift
		using var doc = await CallAsync("assetdelivery", "GET", "/i1/assets/" + assetId.Value);
		if (doc == null) return Missing("The asset is invalid.");
		var a = doc.RootElement;
		using var listing = await CallAsync("catalog", "GET", "/i1/items/" + assetId.Value); // null when unlisted
		var i = listing?.RootElement;
		bool LB(string n) => i is { } e && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
		var creatorId = i is { } ci ? G(ci, "creatorId") : G(a, "creatorId");
		// 2 = group (group games' places), a group id looked up as a user named some random account
		var isGroup = (i is { } ct && G(ct, "creatorType") == 2) || (G(a, "creatorType") == 2 && G(a, "creatorId") == creatorId);
		var creatorName = "";
		if (isGroup)
		{
			using var g = await CallAsync("groups", "GET", "/i1/groups/" + creatorId);
			if (g != null) creatorName = GS(g.RootElement, "name");
		}
		else creatorName = (await UserAsync(creatorId))?.Name ?? "";
		long? stock = i is { } si && si.TryGetProperty("stock", out var sv) && sv.ValueKind == JsonValueKind.Number ? sv.GetInt64() : null;
		var created = i is { } c1 && c1.TryGetProperty("created", out var cv) ? cv.GetString() : (a.TryGetProperty("created", out var c) ? c.GetString() : null);
		var updated = i is { } u1 && u1.TryGetProperty("updated", out var uv) ? uv.GetString() : created;
		return Ok(new
		{
			TargetId = assetId.Value,
			ProductType = "User Product",
			AssetId = assetId.Value,
			ProductId = assetId.Value,
			Name = i is { } n1 ? GS(n1, "name") : GS(a, "name"),
			Description = i is { } d1 ? GS(d1, "description") : "",
			AssetTypeId = (int)G(a, "assetTypeId"),
			Creator = new { Id = creatorId, Name = creatorName, CreatorType = isGroup ? "Group" : "User", CreatorTargetId = creatorId },
			IconImageAssetId = 0,
			Created = Stamp(created),
			Updated = Stamp(updated),
			PriceInRobux = i is { } p1 ? G(p1, "priceRobux") : 0,
			PriceInTickets = (long?)null,
			Sales = i is { } s1 ? G(s1, "sales") : 0,
			IsNew = false,
			IsForSale = LB("isForSale") && (stock == null || stock > 0),
			IsPublicDomain = false,
			IsLimited = LB("isLimited"),
			IsLimitedUnique = LB("isLimitedUnique"),
			Remaining = LB("isLimitedUnique") ? stock : null,
			MinimumMembershipLevel = 0,
			ContentRatingTypeId = 0
		});
	}

	/// <summary>
	/// Asset details (2022 MarketplaceService:GetProductInfo), same body as productinfo.
	/// </summary>
	[HttpGet("/v2/assets/{assetId:long}/details")]
	public Task<IActionResult> AssetDetails(long assetId) => ProductInfo(assetId);

	/// <summary>
	/// Universe of a place.
	/// </summary>
	[HttpGet("/universes/v1/places/{placeId:long}/universe")]
	public async Task<IActionResult> PlaceUniverse(long placeId)
	{
		using var doc = await CallAsync("games", "GET", "/i1/places/" + placeId);
		return Ok(new { universeId = doc == null ? (long?)null : G(doc.RootElement, "universeId") });
	}

	/// <summary>
	/// Checks asset ownership.
	/// </summary>
	[HttpGet("/ownership/hasasset")]
	public async Task<IActionResult> HasAsset([FromQuery] long? userId, [FromQuery] long? assetId)
	{
		if (userId == null || assetId == null) return Ok(false);
		if (await HttpContext.RequestServices.GetRequiredService<HiddenAssets>().IsHiddenAsync(assetId.Value)) return Ok(false); // next version of an unopened gift
		using var doc = await CallAsync("inventory", "GET",
			"/i1/ownerships/check?userId=" + userId.Value + "&assetId=" + assetId.Value);
		if (doc != null && doc.RootElement.TryGetProperty("owns", out var v) && v.ValueKind == JsonValueKind.True) return Ok(true);
		// old scripts check passes through hasasset too
		using var pass = await CallAsync("games", "GET", "/i1/game-passes/" + assetId.Value + "/owners/" + userId.Value);
		return Ok(pass != null && pass.RootElement.TryGetProperty("owns", out var pv) && pv.ValueKind == JsonValueKind.True);
	}

	/// <summary>
	/// www user search json (studio game settings permissions, old people search).
	/// </summary>
	[HttpGet("/search/users/results")]
	public async Task<IActionResult> SearchUsers([FromQuery] string? keyword, [FromQuery] int? maxRows, [FromQuery] int? startIndex)
	{
		var kw = (keyword ?? "").Trim();
		var rows = Math.Clamp(maxRows ?? 12, 1, 100);
		var start = Math.Max(startIndex ?? 0, 0);
		var results = new List<object>();
		if (kw.Length >= 3)
		{
			using var doc = await CallAsync("users", "GET", "/v1/users/search?keyword=" + Uri.EscapeDataString(kw) + "&limit=100");
			if (doc != null && doc.RootElement.TryGetProperty("data", out var data))
				foreach (var u in data.EnumerateArray().Skip(start).Take(rows))
				{
					var id = G(u, "id");
					results.Add(new
					{
						UserId = id, Name = GS(u, "name"), DisplayName = GS(u, "displayName"), Blurb = "", PreviousUserNamesCsv = "",
						IsOnline = false, LastLocation = (string?)null, UserProfilePageUrl = "/users/" + id + "/profile",
						LastSeenDate = (string?)null, PrimaryGroup = "", PrimaryGroupUrl = ""
					});
				}
		}
		// studio treats a missing list as "search failed" and falls back to get-by-username
		return Ok(new { Keyword = kw, StartIndex = start, MaxRows = rows, TotalResults = results.Count, UserSearchResults = results.Count > 0 ? results : null });
	}

	/// <summary>
	/// Checks manage permission. Places go by their game: anyone who can edit it (owner, group ManageGroupGames,
	/// team create collaborator) counts, which is what game servers and studio use to gate server output and
	/// dev console commands; other assets by creator.
	/// </summary>
	[HttpGet("/users/{userId:long}/canmanage/{assetId:long}")]
	public async Task<IActionResult> CanManage(long userId, long assetId)
	{
		using (var game = await CallAsync("games", "GET", "/i1/places/" + assetId + "/canmanage/" + userId))
			if (game != null && game.RootElement.TryGetProperty("canManage", out var cm))
			{
				var edit = game.RootElement.TryGetProperty("canEdit", out var ce) && ce.ValueKind == JsonValueKind.True;
				return Ok(new Dictionary<string, object?> { ["Success"] = true, ["CanManage"] = edit || cm.ValueKind == JsonValueKind.True });
			}
		using var doc = await CallAsync("assetdelivery", "GET", "/i1/assets/" + assetId);
		if (doc == null) return Missing("The asset is invalid.");
		return Ok(new Dictionary<string, object?> { ["Success"] = true, ["CanManage"] = G(doc.RootElement, "creatorId") == userId });
	}

	/// <summary>
	/// Lists asset versions.
	/// </summary>
	[HttpGet("/assets/{id:long}/versions")]
	public async Task<IActionResult> Versions(long id, [FromQuery] long? placeId, [FromQuery] int? page)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		using var info = await CallAsync("assetdelivery", "GET", "/i1/assets/" + id);
		if (info == null || G(info.RootElement, "creatorId") != me.Value)
			return new ObjectResult(new { errors = new[] { new { code = 0, message = "Forbidden" } } }) { StatusCode = 403 }; // must manage
		using var doc = await CallAsync("assetdelivery", "GET", "/i1/assets/" + id + "/versions");
		if (doc == null) return Ok(Array.Empty<object>());
		long? parent = null;
		var out_ = new List<object>();
		foreach (var v in doc.RootElement.GetProperty("data").EnumerateArray())
		{
			out_.Add(new
			{
				Id = G(v, "id"),
				AssetId = G(v, "assetId"),
				VersionNumber = G(v, "version"),
				RawContentId = G(v, "id"),
				ParentAssetVersionId = parent,
				CreatorType = G(info.RootElement, "creatorType"),
				CreatorTargetId = me.Value,
				CreatingUniverseId = (long?)null,
				Created = Stamp(v.TryGetProperty("created", out var c) ? c.GetString() : null),
				Updated = Stamp(v.TryGetProperty("created", out var c2) ? c2.GetString() : null)
			});
			parent = G(v, "id");
		}
		return Ok(out_);
	}

	/// <summary>
	/// Awards a badge to a user.
	/// </summary>
	[HttpPost("/assets/award-badge")]
	[RccOnly]
	public async Task<IActionResult> AwardBadge([FromQuery] long? userId, [FromQuery] long? badgeId, [FromQuery] long? placeId)
	{
		if (userId == null || badgeId == null) return Missing("The badge is invalid.");
		using var res = await CallAsync("badges", "POST", "/i1/awards", new { userId, badgeId });
		if (res == null) return Missing("The badge is invalid.");
		var name = res.RootElement.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
		var u = await UserAsync(userId.Value);
		return Content((u == null ? "user" : u.Name) + " won \"" + name + "\" award!", "text/plain");
	}

	/// <summary>
	/// Device info stub.
	/// </summary>
	[HttpGet("/reference/deviceinfo")]
	public IActionResult DeviceInfo()
	{
		var ua = Request.Headers.UserAgent.ToString();
		var win = ua.Contains("Windows", StringComparison.OrdinalIgnoreCase);
		var mac = ua.Contains("Mac", StringComparison.OrdinalIgnoreCase);
		return Ok(new
		{
			PlatformType = win ? "Windows" : mac ? "Mac" : "",
			DeviceType = "Computer",
			OperatingSystemType = win ? "Windows" : mac ? "macOS" : ""
		});
	}

	/// <summary>
	/// Blocks a user.
	/// </summary>
	[HttpPost("/userblock/block")]
	public async Task<IActionResult> Block([FromQuery] long? userId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (userId == null || userId == me) return Missing();
		await _own.ExecAsync("own",
			"IF NOT EXISTS (SELECT * FROM Blocks WHERE BlockerId = @a AND BlockedId = @b) INSERT INTO Blocks (BlockerId, BlockedId, Created) VALUES (@a, @b, SYSUTCDATETIME())",
			("@a", me.Value), ("@b", userId.Value));
		return Ok(new { success = true });
	}

	/// <summary>
	/// Unblocks a user.
	/// </summary>
	[HttpPost("/userblock/unblock")]
	public async Task<IActionResult> Unblock([FromQuery] long? userId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (userId == null) return Missing();
		await _own.ExecAsync("own", "DELETE FROM Blocks WHERE BlockerId = @a AND BlockedId = @b",
			("@a", me.Value), ("@b", userId.Value));
		return Ok(new { success = true });
	}

	public class PurchaseReport
	{
		public List<string>? transactionIds { get; set; }
	}

	/// <summary>
	/// Accepts windows store purchase receipts.
	/// </summary>
	[HttpPost("/windows/v1/report-purchase")]
	public IActionResult ReportPurchase([FromBody] PurchaseReport? body,
		[FromQuery] string? receipt, [FromQuery] bool? isRetry) => Ok(new { success = true }); // no store validation yet
}
