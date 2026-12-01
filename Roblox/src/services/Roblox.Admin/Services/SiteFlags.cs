namespace Roblox.Admin.Services;

/// <summary>
/// Site-wide switches in ClientSettings Data/flags/SiteFlags.json. The gateway enforces them
/// (Roblox.Gateway Middleware/SiteFlags.cs), the site reads them from /v2/settings/application/Site.
/// Keep the keys in sync with the gateway.
/// </summary>
public static class SiteFlags
{
	public const string File = "SiteFlags.json";

	public record Def(string Key, string Type, string Group, string Default);

	public static readonly Def[] All =
	{
		new("FFlagSiteMaintenance", "bool", "site", "False"),
		new("FStringSiteMaintenanceMessage", "string", "site", ""),
		new("FStringSiteMaintenanceEnd", "datetime", "site", ""),
		new("FStringSiteAlertText", "string", "site", ""),
		new("FFlagLoginEnabled", "bool", "accounts", "True"),
		new("FFlagSignupEnabled", "bool", "accounts", "True"),
		new("FFlagDiscordLoginEnabled", "bool", "accounts", "True"),
		new("FFlagDiscordPasswordResetEnabled", "bool", "accounts", "True"),
		new("FFlagCatalogPurchasesEnabled", "bool", "economy", "True"),
		new("FFlagTradingEnabled", "bool", "economy", "True"),
		new("FFlagGameJoinEnabled", "bool", "games", "True"),
		new("FFlagLauncherAnticheatRequired", "bool", "games", "False"), // kick windows players whose launcher anticheat stops heartbeating
		new("FFlagStudioPublishEnabled", "bool", "games", "True"),
		new("FFlagAssetUploadsEnabled", "bool", "games", "True"),
		new("FFlagUserAdsEnabled", "bool", "games", "True"),
		new("FFlagChatEnabled", "bool", "social", "True"),
		new("FFlagPrivateMessagesEnabled", "bool", "social", "True"),
		new("FFlagFriendRequestsEnabled", "bool", "social", "True"),
		new("FFlagGroupCreationEnabled", "bool", "social", "True"),
		new("FFlagGroupWallEnabled", "bool", "social", "True"),
		new("FFlagGroupJoinsEnabled", "bool", "social", "True"),
		new("FFlagGroupPayoutsEnabled", "bool", "economy", "True"),
		new("FFlagResaleEnabled", "bool", "economy", "True"),
		new("FFlagPaymentsEnabled", "bool", "payments", "True"),
		new("FFlagGiftCardRedeemEnabled", "bool", "payments", "True"),
		new("FFlagPromoCodesEnabled", "bool", "payments", "True"),
		new("FFlagToyCodesEnabled", "bool", "payments", "True"),
		new("FFlagRobuxPurchasesEnabled", "bool", "payments", "True"),
		new("FFlagPremiumPurchasesEnabled", "bool", "payments", "True"),
		new("FFlagStarCodesEnabled", "bool", "payments", "True"),
		new("FFlagStripeCheckoutEnabled", "bool", "payments", "False"),
		new("FFlagCryptoCheckoutEnabled", "bool", "payments", "False"),
		new("FFlagUsernameChangesEnabled", "bool", "accounts", "True"),
		new("FFlagProfileEditingEnabled", "bool", "accounts", "True"),
		new("FFlagAvatarEditingEnabled", "bool", "accounts", "True"),
	};
}
