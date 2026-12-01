using Dapper;
using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;
using System.Text.Json;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Discord accounts linked to site accounts (Users.DiscordId), grouped per Discord account.
/// Discord ids are snowflakes past js number precision, so they go out as strings.
/// </summary>
public class DiscordController : AdminBase
{
	private readonly Internal _i;
	private readonly Sql _sql;

	public DiscordController(Internal i, Sql sql)
	{
		_i = i;
		_sql = sql;
	}

	/// <summary>
	/// Every linked Discord account with how many site accounts it has. Keyword: Discord id, Discord name,
	/// or a linked account's id / username.
	/// </summary>
	[HttpGet("discord")]
	[Perm("users.view")]
	public async Task<IActionResult> List([FromQuery] string? keyword, [FromQuery] string? sort, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
	{
		pageSize = Math.Clamp(pageSize, 10, 200);
		page = Math.Max(1, page);
		var where = "DiscordId IS NOT NULL";
		var p = new DynamicParameters();
		var kw = (keyword ?? "").Trim();
		if (kw != "")
		{
			p.Add("kw", "%" + kw.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%");
			// match the Discord account, or any account linked to it: the whole group shows up either way
			var match = "DiscordUsername LIKE @kw OR Username LIKE @kw";
			if (long.TryParse(kw, out var id)) { match += " OR DiscordId = @id OR Id = @id"; p.Add("id", id); }
			where += " AND DiscordId IN (SELECT DiscordId FROM Users WHERE DiscordId IS NOT NULL AND (" + match + "))";
		}
		var order = sort switch
		{
			"newest" => "LastLinked DESC",
			"oldest" => "FirstLinked ASC",
			"name" => "DiscordUsername ASC",
			_ => "Accounts DESC, LastLinked DESC"
		};
		p.Add("skip", (page - 1) * pageSize);
		p.Add("take", pageSize);
		using var c = _sql.Open("users");
		var total = await c.ExecuteScalarAsync<int>("SELECT COUNT(DISTINCT DiscordId) FROM Users WHERE " + where, p);
		var rows = (await c.QueryAsync<(long DiscordId, string? DiscordUsername, int Accounts, long FirstUserId, DateTime FirstLinked, DateTime LastLinked)>(
			"SELECT DiscordId, MAX(DiscordUsername) AS DiscordUsername, COUNT(*) AS Accounts, MIN(Id) AS FirstUserId, MIN(CreatedAt) AS FirstLinked, MAX(CreatedAt) AS LastLinked " +
			"FROM Users WHERE " + where + " GROUP BY DiscordId ORDER BY " + order + " OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY", p)).ToList();
		var firstIds = rows.Select(r => r.FirstUserId).ToList();
		var names = (await _sql.QueryAsync("users", "SELECT Id, Username FROM Users WHERE Id IN (SELECT value FROM OPENJSON(@json))", new { json = JsonSerializer.Serialize(firstIds) }))
			.ToDictionary(r => (long)r.Id, r => (string)r.Username);
		return Ok(new
		{
			total,
			data = rows.Select(r => new
			{
				discordId = r.DiscordId.ToString(),
				discordUsername = r.DiscordUsername,
				accounts = r.Accounts,
				firstUserId = r.FirstUserId,
				firstUserName = names.GetValueOrDefault(r.FirstUserId),
				firstCreated = r.FirstLinked,
				lastCreated = r.LastLinked
			})
		});
	}

	/// <summary>
	/// The site accounts linked to one Discord account, oldest first (the one Discord login picks by default).
	/// </summary>
	[HttpGet("discord/{discordId:long}")]
	[Perm("users.view")]
	public async Task<IActionResult> Get(long discordId)
	{
		var rows = (await _sql.QueryAsync<(long Id, string Username, string? DisplayName, DateTime CreatedAt, string? DiscordUsername)>("users",
			"SELECT Id, Username, DisplayName, CreatedAt, DiscordUsername FROM Users WHERE DiscordId = @discordId ORDER BY Id", new { discordId })).ToList();
		var ids = rows.Select(r => r.Id).ToList();
		var json = JsonSerializer.Serialize(ids);
		var robux = (await _sql.TryQueryAsync("economy", "SELECT UserId, Robux FROM Balances WHERE UserId IN (SELECT value FROM OPENJSON(@json))", new { json }))
			.ToDictionary(r => (long)r.UserId, r => (long)r.Robux);
		var unclaimed = (await _sql.TryQueryAsync("auth", "SELECT UserId FROM Credentials WHERE (PasswordHash IS NULL OR PasswordHash = '') AND UserId IN (SELECT value FROM OPENJSON(@json))", new { json }))
			.Select(r => (long)r.UserId).ToHashSet();
		var mods = new Dictionary<long, JsonElement>();
		if (ids.Count > 0)
		{
			try
			{
				var res = await _i.PostAsync("usermoderation", "/i1/users/moderation-status", ids);
				if (res.Body is { } mb && mb.TryGetProperty("data", out var md) && md.ValueKind == JsonValueKind.Array)
					foreach (var m in md.EnumerateArray()) mods[m.GetProperty("userId").GetInt64()] = m.Clone();
			}
			catch { } // the list still shows without moderation
		}
		return Ok(new
		{
			discordId = discordId.ToString(),
			// the name is refreshed on every linked account at each Discord login, newest account holds the latest
			discordUsername = rows.Select(r => r.DiscordUsername).LastOrDefault(n => !string.IsNullOrEmpty(n)),
			data = rows.Select(r => new
			{
				id = r.Id, name = r.Username, displayName = r.DisplayName ?? r.Username, created = r.CreatedAt,
				robux = robux.GetValueOrDefault(r.Id), claimed = !unclaimed.Contains(r.Id),
				moderation = mods.TryGetValue(r.Id, out var m) ? (object)m : null
			})
		});
	}
}
