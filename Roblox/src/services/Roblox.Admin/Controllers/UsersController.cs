using Dapper;
using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Roblox.Admin.Controllers;

/// <summary>
/// User search and everything on a user's page.
/// </summary>
public class UsersController : AdminBase
{
	private readonly Internal _i;
	private readonly Sql _sql;
	private readonly ImportJobs _jobs;

	public UsersController(Internal i, Sql sql, ImportJobs jobs)
	{
		_i = i;
		_sql = sql;
		_jobs = jobs;
	}

	private async Task<Dictionary<long, JsonElement>> ModerationAsync(List<long> ids)
	{
		var mods = await _i.PostAsync("usermoderation", "/i1/users/moderation-status", ids);
		var map = new Dictionary<long, JsonElement>();
		if (mods.Body is { } mb && mb.TryGetProperty("data", out var md))
			foreach (var m in md.EnumerateArray()) map[m.GetProperty("userId").GetInt64()] = m.Clone();
		return map;
	}

	/// <summary>
	/// Users page: id, username, display name or Discord name / id; filters for moderated / unclaimed / premium / discord.
	/// </summary>
	[HttpGet("users")]
	[Perm("users.view")]
	public async Task<IActionResult> List([FromQuery] string? keyword, [FromQuery] string? filter, [FromQuery] string? sort, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
	{
		pageSize = Math.Clamp(pageSize, 10, 200);
		page = Math.Max(1, page);
		var where = new List<string>();
		var p = new DynamicParameters();
		var kw = (keyword ?? "").Trim();
		if (kw != "")
		{
			if (long.TryParse(kw, out var id)) { where.Add("(Id = @id OR DiscordId = @id OR Username LIKE @kw)"); p.Add("id", id); }
			else where.Add("(Username LIKE @kw OR DisplayName LIKE @kw OR DiscordUsername LIKE @kw)");
			p.Add("kw", "%" + kw.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%");
		}
		// cross database filters resolve to id lists first
		List<long>? only = null;
		if (filter == "moderated")
			only = await _sql.QueryAsync<long>("usermoderation", "SELECT DISTINCT UserId FROM Punishments WHERE PardonedAt IS NULL AND ReactivatedAt IS NULL AND (EndDate IS NULL OR EndDate > SYSUTCDATETIME() OR Type = 'Delete')");
		else if (filter == "premium")
			only = await _sql.QueryAsync<long>("premiumfeatures", "SELECT UserId FROM Memberships WHERE IsPremium = 1");
		else if (filter == "unclaimed")
			only = await _sql.QueryAsync<long>("auth", "SELECT UserId FROM Credentials WHERE PasswordHash IS NULL OR PasswordHash = ''");
		else if (filter == "admins")
			only = await _sql.QueryAsync<long>("admin", "SELECT UserId FROM Admins");
		if (filter == "discord")
			where.Add("DiscordId IS NOT NULL");
		if (only != null) { where.Add("Id IN (SELECT value FROM OPENJSON(@only))"); p.Add("only", JsonSerializer.Serialize(only)); }
		var order = sort switch { "oldest" => "Id ASC", "name" => "Username ASC", _ => "Id DESC" };
		var w = where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where);
		p.Add("skip", (page - 1) * pageSize);
		p.Add("take", pageSize);
		using var c = _sql.Open("users");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Users" + w, p);
		var rows = (await c.QueryAsync<(long Id, string Username, string? DisplayName, DateTime CreatedAt, long? DiscordId, string? DiscordUsername)>(
			"SELECT Id, Username, DisplayName, CreatedAt, DiscordId, DiscordUsername FROM Users" + w + " ORDER BY " + order + " OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", p)).ToList();
		var ids = rows.Select(r => r.Id).ToList();
		var json = JsonSerializer.Serialize(ids);
		var robux = (await _sql.TryQueryAsync("economy", "SELECT UserId, Robux FROM Balances WHERE UserId IN (SELECT value FROM OPENJSON(@json))", new { json }))
			.ToDictionary(r => (long)r.UserId, r => (long)r.Robux);
		var premium = (await _sql.TryQueryAsync("premiumfeatures", "SELECT UserId FROM Memberships WHERE IsPremium = 1 AND UserId IN (SELECT value FROM OPENJSON(@json))", new { json }))
			.Select(r => (long)r.UserId).ToHashSet();
		var unclaimed = (await _sql.TryQueryAsync("auth", "SELECT UserId FROM Credentials WHERE (PasswordHash IS NULL OR PasswordHash = '') AND UserId IN (SELECT value FROM OPENJSON(@json))", new { json }))
			.Select(r => (long)r.UserId).ToHashSet();
		var mods = await ModerationAsync(ids);
		return Ok(new
		{
			total,
			data = rows.Select(r => new
			{
				id = r.Id, name = r.Username, displayName = r.DisplayName ?? r.Username, created = r.CreatedAt,
				robux = robux.GetValueOrDefault(r.Id), premium = premium.Contains(r.Id), claimed = !unclaimed.Contains(r.Id),
				discordId = r.DiscordId?.ToString(), discordUsername = r.DiscordUsername, // snowflakes are past js number precision: strings
				moderation = mods.TryGetValue(r.Id, out var m) ? (object)m : null
			})
		});
	}

	/// <summary>
	/// Everything about one user in one call.
	/// </summary>
	[HttpGet("users/{userId:long}")]
	[Perm("users.view")]
	public async Task<IActionResult> Detail(long userId)
	{
		var u = (await _sql.QueryAsync("users", "SELECT Id, Username, DisplayName, Status, CreatedAt, DiscordId, DiscordUsername FROM Users WHERE Id = @userId", new { userId })).FirstOrDefault();
		if (u == null) return Missing("No user with id " + userId + ".");
		var p = new { userId };
		var info = (await _sql.TryQueryAsync("accountinfo", "SELECT BirthMonth, BirthDay, BirthYear, Description, Gender FROM AccountInfos WHERE UserId = @userId", p)).FirstOrDefault();
		var settings = (await _sql.TryQueryAsync("accountsettings", "SELECT Theme, Locale, Updated FROM Settings WHERE UserId = @userId", p)).FirstOrDefault();
		var membership = (await _sql.TryQueryAsync("premiumfeatures", "SELECT IsPremium, Since FROM Memberships WHERE UserId = @userId", p)).FirstOrDefault();
		var cred = (await _sql.TryQueryAsync("auth", "SELECT CASE WHEN PasswordHash IS NULL OR PasswordHash = '' THEN 0 ELSE 1 END AS HasPassword FROM Credentials WHERE UserId = @userId", p)).FirstOrDefault();
		var mods = await ModerationAsync(new List<long> { userId });
		var names = await _sql.TryQueryAsync("users", "SELECT Username, ChangedAt, Cause FROM UsernameChanges WHERE UserId = @userId ORDER BY ChangedAt DESC", p);
		var displayNames = await _sql.TryQueryAsync("users", "SELECT DisplayName, ChangedAt, Cause FROM DisplayNameChanges WHERE UserId = @userId ORDER BY ChangedAt DESC", p);
		var groups = await _sql.TryQueryAsync("groups", """
			SELECT g.Id, g.Name, r.Name AS Role, r.Rank, m.IsPrimary, g.OwnerId FROM GroupMembers m JOIN Groups g ON g.Id = m.GroupId JOIN GroupRoles r ON r.Id = m.RoleId
			WHERE m.UserId = @userId ORDER BY r.Rank DESC
			""", p);
		var games = await _sql.TryQueryAsync("games", "SELECT Id, Name, RootPlaceId, IsActive, Visits, Created FROM Universes WHERE CreatorType = 'User' AND CreatorId = @userId ORDER BY Id DESC", p);
		var servers = await _sql.TryQueryAsync("games", "SELECT Id, PlaceId, UniverseId, Playing FROM Servers WHERE Status = 'Running' AND (',' + PlayerIds + ',') LIKE @csv", new { csv = "%," + userId + ",%" });
		return Ok(new
		{
			id = (long)u.Id,
			name = (string)u.Username,
			displayName = (string?)u.DisplayName ?? (string)u.Username,
			status = (string?)u.Status,
			created = (DateTime)u.CreatedAt,
			robux = await _sql.TryScalarAsync<long>("economy", "SELECT Robux FROM Balances WHERE UserId = @userId", p) ?? 0,
			claimed = cred == null || (int)cred.HasPassword == 1,
			premium = membership != null && (bool)membership.IsPremium,
			premiumSince = membership?.Since,
			moderation = mods.TryGetValue(userId, out var m) ? (object)m : null,
			discordId = ((long?)u.DiscordId)?.ToString(),
			discordUsername = (string?)u.DiscordUsername,
			discordAccounts = u.DiscordId == null ? 0 : await _sql.ScalarAsync<int>("users", "SELECT COUNT(*) FROM Users WHERE DiscordId = @d", new { d = (long)u.DiscordId }),
			isAdmin = await _sql.TryScalarAsync<int>("admin", "SELECT COUNT(*) FROM Admins WHERE UserId = @userId", p) > 0,
			birthdate = info == null || info.BirthYear == null ? null : $"{info.BirthYear:0000}-{info.BirthMonth:00}-{info.BirthDay:00}",
			gender = info?.Gender,
			description = (string?)info?.Description,
			theme = (string?)settings?.Theme,
			locale = (string?)settings?.Locale,
			counts = new
			{
				friends = await _sql.TryScalarAsync<int>("friends", "SELECT COUNT(*) FROM Friendships WHERE UserId = @userId", p),
				followers = await _sql.TryScalarAsync<int>("friends", "SELECT COUNT(*) FROM Follows WHERE FolloweeId = @userId", p),
				following = await _sql.TryScalarAsync<int>("friends", "SELECT COUNT(*) FROM Follows WHERE FollowerId = @userId", p),
				items = await _sql.TryScalarAsync<int>("inventory", "SELECT COUNT(*) FROM UserAssets WHERE UserId = @userId", p),
				badges = await _sql.TryScalarAsync<int>("badges", "SELECT COUNT(*) FROM BadgeAwards WHERE UserId = @userId", p),
				messagesSent = await _sql.TryScalarAsync<int>("privatemessages", "SELECT COUNT(*) FROM Messages WHERE SenderId = @userId", p),
				chatMessages = await _sql.TryScalarAsync<int>("chat", "SELECT COUNT(*) FROM Messages WHERE SenderId = @userId", p),
				transactions = await _sql.TryScalarAsync<int>("economy", "SELECT COUNT(*) FROM Transactions WHERE UserId = @userId", p),
				trades = await _sql.TryScalarAsync<int>("economy", "SELECT COUNT(*) FROM Trades WHERE SenderId = @userId OR ReceiverId = @userId", p),
				plays = await _sql.TryScalarAsync<int>("games", "SELECT COUNT(*) FROM Plays WHERE UserId = @userId", p),
				assets = await _sql.TryScalarAsync<int>("assetdelivery", "SELECT COUNT(*) FROM Assets WHERE CreatorId = @userId AND CreatorType <> 2 AND IsLocal = 1", p),
				punishments = await _sql.TryScalarAsync<int>("usermoderation", "SELECT COUNT(*) FROM Punishments WHERE UserId = @userId", p)
			},
			usernameHistory = names,
			displayNameHistory = displayNames,
			groups,
			games,
			servers
		});
	}

	private static readonly Regex UsernameRx = new("^(?=.{3,20}$)[A-Za-z0-9]+(_[A-Za-z0-9]+)?$");

	public class RenameBody { public string? username { get; set; } public string? displayName { get; set; } }

	/// <summary>
	/// Changes username (history kept like a real name change) and/or display name.
	/// </summary>
	[HttpPost("users/{userId:long}/rename")]
	[Perm("users.edit")]
	public async Task<IActionResult> Rename(long userId, [FromBody] RenameBody b)
	{
		var before = (await _sql.QueryAsync("users", "SELECT Username, DisplayName FROM Users WHERE Id = @userId", new { userId })).FirstOrDefault();
		if (before == null) return Missing("No user with id " + userId + ".");
		var name = (b.username ?? "").Trim();
		if (name != "" && name != (string)before.Username)
		{
			if (!UsernameRx.IsMatch(name)) return Bad("Usernames are 3 to 20 letters and numbers with at most one underscore in the middle.");
			var r = await _i.PostAsync("users", "/i1/users/" + userId + "/rename", new { username = name });
			if (!r.Ok) return Pass(r);
		}
		var dn = (b.displayName ?? "").Trim();
		if (dn != "")
		{
			if (dn.Length is < 3 or > 20) return Bad("Display names are 3 to 20 characters.");
			await _sql.ExecAsync("users", """
				INSERT DisplayNameChanges (UserId, DisplayName, ChangedAt, Cause) SELECT Id, ISNULL(DisplayName, Username), SYSUTCDATETIME(), 'Admin' FROM Users WHERE Id = @userId AND ISNULL(DisplayName, '') <> @dn;
				UPDATE Users SET DisplayName = @dn WHERE Id = @userId;
				""", new { userId, dn });
		}
		Audit(new { before = new { username = (string)before.Username, displayName = (string?)before.DisplayName } });
		return Ok(new { });
	}

	public class ClaimBody { public string? password { get; set; } }

	/// <summary>
	/// Claims an imported account by giving it a password (also resets a claimed one's).
	/// </summary>
	[HttpPost("users/{userId:long}/password")]
	[Perm("users.password")]
	public async Task<IActionResult> SetPassword(long userId, [FromBody] ClaimBody b)
	{
		if ((b.password ?? "").Length < 8) return Bad("Passwords are at least 8 characters.");
		return Pass(await _i.PostAsync("auth", "/i1/credentials/" + userId + "/password", new { password = b.password }));
	}

	public class RobuxBody { public long amount { get; set; } public string? reason { get; set; } }

	[HttpPost("users/{userId:long}/robux")]
	[Perm("users.robux")]
	public async Task<IActionResult> Robux(long userId, [FromBody] RobuxBody b)
	{
		if (b.amount == 0) return Bad("Enter an amount.");
		var before = await _sql.TryScalarAsync<long>("economy", "SELECT Robux FROM Balances WHERE UserId = @userId", new { userId }) ?? 0;
		var r = await _i.PostAsync("economy", "/i1/balances/" + userId + "/credit", new { amount = b.amount, reason = string.IsNullOrWhiteSpace(b.reason) ? "Admin adjustment" : b.reason.Trim() });
		Audit(new { before, after = r.Body is { } rb && rb.TryGetProperty("robux", out var x) ? x.GetInt64() : (long?)null });
		return Pass(r);
	}

	[HttpGet("users/{userId:long}/transactions")]
	[Perm("users.view", "economy.view")]
	public async Task<IActionResult> Transactions(long userId, [FromQuery] string? type, [FromQuery] int page = 1)
	{
		var take = 50;
		var where = "UserId = @userId" + (string.IsNullOrEmpty(type) ? "" : " AND Type = @type");
		using var c = _sql.Open("economy");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Transactions WHERE " + where, new { userId, type });
		var rows = await c.QueryAsync("SELECT Id, Created, IsPending, Type, Amount, CurrencyType, AgentType, AgentId, AgentName, ItemId, ItemName, ItemType FROM Transactions WHERE "
			+ where + " ORDER BY Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", new { userId, type, skip = (Math.Max(1, page) - 1) * take, take });
		var types = await c.QueryAsync<string>("SELECT DISTINCT Type FROM Transactions WHERE UserId = @userId", new { userId });
		return Ok(new { total, data = rows, types });
	}

	[HttpGet("users/{userId:long}/inventory")]
	[Perm("users.view")]
	public async Task<IActionResult> Inventory(long userId, [FromQuery] int? assetTypeId, [FromQuery] string? keyword, [FromQuery] int page = 1)
	{
		var take = 60;
		var where = "UserId = @userId" + (assetTypeId != null ? " AND AssetTypeId = @assetTypeId" : "") + (string.IsNullOrWhiteSpace(keyword) ? "" : " AND (Name LIKE @kw OR CAST(AssetId AS nvarchar(20)) = @raw)");
		var p = new { userId, assetTypeId, kw = "%" + keyword?.Trim() + "%", raw = keyword?.Trim(), skip = (Math.Max(1, page) - 1) * take, take };
		using var c = _sql.Open("inventory");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM UserAssets WHERE " + where, p);
		var rows = await c.QueryAsync("SELECT Id, AssetId, AssetTypeId, Name, SerialNumber, IsLimited, Created FROM UserAssets WHERE "
			+ where + " ORDER BY Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", p);
		return Ok(new { total, data = rows });
	}

	public class GrantBody { public long assetId { get; set; } }

	/// <summary>
	/// Gives a user an item without charging.
	/// </summary>
	[HttpPost("users/{userId:long}/grant")]
	[Perm("users.items")]
	public async Task<IActionResult> Grant(long userId, [FromBody] GrantBody b)
	{
		var asset = await _i.GetAsync("assetdelivery", "/i1/assets/" + b.assetId);
		if (!asset.Ok || asset.Body is not { } a) return Bad("Asset " + b.assetId + " does not exist.");
		var owns = await _i.GetAsync("inventory", "/i1/ownerships/check?userId=" + userId + "&assetId=" + b.assetId);
		if (owns.Body is { } ob && ob.TryGetProperty("owns", out var o) && o.ValueKind == JsonValueKind.True) return Bad("User already owns it.");
		return Pass(await _i.PostAsync("inventory", "/i1/ownerships", new
		{
			userId,
			assetId = b.assetId,
			assetTypeId = a.GetProperty("assetTypeId").GetInt32(),
			name = a.GetProperty("name").GetString(),
			limited = false
		}));
	}

	/// <summary>
	/// Takes one copy away (and off the avatar when it was the last copy).
	/// </summary>
	[HttpDelete("users/{userId:long}/items/{userAssetId:long}")]
	[Perm("users.items")]
	public async Task<IActionResult> Revoke(long userId, long userAssetId)
	{
		var row = (await _sql.QueryAsync("inventory", "SELECT Id, AssetId, Name FROM UserAssets WHERE Id = @userAssetId AND UserId = @userId", new { userId, userAssetId })).FirstOrDefault();
		if (row == null) return Missing("The user doesn't have that copy.");
		long assetId = row.AssetId;
		await _sql.ExecAsync("inventory", "DELETE UserAssets WHERE Id = @userAssetId AND UserId = @userId", new { userId, userAssetId });
		await _sql.ExecAsync("economy", "DELETE ResaleListings WHERE UserAssetId = @userAssetId", new { userAssetId });
		if (await _sql.ScalarAsync<int>("inventory", "SELECT COUNT(*) FROM UserAssets WHERE UserId = @userId AND AssetId = @assetId", new { userId, assetId }) == 0)
		{
			await _sql.ExecAsync("avatar", "DELETE WornAssets WHERE UserId = @userId AND AssetId = @assetId", new { userId, assetId });
			await _i.PostAsync("thumbnails", "/i1/cache/invalidate", new { userId });
		}
		Audit(new { assetId, name = (string)row.Name });
		return Ok(new { });
	}

	[HttpGet("users/{userId:long}/roblox-badges")]
	[Perm("users.view")]
	public async Task<IActionResult> RobloxBadges(long userId) =>
		Pass(await _i.GetAsync("accountinformation", "/i1/users/" + userId + "/roblox-badges"));

	[HttpPost("users/{userId:long}/roblox-badges/{badgeId:int}")]
	[Perm("users.badges")]
	public async Task<IActionResult> GrantRobloxBadge(long userId, int badgeId) =>
		Pass(await _i.PostAsync("accountinformation", "/i1/users/" + userId + "/roblox-badges/" + badgeId, new { }));

	[HttpDelete("users/{userId:long}/roblox-badges/{badgeId:int}")]
	[Perm("users.badges")]
	public async Task<IActionResult> RevokeRobloxBadge(long userId, int badgeId) =>
		Pass(await _i.CallAsync("accountinformation", "DELETE", "/i1/users/" + userId + "/roblox-badges/" + badgeId, null));

	public class MembershipBody { public bool premium { get; set; } }

	[HttpPut("users/{userId:long}/membership")]
	[Perm("users.membership")]
	public async Task<IActionResult> Membership(long userId, [FromBody] MembershipBody b)
	{
		await _sql.ExecAsync("premiumfeatures", """
			MERGE Memberships AS t USING (SELECT @userId AS UserId) AS s ON t.UserId = s.UserId
			WHEN MATCHED THEN UPDATE SET IsPremium = @premium, Since = CASE WHEN @premium = 1 AND t.IsPremium = 0 THEN SYSUTCDATETIME() ELSE t.Since END
			WHEN NOT MATCHED THEN INSERT (UserId, IsPremium, Since) VALUES (@userId, @premium, SYSUTCDATETIME());
			""", new { userId, b.premium });
		return Ok(new { });
	}

	public class MessageBody { public string? subject { get; set; } public string? body { get; set; } }

	/// <summary>
	/// Sends a system message to the user's inbox.
	/// </summary>
	[HttpPost("users/{userId:long}/message")]
	[Perm("users.message")]
	public async Task<IActionResult> Message(long userId, [FromBody] MessageBody b)
	{
		var subject = (b.subject ?? "").Trim();
		var body = (b.body ?? "").Trim();
		if (subject == "" || body == "") return Bad("Subject and message are required.");
		if (subject.Length > 100 || body.Length > 5000) return Bad("The message is too long.");
		var id = await _sql.ScalarAsync<long>("privatemessages", """
			INSERT Messages (SenderId, RecipientId, Subject, Body, Created, Updated, IsRead, IsSystemMessage, SenderArchived, RecipientArchived)
			OUTPUT INSERTED.Id VALUES (1, @userId, @subject, @body, SYSUTCDATETIME(), SYSUTCDATETIME(), 0, 1, 1, 0)
			""", new { userId, subject, body });
		return Ok(new { id });
	}

	public class KickBody { public string? message { get; set; } }

	/// <summary>
	/// Kicks the user from every game server they're in.
	/// </summary>
	[HttpPost("users/{userId:long}/kick")]
	[Perm("servers.manage")]
	public async Task<IActionResult> Kick(long userId, [FromBody] KickBody b) =>
		Pass(await _i.PostAsync("games", "/i1/users/" + userId + "/kick", new { message = string.IsNullOrWhiteSpace(b.message) ? "You were kicked by a moderator." : b.message.Trim() }));

	// --- moderation

	[HttpGet("punishment-types")]
	[Perm("users.view")]
	public async Task<IActionResult> PunishmentTypes() => Pass(await _i.GetAsync("usermoderation", "/i1/punishment-types"));

	[HttpGet("users/{userId:long}/punishments")]
	[Perm("users.view")]
	public async Task<IActionResult> Punishments(long userId) => Pass(await _i.GetAsync("usermoderation", "/i1/users/" + userId + "/punishments"));

	public class PunishBody
	{
		public string? type { get; set; }
		public string? reason { get; set; }
		public string? offensiveItem { get; set; }
		public string? moderatorNote { get; set; }
	}

	[HttpPost("users/{userId:long}/punish")]
	[Perm("users.moderate")]
	public async Task<IActionResult> Punish(long userId, [FromBody] PunishBody b)
	{
		if (userId == AdminId) return Bad("You can not moderate yourself.");
		return Pass(await _i.PostAsync("usermoderation", "/i1/punishments", new
		{
			userId, type = b.type, reason = b.reason, offensiveItem = b.offensiveItem, moderatorNote = b.moderatorNote, moderatorId = AdminId
		}));
	}

	[HttpPost("punishments/{id:long}/pardon")]
	[Perm("users.moderate")]
	public async Task<IActionResult> Pardon(long id) =>
		Pass(await _i.PostAsync("usermoderation", "/i1/punishments/" + id + "/pardon", new { moderatorId = AdminId }));

	/// <summary>
	/// Every punishment, newest first (moderation log).
	/// </summary>
	[HttpGet("punishments")]
	[Perm("users.view")]
	public async Task<IActionResult> AllPunishments([FromQuery] bool activeOnly = false, [FromQuery] string? type = null, [FromQuery] int page = 1)
	{
		var take = 50;
		var where = new List<string>();
		if (activeOnly) where.Add("PardonedAt IS NULL AND ReactivatedAt IS NULL AND (EndDate IS NULL OR EndDate > SYSUTCDATETIME() OR Type = 'Delete')");
		if (!string.IsNullOrEmpty(type)) where.Add("Type = @type");
		var w = where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where);
		using var c = _sql.Open("usermoderation");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Punishments" + w, new { type });
		var rows = (await c.QueryAsync("SELECT * FROM Punishments" + w + " ORDER BY Id DESC OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY",
			new { type, skip = (Math.Max(1, page) - 1) * take, take })).ToList();
		var ids = rows.Select(r => (long)r.UserId).Concat(rows.Select(r => (long)r.ModeratorId)).Distinct().ToList();
		var names = (await _sql.QueryAsync<(long Id, string Username)>("users", "SELECT Id, Username FROM Users WHERE Id IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(ids) }))
			.ToDictionary(x => x.Id, x => x.Username);
		return Ok(new
		{
			total,
			data = rows.Select(r => new
			{
				id = (long)r.Id, userId = (long)r.UserId, userName = names.GetValueOrDefault((long)r.UserId), type = (string)r.Type, reason = (string?)r.Reason,
				offensiveItem = (string?)r.OffensiveItem, moderatorNote = (string?)r.ModeratorNote, moderatorId = (long)r.ModeratorId,
				moderatorName = names.GetValueOrDefault((long)r.ModeratorId), created = (DateTime)r.Created, endDate = (DateTime?)r.EndDate,
				reactivatedAt = (DateTime?)r.ReactivatedAt, pardonedAt = (DateTime?)r.PardonedAt, purgedAt = (DateTime?)r.PurgedAt
			})
		});
	}

	public class UserImportBody { public string? query { get; set; } }

	[HttpPost("import/user")]
	[Perm("users.import")]
	public IActionResult ImportUser([FromBody] UserImportBody b)
	{
		if (string.IsNullOrWhiteSpace(b.query)) return Bad("Enter a roblox username, user id or profile link.");
		return Ok(ImportController.Job(_jobs.StartUser(b.query.Trim(), AdminId), false));
	}
}
