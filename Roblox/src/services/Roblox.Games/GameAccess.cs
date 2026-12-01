using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Games.Database;
using Roblox.ServiceDiscovery;

namespace Roblox.Games;

// who may play a game (public / friends only / private, paid access) and private server renewals
public class GameAccess
{
	public const string PublicRule = "The game must be set to Public to allow private servers or paid access.";
	public const string PaidAccessRule = "Games with paid access can't have private servers.";
	public static readonly TimeSpan Period = TimeSpan.FromDays(30); // private server billing month

	private readonly AppDbContext _db;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly CreatorNames _creators;
	private readonly string _key;

	public GameAccess(AppDbContext db, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, CreatorNames creators)
	{
		_db = db;
		_resolver = resolver;
		_http = http;
		_creators = creators;
		_key = config["Internal:AccessKey"] ?? "";
	}

	public static bool IsPublic(Database.Models.Universe u) => u.IsActive && !u.IsFriendsOnly;
	// private servers need a public game without paid access
	public static bool ServersAllowed(Database.Models.Universe u) => u.AllowPrivateServers && IsPublic(u) && !u.IsForSale;
	// 2021 gear categories (catalog gear subcategories)
	public static readonly string[] GearCategories = { "MeleeWeapon", "RangedWeapon", "Explosive", "PowerUp", "NavigationEnhancer", "MusicalInstrument", "SocialItem", "BuildingTool", "Transport" };

	public static string[] GearList(Database.Models.Universe u) => !u.AllowGear || string.IsNullOrEmpty(u.AllowedGearCategories)
		? Array.Empty<string>() : u.AllowedGearCategories.Split(',', StringSplitOptions.RemoveEmptyEntries);

	public static string Privacy(Database.Models.Universe u) => !u.IsActive ? "Private" : u.IsFriendsOnly ? "FriendsOnly" : "Public";

	// owner, or a group role with ManageGroupGames (same rule as configuring the game)
	public async Task<bool> CanManageAsync(long me, Database.Models.Universe u)
	{
		if (u.CreatorType != "Group") return u.CreatorId == me;
		var (st, g) = await CallAsync("groups", HttpMethod.Get, "/i1/groups/" + u.CreatorId + "?userId=" + me);
		using var _g = g;
		return st == 200 && g != null && g.RootElement.TryGetProperty("permissions", out var p) && p.ValueKind == JsonValueKind.Object
			&& p.TryGetProperty("ManageGroupGames", out var v) && v.ValueKind == JsonValueKind.True;
	}

	// can open a team create session: managers plus the game's collaborators
	public async Task<bool> CanEditAsync(long me, Database.Models.Universe u) =>
		await _db.Editors.AnyAsync(e => e.UniverseId == u.Id && e.UserId == me) || await CanManageAsync(me, u);

	// a collaborator who is not a manager: the site lets them open the game in studio (while team create is on)
	// and nothing else, configuring the game and its places stays with CanManageAsync
	public async Task<bool> IsCollaboratorAsync(long me, Database.Models.Universe u) =>
		u.TeamCreateEnabled && await _db.Editors.AnyAsync(e => e.UniverseId == u.Id && e.UserId == me);

