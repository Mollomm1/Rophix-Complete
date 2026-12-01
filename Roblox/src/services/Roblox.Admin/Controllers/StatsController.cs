using Dapper;
using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;
using System.Text.Json;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Dashboard and statistics: totals across every database, daily series, top lists and breakdowns.
/// Each number is fetched on its own so one unavailable database only blanks its own figures.
/// </summary>
public class StatsController : AdminBase
{
	private readonly Sql _sql;
	private readonly Internal _i;
	private readonly IHttpClientFactory _http;
	private readonly IConfiguration _config;

	public StatsController(Sql sql, Internal i, IHttpClientFactory http, IConfiguration config)
	{
		_sql = sql;
		_i = i;
		_http = http;
		_config = config;
	}

	private Task<long?> N(string db, string sql, object? p = null) => _sql.TryScalarAsync<long>(db, sql, p);

	private const string Day = "DATEADD(day, -1, SYSUTCDATETIME())";
	private const string Week = "DATEADD(day, -7, SYSUTCDATETIME())";
	private const string Month = "DATEADD(day, -30, SYSUTCDATETIME())";
	private const string ActivePunishment = "PardonedAt IS NULL AND ReactivatedAt IS NULL AND (EndDate IS NULL OR EndDate > SYSUTCDATETIME() OR Type = 'Delete')";

	/// <summary>
	/// Small set for the dashboard.
	/// </summary>
	[HttpGet("dashboard")]
	[Perm("dashboard.view")]
	public async Task<IActionResult> Dashboard()
	{
		var services = new List<object>();
		using var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromSeconds(5);
		var consul = (_config["Consul:Url"] ?? "http://127.0.0.1:8500").TrimEnd('/');
		try
		{
			var names = JsonDocument.Parse(await client.GetStringAsync(consul + "/v1/catalog/services")).RootElement;
			foreach (var n in names.EnumerateObject().Select(p => p.Name).Where(n => n != "consul").OrderBy(n => n))
			{
				var rows = JsonDocument.Parse(await client.GetStringAsync(consul + "/v1/health/service/" + n)).RootElement;
				var healthy = rows.EnumerateArray().Count(r => r.GetProperty("Checks").EnumerateArray().All(c => c.GetProperty("Status").GetString() == "passing"));
				services.Add(new { name = n, healthy, total = rows.GetArrayLength() });
			}
		}
		catch { }
		object? arbiter = null;
		try { arbiter = JsonDocument.Parse(await client.GetStringAsync((_config["Arbiter:BaseUrl"] ?? "http://127.0.0.1:64990").TrimEnd('/') + "/health")).RootElement.Clone(); } catch { }
		var pendingAssets = await N("assetdelivery", "SELECT COUNT(*) FROM Assets WHERE ModerationStatus = 1");
		var pendingAds = await N("games", "SELECT COUNT(*) FROM UserAds WHERE Deleted = 0 AND ModerationStatus = 'Pending'");
		return Ok(new
		{
			users = await N("users", "SELECT COUNT(*) FROM Users"),
			usersToday = await N("users", "SELECT COUNT(*) FROM Users WHERE CreatedAt > " + Day),
			playing = await N("games", "SELECT ISNULL(SUM(Playing), 0) FROM Servers WHERE Status = 'Running'"),
			servers = await N("games", "SELECT COUNT(*) FROM Servers WHERE Status = 'Running'"),
			plays24h = await N("games", "SELECT COUNT(*) FROM Plays WHERE Created > " + Day),
			games = await N("games", "SELECT COUNT(*) FROM Universes"),
			catalogItems = await N("catalog", "SELECT COUNT(*) FROM Items"),
			groups = await N("groups", "SELECT COUNT(*) FROM Groups"),
			robux = await N("economy", "SELECT ISNULL(SUM(Robux), 0) FROM Balances"),
			purchases24h = await N("economy", "SELECT COUNT(*) FROM Transactions WHERE Type = 'Purchase' AND Created > " + Day),
			chat24h = await N("chat", "SELECT COUNT(*) FROM Messages WHERE Sent > " + Day),
			moderatedUsers = await N("usermoderation", "SELECT COUNT(DISTINCT UserId) FROM Punishments WHERE " + ActivePunishment),
			pendingAssets,
			pendingAds,
			openReports = await N("usermoderation", "SELECT COUNT(*) FROM AbuseReports WHERE Status = 'Open'"),
			signups = await SeriesAsync("users", "Users", "CreatedAt", 14),
			playsSeries = await SeriesAsync("games", "Plays", "Created", 14),
			recentUsers = await _sql.TryQueryAsync("users", "SELECT TOP 8 Id, Username, CreatedAt FROM Users ORDER BY Id DESC"),
			recentAudit = await _sql.TryQueryAsync("admin", "SELECT TOP 8 Id, Created, AdminId, AdminName, Action, TargetType, TargetId, Status FROM AuditLog ORDER BY Id DESC"),
			services,
			arbiter
		});
	}

