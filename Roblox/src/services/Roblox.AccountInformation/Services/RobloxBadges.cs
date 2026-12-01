using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.AccountInformation.Database;
using Roblox.ServiceDiscovery;

namespace Roblox.AccountInformation.Services;

/// <summary>
/// 2021 roblox badges. Administrator, friendship, veteran and welcome to the club are worked out live,
/// the rest (official model maker, homestead, bricksmith, retired ones) are hand awarded from the admin panel.
/// </summary>
public class RobloxBadges
{

	public record Badge(int Id, string Name, string Description);

	// ids and texts from /info/roblox-badges, same order 2021 profiles listed them
	public static readonly Badge[] All =
	{
		new(1, "Administrator", "This badge identifies an account as belonging to a Rophix administrator. Only official Rophix administrators will possess this badge. If someone claims to be an admin, but does not have this badge, they are potentially trying to mislead you. If this happens, please report abuse and we will delete the imposter's account."),
		new(18, "Welcome To The Club", "This badge is awarded to players who have ever belonged to the illustrious Builders Club. These players are part of a long tradition of Rophix greatness."),
		new(12, "Veteran", "This badge recognizes members who have played Rophix for one year or more. They are stalwart community members who have stuck with us over countless releases, and have helped shape the Rophix community."),
		new(2, "Friendship", "This badge is given to players who have embraced the Rophix community and have made at least 20 friends. People who have this badge are good people to know and can probably help you out if you are having trouble."),
		new(17, "Official Model Maker", "This badge is awarded to players whose creations are so awesome, Rophix endorsed them. Owners of this badge probably have great scripting and building skills."),
		new(7, "Bricksmith", "The Bricksmith badge is earned by having a popular personal place. Once your place has been visited 1000 times, you will receive this award. Rophixians with Bricksmith badges are accomplished builders who were able to create a place that people wanted to explore a thousand times. They no doubt know a thing or two about putting bricks together."),
		new(6, "Homestead", "The homestead badge is earned by having your personal place visited 100 times. Players who achieve this have demonstrated their ability to build cool things that other Rophixians were interested enough to check out. Get a jump-start on earning this reward by inviting people to come visit your place."),
		new(14, "Ambassador", "This badge was awarded during the Ambassador Program, which ran from 2009 to 2012. It has been retired and is no longer attainable."),
		new(8, "Inviter", "This badge was awarded during the Inviter Program, which ran from 2009 to 2013. It has been retired and is no longer attainable."),
		new(5, "Bloxxer", "This badge was granted when a player scored at least 250 victories, and fewer than 250 wipeouts, in games that use classic combat scripts. It was retired Summer 2015 and is no longer attainable."),
		new(4, "Warrior", "This badge was granted when a player scored 100 or more victories in games that use classic combat scripts. It was retired Summer 2015 and is no longer attainable."),
		new(3, "Combat Initiation", "This badge was granted when a player scored 10 victories in games that use classic combat scripts. It was retired Summer 2015 and is no longer attainable."),
	};

	// worked out live, cant be granted by hand
	public static readonly HashSet<int> Automatic = new() { 1, 2, 6, 7, 12, 18 }; // 6 homestead 100 visits, 7 bricksmith 1000

	private readonly AppDbContext _db;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;
	private readonly long[] _admins;

	public RobloxBadges(AppDbContext db, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_db = db;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
		_admins = config.GetSection("RobloxBadges:Administrators").Get<long[]>() ?? Array.Empty<long>();
	}

	private async Task<JsonDocument?> GetAsync(string service, string path)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(5);
			using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + path);
			req.Headers.Add("X-Internal-Key", _key);
			using var res = await client.SendAsync(req);
			if (!res.IsSuccessStatusCode) return null;
			return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		}
		catch { return null; }
	}

	/// <summary>
	/// Badges the user holds, in display order. A lookup that fails just leaves that badge out.
	/// </summary>
	public async Task<List<Badge>> ForUserAsync(long userId)
	{
		// automatic badges come only from the live checks below, an old hand grant of one doesn't count
		var have = new HashSet<int>((await _db.RobloxBadgeGrants.Where(x => x.UserId == userId).Select(x => x.BadgeId).ToListAsync()).Where(id => !Automatic.Contains(id)));
		if (_admins.Contains(userId)) have.Add(1);

		var friends = GetAsync("friends", "/i1/users/" + userId + "/friend-count");
		var user = GetAsync("users", "/v1/users/" + userId);
		var premium = GetAsync("premiumfeatures", "/i1/users/" + userId + "/membership");
		var visits = GetAsync("games", "/i1/users/" + userId + "/place-visits");
		using (var f = await friends)
			if (f != null && f.RootElement.TryGetProperty("count", out var c) && c.GetInt32() >= 20) have.Add(2);
		using (var u = await user)
			if (u != null && u.RootElement.TryGetProperty("created", out var cr) && cr.TryGetDateTime(out var created)
				&& DateTime.UtcNow - DateTime.SpecifyKind(created, DateTimeKind.Utc) >= TimeSpan.FromDays(365)) have.Add(12); // users stores utc without a Z
		using (var p = await premium)
			if (p != null && p.RootElement.TryGetProperty("hadMembership", out var h) && h.GetBoolean()) have.Add(18);
		// visits summed over all their own games
		using (var v = await visits)
			if (v != null && v.RootElement.TryGetProperty("visits", out var n))
			{
				if (n.GetInt64() >= 100) have.Add(6);
				if (n.GetInt64() >= 1000) have.Add(7);
			}

		return All.Where(b => have.Contains(b.Id)).ToList();
	}
}
