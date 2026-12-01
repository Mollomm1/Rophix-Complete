using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Groups.Database;
using Roblox.Users.Client;

namespace Roblox.Groups.Controllers.V1;

/// <summary>
/// groups.*/v0: what the engine's GroupService (GetGroupsAsync, GetGroupInfoAsync, GetAlliesAsync/GetEnemiesAsync)
/// and Player:GetRankInGroup ask for. Old PascalCase shapes, handed to scripts as-is.
/// </summary>
[ApiController]
public class LegacyGroupsController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly UsersClient _users;

	public LegacyGroupsController(AppDbContext db, UsersClient users)
	{
		_db = db;
		_users = users;
	}

	private static string Emblem(long assetId) => assetId > 0 ? "https://www.rophix.lol/asset/?id=" + assetId : "";

	private async Task<string> NameOf(long userId)
	{
		try { return (await _users.GetByIdAsync(userId))?.Name ?? ""; } catch { return ""; }
	}

	// GetGroupInfoAsync row
	private async Task<object> InfoAsync(Database.Models.Group g)
	{
		var roles = await _db.GroupRoles.Where(r => r.GroupId == g.Id).OrderBy(r => r.Rank).Select(r => new { r.Name, r.Rank }).ToListAsync();
		return new
		{
			g.Name, g.Id,
			Owner = g.OwnerId > 0 ? new { Name = await NameOf(g.OwnerId), Id = g.OwnerId } : null,
			EmblemUrl = Emblem(g.EmblemId), g.Description, Roles = roles
		};
	}

	/// <summary>
	/// Groups a user is in (GetGroupsAsync).
	/// </summary>
	[HttpGet("/v0/users/{userId:long}/groups")]
	public async Task<IActionResult> UserGroups(long userId)
	{
		var rows = await (from m in _db.GroupMembers
			join g in _db.Groups on m.GroupId equals g.Id
			join r in _db.GroupRoles on m.RoleId equals r.Id
			where m.UserId == userId
			orderby m.Created
			select new { g.Id, g.Name, g.EmblemId, r.Rank, Role = r.Name, m.IsPrimary }).ToListAsync();
		return Ok(rows.Select(x => new { x.Name, x.Id, EmblemUrl = Emblem(x.EmblemId), x.EmblemId, x.Rank, x.Role, x.IsPrimary, IsInClan = false }));
	}

	/// <summary>
	/// One group (GetGroupInfoAsync).
	/// </summary>
	[HttpGet("/v0/groups/{groupId:long}")]
	public async Task<IActionResult> Group(long groupId)
	{
		var g = await _db.Groups.FindAsync(groupId);
		if (g == null) return NotFound(new { errors = new[] { new { code = 1, message = "The group is invalid or does not exist." } } });
		return Ok(await InfoAsync(g));
	}

	/// <summary>
	/// Allies / enemies, StandardPages style (?page=N, FinalPage).
	/// </summary>
	[HttpGet("/v0/groups/{groupId:long}/relationships")]
	public async Task<IActionResult> Relationships(long groupId, [FromQuery] string? relationshipType, [FromQuery] int page = 1)
	{
		const int PageSize = 20;
		var g = await _db.Groups.FindAsync(groupId);
		if (g == null) return NotFound(new { errors = new[] { new { code = 1, message = "The group is invalid or does not exist." } } });
		var type = string.Equals(relationshipType, "Enemy", StringComparison.OrdinalIgnoreCase) ? "enemy" : "ally";
		var ids = await _db.Relationships.Where(x => (x.GroupId == groupId || x.RelatedGroupId == groupId) && x.Type == type && x.Status == "active")
			.Select(x => x.GroupId == groupId ? x.RelatedGroupId : x.GroupId).Distinct().OrderBy(x => x).ToListAsync();
		if (page < 1) page = 1;
		var slice = ids.Skip((page - 1) * PageSize).Take(PageSize).ToList();
		var groups = await _db.Groups.Where(x => slice.Contains(x.Id)).ToListAsync();
		var list = new List<object>();
		foreach (var x in groups) list.Add(await InfoAsync(x));
		return Ok(new { Groups = list, FinalPage = page * PageSize >= ids.Count });
	}
}