	// one row per day for the last `days` days (UTC), zeros filled in
	private async Task<List<object>> SeriesAsync(string db, string table, string column, int days, string? where = null, string value = "COUNT(*)")
	{
		var rows = await _sql.TryQueryAsync(db, $"SELECT CAST({column} AS date) AS D, {value} AS V FROM {table} WHERE {column} >= @from" + (where == null ? "" : " AND " + where) + $" GROUP BY CAST({column} AS date)",
			new { from = DateTime.UtcNow.Date.AddDays(-days + 1) });
		var map = rows.ToDictionary(r => ((DateTime)r.D).Date, r => Convert.ToInt64(r.V ?? 0L));
		return Enumerable.Range(0, days).Select(i => DateTime.UtcNow.Date.AddDays(-days + 1 + i))
			.Select(d => (object)new { date = d.ToString("yyyy-MM-dd"), value = map.GetValueOrDefault(d) }).ToList();
	}

	/// <summary>
	/// Everything: totals, series, top lists, breakdowns. days = 7..365 for the series.
	/// </summary>
	[HttpGet("stats")]
	[Perm("stats.view")]
	public async Task<IActionResult> Stats([FromQuery] int days = 30)
	{
		days = Math.Clamp(days, 7, 365);
		var totals = new Dictionary<string, Dictionary<string, long?>>
		{
			["users"] = new()
			{
				["total"] = await N("users", "SELECT COUNT(*) FROM Users"),
				["new24h"] = await N("users", "SELECT COUNT(*) FROM Users WHERE CreatedAt > " + Day),
				["new7d"] = await N("users", "SELECT COUNT(*) FROM Users WHERE CreatedAt > " + Week),
				["new30d"] = await N("users", "SELECT COUNT(*) FROM Users WHERE CreatedAt > " + Month),
				["active7d"] = await N("games", "SELECT COUNT(DISTINCT UserId) FROM Plays WHERE Created > " + Week),
				["premium"] = await N("premiumfeatures", "SELECT COUNT(*) FROM Memberships WHERE IsPremium = 1"),
				["unclaimed"] = await N("auth", "SELECT COUNT(*) FROM Credentials WHERE PasswordHash IS NULL OR PasswordHash = ''"),
				["moderated"] = await N("usermoderation", "SELECT COUNT(DISTINCT UserId) FROM Punishments WHERE " + ActivePunishment),
				["deleted"] = await N("usermoderation", "SELECT COUNT(DISTINCT UserId) FROM Punishments WHERE Type = 'Delete' AND PardonedAt IS NULL"),
				["nameChanges"] = await N("users", "SELECT COUNT(*) FROM UsernameChanges"),
				["admins"] = await N("admin", "SELECT COUNT(*) FROM Admins WHERE Disabled = 0"),
			},
			["social"] = new()
			{
				["friendships"] = await N("friends", "SELECT COUNT(*) / 2 FROM Friendships"),
				["friendRequests"] = await N("friends", "SELECT COUNT(*) FROM FriendRequests"),
				["follows"] = await N("friends", "SELECT COUNT(*) FROM Follows"),
				["blocks"] = await N("accountsettings", "SELECT COUNT(*) FROM Blocks"),
				["privateMessages"] = await N("privatemessages", "SELECT COUNT(*) FROM Messages WHERE IsSystemMessage = 0"),
				["systemMessages"] = await N("privatemessages", "SELECT COUNT(*) FROM Messages WHERE IsSystemMessage = 1"),
				["news"] = await N("privatemessages", "SELECT COUNT(*) FROM Announcements"),
				["conversations"] = await N("chat", "SELECT COUNT(*) FROM Conversations"),
				["chatMessages"] = await N("chat", "SELECT COUNT(*) FROM Messages"),
				["chatMessages24h"] = await N("chat", "SELECT COUNT(*) FROM Messages WHERE Sent > " + Day),
				["notifications"] = await N("notifications", "SELECT COUNT(*) FROM Notifications"),
				["gameUpdates"] = await N("notifications", "SELECT COUNT(*) FROM GameUpdates"),
			},
			["groups"] = new()
			{
				["total"] = await N("groups", "SELECT COUNT(*) FROM Groups"),
				["memberships"] = await N("groups", "SELECT COUNT(*) FROM GroupMembers"),
				["roles"] = await N("groups", "SELECT COUNT(*) FROM GroupRoles"),
				["wallPosts"] = await N("groups", "SELECT COUNT(*) FROM WallPosts"),
				["joinRequests"] = await N("groups", "SELECT COUNT(*) FROM JoinRequests"),
				["allies"] = await N("groups", "SELECT COUNT(*) FROM Relationships WHERE Type = 'Allies' OR Type = '1'"),
				["locked"] = await N("groups", "SELECT COUNT(*) FROM Groups WHERE IsLocked = 1"),
				["funds"] = await N("economy", "SELECT ISNULL(SUM(Robux), 0) FROM GroupBalances"),
			},
			["games"] = new()
			{
				["universes"] = await N("games", "SELECT COUNT(*) FROM Universes"),
				["public"] = await N("games", "SELECT COUNT(*) FROM Universes WHERE IsActive = 1"),
				["places"] = await N("games", "SELECT COUNT(*) FROM Places"),
				["visits"] = await N("games", "SELECT ISNULL(SUM(Visits), 0) FROM Universes"),
				["plays"] = await N("games", "SELECT COUNT(*) FROM Plays"),
				["plays24h"] = await N("games", "SELECT COUNT(*) FROM Plays WHERE Created > " + Day),
				["playing"] = await N("games", "SELECT ISNULL(SUM(Playing), 0) FROM Servers WHERE Status = 'Running'"),
				["servers"] = await N("games", "SELECT COUNT(*) FROM Servers WHERE Status = 'Running'"),
				["serversAllTime"] = await N("games", "SELECT COUNT(*) FROM Servers"),
				["favorites"] = await N("games", "SELECT COUNT(*) FROM Favorites"),
				["upVotes"] = await N("games", "SELECT COUNT(*) FROM Votes WHERE Up = 1"),
				["downVotes"] = await N("games", "SELECT COUNT(*) FROM Votes WHERE Up = 0"),
				["gamePasses"] = await N("games", "SELECT COUNT(*) FROM Passes"),
				["passesSold"] = await N("games", "SELECT COUNT(*) FROM PassOwners"),
				["developerProducts"] = await N("games", "SELECT COUNT(*) FROM DeveloperProducts"),
				["receipts"] = await N("games", "SELECT COUNT(*) FROM Receipts"),
				["privateServers"] = await N("games", "SELECT COUNT(*) FROM PrivateServers WHERE IsActive = 1"),
				["dataStoreEntries"] = await N("games", "SELECT COUNT(*) FROM DataStoreEntries"),
				["badges"] = await N("badges", "SELECT COUNT(*) FROM Badges"),
				["badgeAwards"] = await N("badges", "SELECT COUNT(*) FROM BadgeAwards"),
				["sponsoredGames"] = await N("games", "SELECT COUNT(*) FROM SponsoredGames"),
				["userAds"] = await N("games", "SELECT COUNT(*) FROM UserAds WHERE Deleted = 0"),
			},
			["economy"] = new()
			{
				["robux"] = await N("economy", "SELECT ISNULL(SUM(Robux), 0) FROM Balances"),
				["groupFunds"] = await N("economy", "SELECT ISNULL(SUM(Robux), 0) FROM GroupBalances"),
				["transactions"] = await N("economy", "SELECT COUNT(*) FROM Transactions"),
				["purchases"] = await N("economy", "SELECT COUNT(*) FROM Transactions WHERE Type = 'Purchase'"),
				["purchaseVolume"] = await N("economy", "SELECT ISNULL(-SUM(Amount), 0) FROM Transactions WHERE Type = 'Purchase'"),
				["purchases24h"] = await N("economy", "SELECT COUNT(*) FROM Transactions WHERE Type = 'Purchase' AND Created > " + Day),
				["salesVolume"] = await N("economy", "SELECT ISNULL(SUM(Amount), 0) FROM Transactions WHERE Type = 'Sale'"),
				["adminCredits"] = await N("economy", "SELECT ISNULL(SUM(Amount), 0) FROM Transactions WHERE Type = 'AdminCredit'"),
				["adminDebits"] = await N("economy", "SELECT ISNULL(-SUM(Amount), 0) FROM Transactions WHERE Type = 'AdminDebit'"),
				["trades"] = await N("economy", "SELECT COUNT(*) FROM Trades"),
				["tradesCompleted"] = await N("economy", "SELECT COUNT(*) FROM Trades WHERE Status = 'Completed'"),
				["resaleListings"] = await N("economy", "SELECT COUNT(*) FROM ResaleListings"),
				["resaleSales"] = await N("economy", "SELECT COUNT(*) FROM ResaleSales"),
				["resaleVolume"] = await N("economy", "SELECT ISNULL(SUM(CAST(Price AS bigint)), 0) FROM ResaleSales"),
				["bundlePurchases"] = await N("catalog", "SELECT COUNT(*) FROM BundlePurchases"),
			},
			["catalog"] = new()
			{
				["items"] = await N("catalog", "SELECT COUNT(*) FROM Items"),
				["onSale"] = await N("catalog", "SELECT COUNT(*) FROM Items WHERE IsForSale = 1"),
				["free"] = await N("catalog", "SELECT COUNT(*) FROM Items WHERE IsForSale = 1 AND PriceRobux = 0"),
				["limited"] = await N("catalog", "SELECT COUNT(*) FROM Items WHERE IsLimited = 1 OR IsLimitedUnique = 1"),
				["featured"] = await N("catalog", "SELECT COUNT(*) FROM Items WHERE IsFeatured = 1"),
				["bundles"] = await N("catalog", "SELECT COUNT(*) FROM Bundles"),
				["itemSales"] = await N("catalog", "SELECT ISNULL(SUM(CAST(Sales AS bigint)), 0) FROM Items"),
				["favorites"] = await N("catalog", "SELECT COUNT(*) FROM Favorites"),
				["ownedCopies"] = await N("inventory", "SELECT COUNT(*) FROM UserAssets"),
				["outfits"] = await N("avatar", "SELECT COUNT(*) FROM Outfits"),
				["wornItems"] = await N("avatar", "SELECT COUNT(*) FROM WornAssets"),
			},
			["content"] = new()
			{
				["assets"] = await N("assetdelivery", "SELECT COUNT(*) FROM Assets"),
				["localAssets"] = await N("assetdelivery", "SELECT COUNT(*) FROM Assets WHERE IsLocal = 1"),
				["importedAssets"] = await N("assetdelivery", "SELECT COUNT(*) FROM Assets WHERE IsLocal = 0"),
				["versions"] = await N("assetdelivery", "SELECT COUNT(*) FROM AssetVersions"),
				["storageBytes"] = await N("assetdelivery", "SELECT ISNULL(SUM(Size), 0) FROM (SELECT DISTINCT StorageKey, Size FROM AssetVersions) x"),
				["pendingReview"] = await N("assetdelivery", "SELECT COUNT(*) FROM Assets WHERE ModerationStatus = 1"),
				["rejected"] = await N("assetdelivery", "SELECT COUNT(*) FROM Assets WHERE ModerationStatus = 2"),
				["uploads24h"] = await N("assetdelivery", "SELECT COUNT(*) FROM Assets WHERE IsLocal = 1 AND Created > " + Day),
				["renders"] = await N("thumbnails", "SELECT COUNT(*) FROM Renders"),
				["renderBytes"] = await N("thumbnails", "SELECT ISNULL(SUM(CAST(DATALENGTH(Png) AS bigint)), 0) FROM Renders"),
				["threeDFiles"] = await N("thumbnails", "SELECT COUNT(*) FROM Files"),
				["pendingRenders"] = await N("thumbnails", "SELECT COUNT(*) FROM Pending"),
			},
			["moderation"] = new()
			{
				["punishments"] = await N("usermoderation", "SELECT COUNT(*) FROM Punishments"),
				["active"] = await N("usermoderation", "SELECT COUNT(*) FROM Punishments WHERE " + ActivePunishment),
				["pardoned"] = await N("usermoderation", "SELECT COUNT(*) FROM Punishments WHERE PardonedAt IS NOT NULL"),
				["punishments7d"] = await N("usermoderation", "SELECT COUNT(*) FROM Punishments WHERE Created > " + Week),
				["assetsReviewed"] = await N("assetdelivery", "SELECT COUNT(*) FROM Assets WHERE ModeratedAt IS NOT NULL"),
				["adminActions24h"] = await N("admin", "SELECT COUNT(*) FROM AuditLog WHERE Created > " + Day),
				["adminActions"] = await N("admin", "SELECT COUNT(*) FROM AuditLog"),
				["deniedActions"] = await N("admin", "SELECT COUNT(*) FROM AuditLog WHERE Status = 403"),
			},
		};

		var series = new Dictionary<string, List<object>>
		{
			["signups"] = await SeriesAsync("users", "Users", "CreatedAt", days),
			["plays"] = await SeriesAsync("games", "Plays", "Created", days),
			["uniquePlayers"] = await SeriesAsync("games", "Plays", "Created", days, null, "COUNT(DISTINCT UserId)"),
			["purchases"] = await SeriesAsync("economy", "Transactions", "Created", days, "Type = 'Purchase'"),
			["robuxSpent"] = await SeriesAsync("economy", "Transactions", "Created", days, "Type = 'Purchase'", "ISNULL(-SUM(Amount), 0)"),
			["trades"] = await SeriesAsync("economy", "Trades", "Created", days),
			["chatMessages"] = await SeriesAsync("chat", "Messages", "Sent", days),
			["privateMessages"] = await SeriesAsync("privatemessages", "Messages", "Created", days, "IsSystemMessage = 0"),
			["friendships"] = await SeriesAsync("friends", "Friendships", "Created", days, null, "COUNT(*) / 2"),
			["uploads"] = await SeriesAsync("assetdelivery", "Assets", "Created", days, "IsLocal = 1"),
			["imports"] = await SeriesAsync("assetdelivery", "Assets", "Created", days, "IsLocal = 0"),
			["newGames"] = await SeriesAsync("games", "Universes", "Created", days),
			["newGroups"] = await SeriesAsync("groups", "Groups", "Created", days),
			["badgeAwards"] = await SeriesAsync("badges", "BadgeAwards", "Awarded", days),
			["punishments"] = await SeriesAsync("usermoderation", "Punishments", "Created", days),
			["servers"] = await SeriesAsync("games", "Servers", "Created", days),
			["adminActions"] = await SeriesAsync("admin", "AuditLog", "Created", days),
		};

		var top = new Dictionary<string, List<dynamic>>
		{
			["gamesByVisits"] = await _sql.TryQueryAsync("games", "SELECT TOP 10 Id, Name, Visits AS Value FROM Universes ORDER BY Visits DESC"),
			["gamesByPlays7d"] = await _sql.TryQueryAsync("games", "SELECT TOP 10 u.Id, u.Name, COUNT(*) AS Value FROM Plays p JOIN Universes u ON u.Id = p.UniverseId WHERE p.Created > " + Week + " GROUP BY u.Id, u.Name ORDER BY COUNT(*) DESC"),
			["gamesByFavorites"] = await _sql.TryQueryAsync("games", "SELECT TOP 10 u.Id, u.Name, COUNT(*) AS Value FROM Favorites f JOIN Universes u ON u.Id = f.UniverseId GROUP BY u.Id, u.Name ORDER BY COUNT(*) DESC"),
			["itemsBySales"] = await _sql.TryQueryAsync("catalog", "SELECT TOP 10 AssetId AS Id, Name, Sales AS Value FROM Items ORDER BY Sales DESC"),
			["itemsByOwners"] = await _sql.TryQueryAsync("inventory", "SELECT TOP 10 AssetId AS Id, MAX(Name) AS Name, COUNT(*) AS Value FROM UserAssets GROUP BY AssetId ORDER BY COUNT(*) DESC"),
			["richestUsers"] = await NamedAsync("economy", "SELECT TOP 10 UserId AS Id, Robux AS Value FROM Balances ORDER BY Robux DESC"),
			["mostItems"] = await NamedAsync("inventory", "SELECT TOP 10 UserId AS Id, COUNT(*) AS Value FROM UserAssets GROUP BY UserId ORDER BY COUNT(*) DESC"),
			["mostFriends"] = await NamedAsync("friends", "SELECT TOP 10 UserId AS Id, COUNT(*) AS Value FROM Friendships GROUP BY UserId ORDER BY COUNT(*) DESC"),
			["mostFollowers"] = await NamedAsync("friends", "SELECT TOP 10 FolloweeId AS Id, COUNT(*) AS Value FROM Follows GROUP BY FolloweeId ORDER BY COUNT(*) DESC"),
			["topSpenders"] = await NamedAsync("economy", "SELECT TOP 10 UserId AS Id, -SUM(Amount) AS Value FROM Transactions WHERE Type = 'Purchase' GROUP BY UserId ORDER BY SUM(Amount)"),
			["topEarners"] = await NamedAsync("economy", "SELECT TOP 10 UserId AS Id, SUM(Amount) AS Value FROM Transactions WHERE Type = 'Sale' GROUP BY UserId ORDER BY SUM(Amount) DESC"),
			["topChatters7d"] = await NamedAsync("chat", "SELECT TOP 10 SenderId AS Id, COUNT(*) AS Value FROM Messages WHERE Sent > " + Week + " GROUP BY SenderId ORDER BY COUNT(*) DESC"),
			["topPlayers7d"] = await NamedAsync("games", "SELECT TOP 10 UserId AS Id, COUNT(*) AS Value FROM Plays WHERE Created > " + Week + " GROUP BY UserId ORDER BY COUNT(*) DESC"),
			["topCreators"] = await NamedAsync("assetdelivery", "SELECT TOP 10 CreatorId AS Id, COUNT(*) AS Value FROM Assets WHERE IsLocal = 1 AND CreatorType <> 2 GROUP BY CreatorId ORDER BY COUNT(*) DESC"),
			["groupsByMembers"] = await _sql.TryQueryAsync("groups", "SELECT TOP 10 g.Id, g.Name, COUNT(*) AS Value FROM GroupMembers m JOIN Groups g ON g.Id = m.GroupId GROUP BY g.Id, g.Name ORDER BY COUNT(*) DESC"),
			["groupsByFunds"] = await GroupNamedAsync("SELECT TOP 10 GroupId AS Id, Robux AS Value FROM GroupBalances ORDER BY Robux DESC"),
			["badgesByAwards"] = await _sql.TryQueryAsync("badges", "SELECT TOP 10 Id, Name, AwardCount AS Value FROM Badges ORDER BY AwardCount DESC"),
		};

		var breakdowns = new Dictionary<string, List<dynamic>>
		{
			["assetTypes"] = await _sql.TryQueryAsync("assetdelivery", "SELECT AssetTypeId AS [Key], COUNT(*) AS Value FROM Assets GROUP BY AssetTypeId ORDER BY COUNT(*) DESC"),
			["catalogTypes"] = await _sql.TryQueryAsync("catalog", "SELECT AssetTypeId AS [Key], COUNT(*) AS Value FROM Items GROUP BY AssetTypeId ORDER BY COUNT(*) DESC"),
			["transactionTypes"] = await _sql.TryQueryAsync("economy", "SELECT Type AS [Key], COUNT(*) AS Value FROM Transactions GROUP BY Type ORDER BY COUNT(*) DESC"),
			["tradeStatuses"] = await _sql.TryQueryAsync("economy", "SELECT Status AS [Key], COUNT(*) AS Value FROM Trades GROUP BY Status ORDER BY COUNT(*) DESC"),
			["punishmentTypes"] = await _sql.TryQueryAsync("usermoderation", "SELECT Type AS [Key], COUNT(*) AS Value FROM Punishments GROUP BY Type ORDER BY COUNT(*) DESC"),
			["locales"] = await _sql.TryQueryAsync("accountsettings", "SELECT ISNULL(NULLIF(Locale, ''), 'unset') AS [Key], COUNT(*) AS Value FROM Settings GROUP BY ISNULL(NULLIF(Locale, ''), 'unset') ORDER BY COUNT(*) DESC"),
			["themes"] = await _sql.TryQueryAsync("accountsettings", "SELECT ISNULL(NULLIF(Theme, ''), 'unset') AS [Key], COUNT(*) AS Value FROM Settings GROUP BY ISNULL(NULLIF(Theme, ''), 'unset') ORDER BY COUNT(*) DESC"),
			["genders"] = await _sql.TryQueryAsync("accountinfo", "SELECT CAST(ISNULL(Gender, 0) AS nvarchar(10)) AS [Key], COUNT(*) AS Value FROM AccountInfos GROUP BY ISNULL(Gender, 0) ORDER BY COUNT(*) DESC"),
			["ages"] = await _sql.TryQueryAsync("accountinfo", """
				SELECT [Key], COUNT(*) AS Value FROM (SELECT CASE WHEN BirthYear IS NULL THEN 'unknown'
					WHEN YEAR(SYSUTCDATETIME()) - BirthYear < 13 THEN 'under13' WHEN YEAR(SYSUTCDATETIME()) - BirthYear < 18 THEN '13to17'
					WHEN YEAR(SYSUTCDATETIME()) - BirthYear < 25 THEN '18to24' ELSE '25plus' END AS [Key] FROM AccountInfos) x GROUP BY [Key] ORDER BY COUNT(*) DESC
				"""),
			["avatarTypes"] = await _sql.TryQueryAsync("avatar", "SELECT PlayerAvatarType AS [Key], COUNT(*) AS Value FROM Avatars GROUP BY PlayerAvatarType ORDER BY COUNT(*) DESC"),
			["serverKinds"] = await _sql.TryQueryAsync("games", "SELECT CASE WHEN PrivateServerId = -1 THEN 'TeamCreate' WHEN PrivateServerId = -2 THEN 'TeamTest' WHEN PrivateServerId > 0 THEN 'Private' ELSE 'Public' END AS [Key], COUNT(*) AS Value FROM Servers GROUP BY CASE WHEN PrivateServerId = -1 THEN 'TeamCreate' WHEN PrivateServerId = -2 THEN 'TeamTest' WHEN PrivateServerId > 0 THEN 'Private' ELSE 'Public' END ORDER BY COUNT(*) DESC"),
			["gameGenres"] = await _sql.TryQueryAsync("games", "SELECT ISNULL(NULLIF(Genre, ''), 'All') AS [Key], COUNT(*) AS Value FROM Universes GROUP BY ISNULL(NULLIF(Genre, ''), 'All') ORDER BY COUNT(*) DESC"),
			["assetReview"] = await _sql.TryQueryAsync("assetdelivery", "SELECT ModerationStatus AS [Key], COUNT(*) AS Value FROM Assets GROUP BY ModerationStatus"),
			["adminActions"] = await _sql.TryQueryAsync("admin", "SELECT TOP 15 Action AS [Key], COUNT(*) AS Value FROM AuditLog WHERE Created > " + Month + " GROUP BY Action ORDER BY COUNT(*) DESC"),
		};

		return Ok(new { days, totals, series, top, breakdowns, generated = DateTime.UtcNow });
	}

	// user top lists get usernames
	private async Task<List<dynamic>> NamedAsync(string db, string sql)
	{
		var rows = await _sql.TryQueryAsync(db, sql);
		var names = (await _sql.TryQueryAsync("users", "SELECT Id, Username FROM Users WHERE Id IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(rows.Select(r => (long)r.Id)) }))
			.ToDictionary(x => (long)x.Id, x => (string)x.Username);
		return rows.Select(r => (dynamic)new { Id = (long)r.Id, Name = names.GetValueOrDefault((long)r.Id) ?? ("#" + r.Id), Value = Convert.ToInt64(r.Value) }).ToList();
	}

	private async Task<List<dynamic>> GroupNamedAsync(string sql)
	{
		var rows = await _sql.TryQueryAsync("economy", sql);
		var names = (await _sql.TryQueryAsync("groups", "SELECT Id, Name FROM Groups WHERE Id IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(rows.Select(r => (long)r.Id)) }))
			.ToDictionary(x => (long)x.Id, x => (string)x.Name);
		return rows.Select(r => (dynamic)new { Id = (long)r.Id, Name = names.GetValueOrDefault((long)r.Id) ?? ("#" + r.Id), Value = Convert.ToInt64(r.Value) }).ToList();
	}
}
