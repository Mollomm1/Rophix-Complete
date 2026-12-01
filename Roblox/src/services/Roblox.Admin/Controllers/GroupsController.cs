using Dapper;
using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;
using System.Text.Json;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Groups: search, detail, lock, rename, shout and wall cleanup, funds.
/// </summary>
public class GroupsController : AdminBase
{
	private readonly Sql _sql;

	public GroupsController(Sql sql) => _sql = sql;

	[HttpGet("groups")]
	[Perm("groups.view")]
	public async Task<IActionResult> List([FromQuery] string? keyword, [FromQuery] string? filter, [FromQuery] string? sort, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
	{
		pageSize = Math.Clamp(pageSize, 10, 200);
		var kw = (keyword ?? "").Trim();
		var where = new List<string>();
		if (kw != "") where.Add(long.TryParse(kw, out _) ? "(g.Id = @id OR g.Name LIKE @kw)" : "g.Name LIKE @kw");
		where.Add(filter switch { "locked" => "g.IsLocked = 1", "closed" => "g.IsApprovalRequired = 1", _ => "1 = 1" });
		var order = sort switch { "members" => "Members DESC", "name" => "g.Name ASC", _ => "g.Id DESC" };
		var p = new { id = long.TryParse(kw, out var n) ? n : 0, kw = "%" + kw + "%", skip = (Math.Max(1, page) - 1) * pageSize, take = pageSize };
		var w = " WHERE " + string.Join(" AND ", where);
		using var c = _sql.Open("groups");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM Groups g" + w, p);
		var rows = (await c.QueryAsync("SELECT g.Id, g.Name, g.OwnerId, g.EmblemId, g.IsPublic, g.IsApprovalRequired, g.IsLocked, g.Created, (SELECT COUNT(*) FROM GroupMembers m WHERE m.GroupId = g.Id) AS Members FROM Groups g"
			+ w + " ORDER BY " + order + " OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", p)).ToList();
		var ids = rows.Select(r => (long)r.Id).ToList();
		var funds = (await _sql.TryQueryAsync("economy", "SELECT GroupId, Robux FROM GroupBalances WHERE GroupId IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(ids) }))
			.ToDictionary(x => (long)x.GroupId, x => (long)x.Robux);
		var owners = (await _sql.TryQueryAsync("users", "SELECT Id, Username FROM Users WHERE Id IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(rows.Select(r => (long?)r.OwnerId).Where(x => x != null)) }))
			.ToDictionary(x => (long)x.Id, x => (string)x.Username);
		return Ok(new
		{
			total,
			data = rows.Select(r => new
			{
				id = (long)r.Id, name = (string)r.Name, ownerId = (long?)r.OwnerId, ownerName = r.OwnerId == null ? null : owners.GetValueOrDefault((long)r.OwnerId),
				emblemId = (long?)r.EmblemId, isPublic = (bool)r.IsPublic, isApprovalRequired = (bool)r.IsApprovalRequired, isLocked = (bool)r.IsLocked,
				created = (DateTime)r.Created, members = (int)r.Members, funds = funds.GetValueOrDefault((long)r.Id)
			})
		});
	}

	[HttpGet("groups/{groupId:long}")]
	[Perm("groups.view")]
	public async Task<IActionResult> Detail(long groupId)
	{
		var p = new { groupId };
		var g = (await _sql.QueryAsync("groups", "SELECT * FROM Groups WHERE Id = @groupId", p)).FirstOrDefault();
		if (g == null) return Missing("Group not found.");
		var roles = await _sql.QueryAsync("groups", "SELECT r.Id, r.Name, r.Rank, r.PermissionsJson, (SELECT COUNT(*) FROM GroupMembers m WHERE m.RoleId = r.Id) AS Members FROM GroupRoles r WHERE r.GroupId = @groupId ORDER BY r.Rank", p);
		var wall = await _sql.QueryAsync("groups", "SELECT TOP 50 Id, UserId, Body, Created FROM WallPosts WHERE GroupId = @groupId ORDER BY Id DESC", p);
		var audit = await _sql.QueryAsync("groups", "SELECT TOP 50 Id, ActorId, ActionType, TargetId, Created, DetailsJson FROM AuditLog WHERE GroupId = @groupId ORDER BY Id DESC", p);
		var names = await _sql.QueryAsync("groups", "SELECT Name, Created FROM NameHistory WHERE GroupId = @groupId ORDER BY Created DESC", p);
		var relationships = await _sql.QueryAsync("groups", "SELECT r.RelatedGroupId, r.Type, r.Status, r.Created, g.Name FROM Relationships r LEFT JOIN Groups g ON g.Id = r.RelatedGroupId WHERE r.GroupId = @groupId", p);
		var funds = await _sql.TryScalarAsync<long>("economy", "SELECT Robux FROM GroupBalances WHERE GroupId = @groupId", p) ?? 0;
		var transactions = await _sql.TryQueryAsync("economy", "SELECT TOP 50 Id, Created, IsPending, Type, Amount, AgentType, AgentId, ItemId, ItemName, ItemType FROM GroupTransactions WHERE GroupId = @groupId ORDER BY Id DESC", p);
		var payouts = await _sql.TryQueryAsync("economy", "SELECT UserId, Percentage FROM GroupRecurringPayouts WHERE GroupId = @groupId", p);
		var games = await _sql.TryQueryAsync("games", "SELECT Id, Name, IsActive, Visits FROM Universes WHERE CreatorType = 'Group' AND CreatorId = @groupId", p);
		var userIds = wall.Select(w => (long)w.UserId).Concat(audit.Select(a => (long)a.ActorId)).ToList();
		if (g.OwnerId != null) userIds.Add((long)g.OwnerId);
		if (g.ShoutPosterId != null) userIds.Add((long)g.ShoutPosterId);
		var users = (await _sql.TryQueryAsync("users", "SELECT Id, Username FROM Users WHERE Id IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(userIds.Distinct()) }))
			.ToDictionary(x => ((long)x.Id).ToString(), x => (string)x.Username);
		return Ok(new { group = g, roles, wall, audit, nameHistory = names, relationships, funds, transactions, payouts, games, users });
	}

	[HttpGet("groups/{groupId:long}/members")]
	[Perm("groups.view")]
	public async Task<IActionResult> Members(long groupId, [FromQuery] int? roleId, [FromQuery] int page = 1)
	{
		var take = 50;
		var w = "m.GroupId = @groupId" + (roleId != null ? " AND m.RoleId = @roleId" : "");
		var p = new { groupId, roleId, skip = (Math.Max(1, page) - 1) * take, take };
		using var c = _sql.Open("groups");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM GroupMembers m WHERE " + w, p);
		var rows = (await c.QueryAsync("SELECT m.UserId, m.RoleId, r.Name AS Role, r.Rank, m.Created FROM GroupMembers m JOIN GroupRoles r ON r.Id = m.RoleId WHERE " + w
			+ " ORDER BY r.Rank DESC, m.Id OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", p)).ToList();
		var names = (await _sql.TryQueryAsync("users", "SELECT Id, Username FROM Users WHERE Id IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(rows.Select(r => (long)r.UserId)) }))
			.ToDictionary(x => (long)x.Id, x => (string)x.Username);
		return Ok(new { total, data = rows.Select(r => new { userId = (long)r.UserId, name = names.GetValueOrDefault((long)r.UserId), roleId = (int)r.RoleId, role = (string)r.Role, rank = (int)r.Rank, joined = (DateTime)r.Created }) });
	}

	public class PatchBody { public string? name { get; set; } public string? description { get; set; } public bool? isLocked { get; set; } public bool clearShout { get; set; } }

	[HttpPatch("groups/{groupId:long}")]
	[Perm("groups.edit")]
	public async Task<IActionResult> Patch(long groupId, [FromBody] PatchBody b)
	{
		var g = (await _sql.QueryAsync("groups", "SELECT Name, Description, IsLocked, Shout FROM Groups WHERE Id = @groupId", new { groupId })).FirstOrDefault();
		if (g == null) return Missing("Group not found.");
		var name = (b.name ?? "").Trim();
		if (name != "" && name != (string)g.Name)
		{
			if (name.Length is < 2 or > 50) return Bad("Group names are 2 to 50 characters.");
			if (await _sql.ScalarAsync<int>("groups", "SELECT COUNT(*) FROM Groups WHERE Name = @name AND Id <> @groupId", new { name, groupId }) > 0) return Bad("That name is taken.");
			await _sql.ExecAsync("groups", "INSERT NameHistory (GroupId, Name, Created) VALUES (@groupId, @old, SYSUTCDATETIME()); UPDATE Groups SET Name = @name, Updated = SYSUTCDATETIME() WHERE Id = @groupId",
				new { groupId, old = (string)g.Name, name });
		}
		if (b.description != null) await _sql.ExecAsync("groups", "UPDATE Groups SET Description = @d, Updated = SYSUTCDATETIME() WHERE Id = @groupId", new { d = b.description, groupId });
		if (b.isLocked != null) await _sql.ExecAsync("groups", "UPDATE Groups SET IsLocked = @l, Updated = SYSUTCDATETIME() WHERE Id = @groupId", new { l = b.isLocked.Value, groupId });
		if (b.clearShout) await _sql.ExecAsync("groups", "UPDATE Groups SET Shout = '', ShoutPosterId = 0, ShoutCreated = NULL, ShoutUpdated = NULL WHERE Id = @groupId", new { groupId });
		Audit(new { before = new { name = (string)g.Name, description = (string?)g.Description, isLocked = (bool)g.IsLocked, shout = (string?)g.Shout } });
		return Ok(new { });
	}

	[HttpDelete("groups/{groupId:long}/wall/{postId:long}")]
	[Perm("groups.edit")]
	public async Task<IActionResult> DeleteWallPost(long groupId, long postId)
	{
		var post = (await _sql.QueryAsync("groups", "SELECT UserId, Body FROM WallPosts WHERE Id = @postId AND GroupId = @groupId", new { postId, groupId })).FirstOrDefault();
		if (post == null) return Missing("Post not found.");
		await _sql.ExecAsync("groups", "DELETE WallPosts WHERE Id = @postId AND GroupId = @groupId", new { postId, groupId });
		Audit(new { deleted = new { userId = (long)post.UserId, body = (string)post.Body } });
		return Ok(new { });
	}

	public class FundsBody { public long amount { get; set; } public string? reason { get; set; } }

	/// <summary>
	/// Adds or removes group funds (shows as an admin adjustment in the group's transactions).
	/// </summary>
	[HttpPost("groups/{groupId:long}/funds")]
	[Perm("economy.edit")]
	public async Task<IActionResult> Funds(long groupId, [FromBody] FundsBody b)
	{
		if (b.amount == 0) return Bad("Enter an amount.");
		if (await _sql.ScalarAsync<int>("groups", "SELECT COUNT(*) FROM Groups WHERE Id = @groupId", new { groupId }) == 0) return Missing("Group not found.");
		using var c = _sql.Open("economy");
		using var tx = c.BeginTransaction();
		var before = await c.ExecuteScalarAsync<long?>("SELECT Robux FROM GroupBalances WITH (UPDLOCK) WHERE GroupId = @groupId", new { groupId }, tx) ?? 0;
		if (before + b.amount < 0) return Bad("The group only has " + before + " Rophux.");
		await c.ExecuteAsync("""
			MERGE GroupBalances AS t USING (SELECT @groupId AS GroupId) AS s ON t.GroupId = s.GroupId
			WHEN MATCHED THEN UPDATE SET Robux = Robux + @amount WHEN NOT MATCHED THEN INSERT (GroupId, Robux) VALUES (@groupId, @amount);
			INSERT GroupTransactions (GroupId, Created, IsPending, Type, Amount, AgentType, AgentId, ItemId, ItemName, ItemType)
			VALUES (@groupId, SYSUTCDATETIME(), 0, @type, @amount, 'User', @admin, 0, @reason, 'Admin');
			""", new { groupId, amount = b.amount, type = b.amount > 0 ? "AdminCredit" : "AdminDebit", admin = AdminId, reason = string.IsNullOrWhiteSpace(b.reason) ? "Admin adjustment" : b.reason.Trim() }, tx);
		tx.Commit();
		Audit(new { before, after = before + b.amount });
		return Ok(new { robux = before + b.amount });
	}
}
