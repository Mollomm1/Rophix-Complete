namespace Roblox.Games.Database.Models;

// a game. the root place is what the game page and play button use
public class Universe
{
	public long Id { get; set; }
	public string Name { get; set; } = "";
	public string Description { get; set; } = "";
	public long CreatorId { get; set; }
	public string CreatorType { get; set; } = "User"; // User / Group
	public long RootPlaceId { get; set; }
	public bool IsActive { get; set; } // public; private games only show to their creator
	public bool IsFriendsOnly { get; set; } // active + friends only = only the creator's friends (group games: members) can play
	public bool IsForSale { get; set; } // paid access
	public long Price { get; set; }
	public long PaidProductId { get; set; } // off the shared product counter once paid access is first turned on
	public bool AllowPrivateServers { get; set; }
	public long PrivateServerPrice { get; set; }
	public string Genre { get; set; } = "All";
	public string AvatarType { get; set; } = "MorphToR15"; // MorphToR6, MorphToR15, PlayerChoice
	public bool AllowGear { get; set; }
	public string AllowedGearCategories { get; set; } = ""; // empty = all gear (when AllowGear), else csv of GearRules.Categories
	public bool IsCopyingAllowed { get; set; }
	public long IconImageId { get; set; } // image asset, 0 = auto generated from the start place
	public long Visits { get; set; }
	public bool TeamCreateEnabled { get; set; } // studio cloud edit sessions
	public bool StudioApiAccess { get; set; } // "Enable Studio Access to API Services": data stores from studio play tests
	public string AnimationType { get; set; } = "PlayerChoice"; // PlayerChoice, Standard
	public string CollisionType { get; set; } = "OuterBox"; // OuterBox, InnerBox
	public string AvatarScales { get; set; } = ""; // AvatarSettings json, empty = avatar-rules limits
	public string AvatarOverrides { get; set; } = ""; // AvatarSettings json, empty = every part player choice
	// localization (studio game settings + localization tools)
	public string SourceLanguage { get; set; } = "en";
	public string SupportedLanguages { get; set; } = ""; // csv of language codes the game is translated into
	public bool AutoTextCapture { get; set; } // isAutolocalizationEnabled
	public bool UseTranslatedContent { get; set; } = true; // shouldUseLocalizationTable
	public Guid? LocalizationTableId { get; set; } // the game's cloud table, made on first use
	public long LocalizationAssetId { get; set; } // generated table json game servers load, 0 = none yet
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
}

// team create collaborators (studio game settings > permissions, Edit)
public class UniverseEditor
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public long UserId { get; set; }
	public DateTime Created { get; set; }
}

// one row of a game's cloud localization table; Hash = sha1(key \0 context \0 source), the row identity
public class LocalizationEntry
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public string Hash { get; set; } = "";
	public string Key { get; set; } = "";
	public string Context { get; set; } = "";
	public string Source { get; set; } = "";
	public string Example { get; set; } = "";
	public string Translations { get; set; } = "{}"; // json language code -> text
	public DateTime Updated { get; set; }
}

// studio's per user cloud blobs (develop /v1/user/studiodata?clientKey=), installed plugins, beta features
public class StudioData
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public string ClientKey { get; set; } = "";
	public string Value { get; set; } = "";
	public DateTime Updated { get; set; }
}

// one rcc game server job; heartbeats keep it alive, players are the user ids it last reported
public class GameServer
{
	public Guid Id { get; set; } // job id (GameId in the join script)
	public long PlaceId { get; set; }
	public long UniverseId { get; set; }
	public long PrivateServerId { get; set; } // 0 = public server, CloudEdit = team create session
	public const long CloudEdit = -1;
	public const long TeamTest = -2; // studio team test game started from a team create session
	public string Status { get; set; } = "Starting"; // Starting, Running, Closed
	public string Address { get; set; } = "";
	public int Port { get; set; }
	public int MaxPlayers { get; set; }
	public int Playing { get; set; }
	public string PlayerIds { get; set; } = ""; // csv from the heartbeat GameSessions
	public double Fps { get; set; }
	public int Ping { get; set; }
	public DateTime Created { get; set; }
	public DateTime? LastHeartbeat { get; set; }
	public DateTime? EmptySince { get; set; }
}

// game page thumbnails: uploaded images (asset type 1) and at most one YouTube video (asset type 33)
public class GameMedia
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public int AssetTypeId { get; set; }
	public long ImageId { get; set; }
	public string VideoHash { get; set; } = "";
	public string VideoTitle { get; set; } = "";
	public int SortOrder { get; set; }
	public DateTime Created { get; set; }
}

// place file lives in assetdelivery as a type 9 asset with this id
public class Place
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public string Name { get; set; } = "";
	public string Description { get; set; } = "";
	public int MaxPlayers { get; set; } = 10;
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
}

public class GameVote
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public long UserId { get; set; }
	public bool Up { get; set; }
}

public class GameFavorite
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public long UserId { get; set; }
	public DateTime Created { get; set; }
}

public class GameFollow
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public long UserId { get; set; }
	public DateTime Created { get; set; }
}

// recent plays, drives "Recently Played" and the visit counter
public class GamePlay
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public long PlaceId { get; set; }
	public long UserId { get; set; }
	public DateTime Created { get; set; }
}

// game pass, own id counter like 2021 (passes stopped being assets by then)
public class GamePass
{
	public long Id { get; set; }
	public long ProductId { get; set; }
	public long UniverseId { get; set; }
	public string Name { get; set; } = "";
	public string Description { get; set; } = "";
	public long IconImageAssetId { get; set; }
	public long Price { get; set; }
	public bool IsForSale { get; set; }
	public long Sales { get; set; }
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
}

