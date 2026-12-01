using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.AccountSettings.Database;
using Roblox.AccountSettings.Database.Models;
using Roblox.ServiceDiscovery;

namespace Roblox.AccountSettings.Services;

// 2021 enums (spec numbers are the index in these lists)
public static class Enums
{
	public static readonly string[] PrivacyLevel = { "", "NoOne", "Friends", "FriendsAndFollowing", "FriendsFollowingAndFollowers", "AllAuthenticatedUsers", "AllUsers" };
	public static readonly string[] TradePrivacy = { "Undefined", "Disabled", "NoOne", "Friends", "TopFriends", "Following", "Followers", "All" };
	public static readonly string[] TradeValue = { "Undefined", "None", "Low", "Medium", "High" };
	public static readonly string[] Themes = { "Light", "Dark", "OG" }; // OG = 2016 site shell, web only

	// takes the name or the spec number, null when it is neither
	public static string? Parse(JsonElement v, string[] allowed, int min = 0)
	{
		if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n >= min && n < allowed.Length && allowed[n] != "") return allowed[n];
		if (v.ValueKind == JsonValueKind.String)
		{
			var s = v.GetString() ?? "";
			var hit = allowed.Skip(min).FirstOrDefault(a => a != "" && string.Equals(a, s, StringComparison.OrdinalIgnoreCase));
			if (hit != null) return hit;
			if (int.TryParse(s, out var m) && m >= min && m < allowed.Length && allowed[m] != "") return allowed[m];
		}
		return null;
	}
}

public record Relation(bool Friends, bool TargetFollowsActor, bool ActorFollowsTarget);

public class Privacy
{

	private readonly AppDbContext _db;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public Privacy(AppDbContext db, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_db = db;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	public async Task<UserSettings> GetAsync(long userId) =>
		await _db.Settings.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId) ?? new UserSettings { UserId = userId };

	public async Task<UserSettings> EditAsync(long userId, Action<UserSettings> change)
	{
		var row = await _db.Settings.FirstOrDefaultAsync(x => x.UserId == userId);
		if (row == null) { row = new UserSettings { UserId = userId }; _db.Settings.Add(row); }
		change(row);
		row.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return row;
	}

	public Task<bool> BlockedEitherWayAsync(long a, long b) =>
		_db.Blocks.AnyAsync(x => (x.UserId == a && x.BlockedUserId == b) || (x.UserId == b && x.BlockedUserId == a));

	// friends service knows friendships + follows
	public async Task<Relation> RelationAsync(long actor, long target)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync("friends");
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(10);
			client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
			var json = await client.GetStringAsync("http://" + ep.Host + ":" + ep.Port + "/i1/relations?userId=" + target + "&otherUserId=" + actor);
			using var doc = JsonDocument.Parse(json);
			var r = doc.RootElement;
			return new Relation(r.GetProperty("friends").GetBoolean(), r.GetProperty("userFollowsOther").GetBoolean(), r.GetProperty("otherFollowsUser").GetBoolean());
		}
		catch { return new Relation(false, false, false); } // unknown = most private answer
	}

	// does the target's setting let the actor through
	public async Task<(bool allowed, string reason)> CheckAsync(string setting, long actor, long target)
	{
		if (actor == target) return (true, "");
		if (await BlockedEitherWayAsync(actor, target)) return (false, "Blocked");
		var s = await GetAsync(target);
		string level = setting switch
		{
			"privateMessage" => s.PrivateMessagePrivacy,
			"appChat" => s.AppChatPrivacy,
			"gameChat" => s.GameChatPrivacy,
			"inventory" => s.InventoryPrivacy,
			"trade" => s.TradePrivacy,
			"followMe" => s.FollowMePrivacy,
			_ => "NoOne"
		};
		return await CheckLevelAsync(level, actor, target, false);
	}

	// same rules for settings stored elsewhere, like accountinformation's social visibility
	public async Task<(bool allowed, string reason)> CheckLevelAsync(string level, long actor, long target, bool checkBlocks = true)
	{
		if (actor == target) return (true, "");
		if (checkBlocks && await BlockedEitherWayAsync(actor, target)) return (false, "Blocked");
		var ok = level switch
		{
			"AllUsers" or "All" => true,
			"AllAuthenticatedUsers" => actor > 0,
			_ when actor <= 0 => false, // signed out only passes the open levels
			"NoOne" or "Disabled" or "Undefined" => false,
			_ => await MatchAsync(level, actor, target)
		};
		return (ok, ok ? "" : "Privacy");
	}

	private async Task<bool> MatchAsync(string level, long actor, long target)
	{
		var r = await RelationAsync(actor, target);
		return level switch
		{
			"Friends" or "TopFriends" => r.Friends,
			"FriendsAndFollowing" or "Following" => r.Friends || r.TargetFollowsActor, // people the target follows
			"FriendsFollowingAndFollowers" or "Followers" => r.Friends || r.TargetFollowsActor || r.ActorFollowsTarget,
			_ => false
		};
	}

}