	public async Task<(int status, JsonDocument? doc)> CallAsync(string service, HttpMethod method, string path, object? body = null)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			if (svc == null || !svc.Endpoints.Any()) return (503, null);
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(30);
			using var req = new HttpRequestMessage(method, "http://" + ep.Host + ":" + ep.Port + path);
			req.Headers.Add("X-Internal-Key", _key);
			if (body != null) req.Content = JsonContent.Create(body);
			using var res = await client.SendAsync(req);
			var text = await res.Content.ReadAsStringAsync();
			return ((int)res.StatusCode, string.IsNullOrEmpty(text) ? null : JsonDocument.Parse(text));
		}
		catch { return (503, null); }
	}

	// textfilter (form post, like rcc): the under 13 version, the strictest. null = filter down
	public async Task<string?> FilterAsync(string text, long userId)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync("textfilter");
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(10);
			using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["text"] = text, ["userId"] = userId.ToString(), ["context"] = "3" }); // 3: site text, not a chat line
			using var res = await client.PostAsync("http://" + ep.Host + ":" + ep.Port + "/moderation/v2/filtertext", form);
			if (!res.IsSuccessStatusCode) return null;
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			return doc.RootElement.GetProperty("data").GetProperty("AgeUnder13").GetString();
		}
		catch { return null; }
	}

	public bool IsCreator(Database.Models.Universe u, long? me) => me != null && u.CreatorType == "User" && u.CreatorId == me;

	// creator's friend, or a member for group games
	public async Task<bool> IsFriendOrMemberAsync(Database.Models.Universe u, long me)
	{
		if (u.CreatorType == "Group")
		{
			var (st, g) = await CallAsync("groups", HttpMethod.Get, "/i1/groups/" + u.CreatorId + "?userId=" + me);
			using var _g = g;
			return st == 200 && g != null && g.RootElement.TryGetProperty("isMember", out var m) && m.ValueKind == JsonValueKind.True;
		}
		var (fs, f) = await CallAsync("friends", HttpMethod.Get, "/i1/users/" + u.CreatorId + "/friends");
		using var _f = f;
		return fs == 200 && f != null && f.RootElement.GetProperty("friendIds").EnumerateArray().Any(x => x.GetInt64() == me);
	}

	public Task<bool> OwnsAccessAsync(long universeId, long userId) => _db.AccessOwners.AnyAsync(a => a.UniverseId == universeId && a.UserId == userId);

	// 2021 PlayabilityStatus values
	public async Task<string> PlayabilityAsync(Database.Models.Universe u, long? me)
	{
		if (IsCreator(u, me)) return "Playable";
		if (!u.IsActive) return "UniverseRootPlaceIsPrivate"; // guests too, the page says "Sorry, this game is private."
		if (me == null) return "GuestProhibited";
		if (u.IsFriendsOnly && !await IsFriendOrMemberAsync(u, me.Value))
			return u.CreatorType == "Group" ? "InsufficientPermissionGroupOnly" : "InsufficientPermissionFriendsOnly";
		if (u.IsForSale && !await OwnsAccessAsync(u.Id, me.Value)) return "PurchaseRequired";
		return "Playable";
	}

	// charge through economy: buyer pays, creator gets 70% (group games: group funds)
	// sink: robux go to Roblox (video slots), the creator gets no cut
	public async Task<(bool ok, string reason, long balance)> ChargeAsync(long userId, long price, Database.Models.Universe u, long itemId, string itemName, string itemType, bool sink = false)
	{
		var (st, doc) = await CallAsync("economy", HttpMethod.Post, "/i1/charges", new
		{
			userId, price, sellerId = u.CreatorId, sellerType = u.CreatorType == "Group" ? 2 : 1,
			sellerName = await _creators.GetAsync(u.CreatorId, u.CreatorType), itemId, itemName, itemType, sink
		});
		using var _d = doc;
		if (doc == null) return (false, "TransactionFailed", 0);
		var r = doc.RootElement;
		return (r.GetProperty("ok").GetBoolean(), r.GetProperty("reason").GetString() ?? "", r.GetProperty("balance").GetInt64());
	}

	// lazy monthly renewal: when a paid server's month is up, charge again or switch it off
	public async Task RenewAsync(Database.Models.PrivateServer s)
	{
		var u = await _db.Universes.FirstOrDefaultAsync(x => x.Id == s.UniverseId);
		if (u == null) return;
		var changed = false;
		if (!ServersAllowed(u) && s.CancelReason != 3 && s.IsActive)
		{
			s.IsActive = false; s.SubscriptionActive = false; s.CancelReason = 3; changed = true;
		}
		while (s.Price > 0 && s.ExpiresAt != null && s.ExpiresAt <= DateTime.UtcNow && s.CancelReason == 0)
		{
			if (!s.SubscriptionActive || s.Price != u.PrivateServerPrice)
			{
				// cancelled or the developer changed the price: the server just expires
				s.IsActive = false; s.CancelReason = 1; s.SubscriptionActive = false; changed = true;
				break;
			}
			var (ok, _, _) = await ChargeAsync(s.OwnerId, s.Price, u, u.RootPlaceId, u.Name, "PrivateServer");
			if (!ok)
			{
				s.IsActive = false; s.SubscriptionActive = false; s.CancelReason = 2; changed = true;
				break;
			}
			s.ExpiresAt = s.ExpiresAt.Value + Period;
			changed = true;
		}
		if (changed)
		{
			s.Updated = DateTime.UtcNow;
			await _db.SaveChangesAsync();
		}
	}

	// paid access product id off the shared counter, made the first time paid access is on
	public async Task EnsurePaidProductAsync(Database.Models.Universe u)
	{
		if (u.PaidProductId != 0) return;
		var p = new Database.Models.Product { Kind = "GamePaidAccess", TargetId = u.Id };
		_db.Products.Add(p);
		await _db.SaveChangesAsync();
		u.PaidProductId = p.Id;
	}
}