public class GamePassOwnership
{
	public long Id { get; set; }
	public long GamePassId { get; set; }
	public long UserId { get; set; }
	public DateTime Created { get; set; }
}

// shared product counter: game passes and developer products are both products, scripts and purchases use this id
public class Product
{
	public long Id { get; set; }
	public string Kind { get; set; } = ""; // GamePass, DeveloperProduct
	public long TargetId { get; set; }
}

// a developer product bought in game, waits for the game server's ProcessReceipt
public class ProductReceipt
{
	public long Id { get; set; }
	public string Receipt { get; set; } = "";
	public string RequestId { get; set; } = "";
	public long UserId { get; set; }
	public long ProductId { get; set; }
	public long DeveloperProductId { get; set; }
	public long UniverseId { get; set; }
	public long PlaceId { get; set; }
	public long Price { get; set; }
	public bool Completed { get; set; }
	public DateTime Created { get; set; }
	public DateTime? CompletedAt { get; set; }
}

// developer product, bought in game (no servers yet), product id is its own number like 2021
public class DeveloperProduct
{
	public long Id { get; set; }
	public long ProductId { get; set; }
	public long UniverseId { get; set; }
	public string Name { get; set; } = "";
	public string Description { get; set; } = "";
	public long IconImageAssetId { get; set; }
	public long PriceInRobux { get; set; }
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
}

// bought paid access to a game
public class GameAccessOwner
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public long UserId { get; set; }
	public DateTime Created { get; set; }
}

// private server (vip server in the api), a monthly subscription when it isn't free
public class PrivateServer
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public long OwnerId { get; set; }
	public string Name { get; set; } = "";
	public string JoinCode { get; set; } = "";
	public bool IsActive { get; set; } // server status, owner can switch it off
	public bool SubscriptionActive { get; set; } // auto renew
	public long Price { get; set; } // what each renewal charges, 0 = free server
	public DateTime? ExpiresAt { get; set; } // null for free servers
	public int CancelReason { get; set; } // 0 none, 1 user, 2 insufficient funds, 3 disallowed by developer
	public bool FriendsAllowed { get; set; }
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
}

public class PrivateServerMember
{
	public long Id { get; set; }
	public long ServerId { get; set; }
	public long UserId { get; set; }
}

// DataStoreService rows (legacy 2021 persistence api). Name is rcc's "key" (the store), Target is the entry key
public class DataStoreEntry
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public string Type { get; set; } = "standard"; // standard / sorted
	public string Name { get; set; } = "";
	public string Scope { get; set; } = "global";
	public string Target { get; set; } = "";
	public string Value { get; set; } = ""; // json text rcc serialized, sorted stores keep the integer as text
	public long? Number { get; set; } // sorted stores order by this
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
}

// old Data Persistence (player:SaveNumber/LoadString...), one blob per player per game
public class PlayerBlob
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public long UserId { get; set; }
	public byte[] Data { get; set; } = Array.Empty<byte>();
	public DateTime Updated { get; set; }
}

// user ad: a png at a slot size advertising an asset (item, place) or group. bids run it for a day
public class UserAd
{
	public long Id { get; set; }
	public long CreatorId { get; set; } // user who made + pays for it
	public string Name { get; set; } = "";
	public int Size { get; set; } // 1 banner 728x90, 2 skyscraper 160x600, 3 rectangle 300x250
	public long ImageAssetId { get; set; }
	public string TargetType { get; set; } = ""; // Asset / Group (2021 user-ads/create targetType), empty = old url ad not moved yet
	public long TargetId { get; set; }
	public string TargetName { get; set; } = "";
	public string TargetUrl { get; set; } = ""; // where clicks land, worked out from the target
	public string ModerationStatus { get; set; } = ""; // Pending, Approved, Declined (empty = made before moderation)
	public long Bid { get; set; } // current / last run
	public DateTime? RunStart { get; set; }
	public DateTime? RunEnd { get; set; }
	public long TotalBid { get; set; }
	public long Impressions { get; set; }
	public long Clicks { get; set; }
	public long RunImpressions { get; set; }
	public long RunClicks { get; set; }
	public bool Deleted { get; set; }
	public DateTime Created { get; set; }
}

// sponsored experience ad: games page Sponsored row between start and end, targeted, budget held in escrow
public class SponsoredGame
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public long UserId { get; set; } // who paid
	public string Name { get; set; } = "";
	public string Gender { get; set; } = "Any"; // Any, Male, Female
	public string Ages { get; set; } = "Under13,13Plus";
	public string Devices { get; set; } = "Computer,Phone,Tablet,Console";
	public long Bid { get; set; } // daily budget
	public long TotalBudget { get; set; } // charged up front
	public long SpentTenths { get; set; } // 0.1 robux per impression
	public long DaySpentTenths { get; set; }
	public DateTime SpendDay { get; set; }
	public DateTime RunStart { get; set; }
	public DateTime RunEnd { get; set; }
	public bool Stopped { get; set; }
	public bool Refunded { get; set; }
	public long Impressions { get; set; }
	public long Clicks { get; set; }
}

// PointsService: player points per game (2021 points.roblox.com)
public class PlayerPoints
{
	public long Id { get; set; }
	public long UniverseId { get; set; }
	public long UserId { get; set; }
	public long Points { get; set; }
	public DateTime Updated { get; set; }
}
