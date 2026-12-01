namespace Roblox.Admin.Services;

/// <summary>
/// Every permission a role can hold. "*" holds all of them. Keys are what [Perm] names and the panel checks.
/// </summary>
public static class Permissions
{
	public static readonly (string Group, string[] Keys)[] All =
	{
		("general", new[] { "dashboard.view", "stats.view", "audit.view" }),
		("users", new[] { "users.view", "users.edit", "users.password", "users.robux", "users.items", "users.badges", "users.membership", "users.moderate", "users.message", "users.import" }),
		("moderation", new[] { "moderation.assets", "moderation.settings", "moderation.reports", "ads.moderate" }),
		("catalog", new[] { "catalog.view", "catalog.edit", "bundles.edit", "catalog.scrape" }),
		("assets", new[] { "assets.view", "assets.upload", "assets.edit", "assets.import" }),
		("games", new[] { "games.view", "games.edit", "games.import", "servers.view", "servers.manage", "servers.execute" }),
		("groups", new[] { "groups.view", "groups.edit" }),
		("economy", new[] { "economy.view", "economy.edit" }),
		("payments", new[] { "giftcards.view", "giftcards.create", "giftcards.manage", "starcodes.view", "starcodes.manage", "promocodes.view", "promocodes.manage", "toycodes.view", "toycodes.create", "toycodes.manage" }),
		("content", new[] { "news.post", "textfilter.edit" }),
		("client", new[] { "flags.view", "flags.edit", "siteflags.edit", "deploy.view", "deploy.publish" }),
		("system", new[] { "system.view", "system.restart", "system.logs", "thumbnails.manage" }),
		("access", new[] { "admins.manage", "settings.edit" }),
	};

	public static readonly HashSet<string> Keys = All.SelectMany(g => g.Keys).ToHashSet(StringComparer.Ordinal);

	public static bool Has(IReadOnlyCollection<string> held, string key) => held.Contains("*") || held.Contains(key);

	// roles made on first start; the owner role can't be edited or deleted
	public static readonly (string Name, string[] Perms)[] Defaults =
	{
		("Owner", new[] { "*" }),
		("Administrator", Keys.Where(k => k is not ("admins.manage" or "servers.execute" or "deploy.publish")).ToArray()),
		("Moderator", new[] { "dashboard.view", "stats.view", "users.view", "users.moderate", "users.message", "moderation.assets", "moderation.reports", "ads.moderate",
			"catalog.view", "assets.view", "games.view", "games.edit", "servers.view", "servers.manage", "groups.view", "groups.edit", "economy.view", "textfilter.edit" }),
		("Support", new[] { "dashboard.view", "users.view", "users.password", "users.items", "users.robux", "users.message", "catalog.view", "assets.view", "games.view", "groups.view", "economy.view" }),
		("Content", new[] { "dashboard.view", "catalog.view", "catalog.edit", "bundles.edit", "assets.view", "assets.upload", "assets.edit", "assets.import", "news.post", "moderation.assets" }),
	};
}
