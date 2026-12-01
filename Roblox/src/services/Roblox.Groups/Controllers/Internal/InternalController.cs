using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Groups.Database;

namespace Roblox.Groups.Controllers;

[ApiController]
public class InternalController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly string _key;

	public InternalController(AppDbContext db, IConfiguration config)
	{
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private IActionResult Key() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

	public class CreateGroupRequest
	{
		public string? name { get; set; }
		public string? description { get; set; }
		public long ownerId { get; set; }
		public bool isPublic { get; set; } = true;
	}

	/// <summary>
	/// Creates a group.
	/// </summary>
	/// <response code="403">
	/// 0: Invalid access key
	/// </response>
	[HttpPost("/i1/groups")]
	public async Task<IActionResult> Create([FromBody] CreateGroupRequest request)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return Key(); // check key

		var now = DateTime.UtcNow;
		var g = new Database.Models.Group
		{
			Name = request.name ?? "",
			Description = request.description ?? "",
			OwnerId = request.ownerId,
			IsPublic = request.isPublic,
			Created = now,
			Updated = now
		};
		_db.Groups.Add(g);
		await _db.SaveChangesAsync();
		var owner = new Database.Models.GroupRole { GroupId = g.Id, Name = "Owner", Rank = 255 };
		var member = new Database.Models.GroupRole { GroupId = g.Id, Name = "Member", Rank = 1 };
		var guest = new Database.Models.GroupRole { GroupId = g.Id, Name = "Guest", Description = "A non-group member.", Rank = 0 };
		_db.GroupRoles.AddRange(owner, member, guest);
		await _db.SaveChangesAsync();
		if (request.ownerId != 0)
			_db.GroupMembers.Add(new Database.Models.GroupMember
			{ GroupId = g.Id, UserId = request.ownerId, RoleId = owner.Id, Created = now });
		await _db.SaveChangesAsync();
		return Ok(new { groupId = g.Id });
	}

	/// <summary>
	/// Basic group row (thumbnails emblem lookup, economy owner/permission checks).
	/// </summary>
	[HttpGet("/i1/groups/{groupId}")]
	public async Task<IActionResult> Basic(long groupId, [FromQuery] long? userId)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return Key(); // check key

		var g = await _db.Groups.FindAsync(groupId);
		if (g == null) return NotFound();
		// optional: that user's permissions in the group
		Dictionary<string, bool>? perms = null;
		if (userId != null)
		{
			var m = await _db.GroupMembers.FirstOrDefaultAsync(x => x.GroupId == groupId && x.UserId == userId.Value);
			var role = m == null ? null : await _db.GroupRoles.FindAsync(m.RoleId);
			perms = m == null ? GroupPerms.Parse("{}", 0).ToDictionary(p => p.Key, _ => false) : GroupPerms.For(role, g.OwnerId == userId.Value);
		}
		return Ok(new
		{
			id = g.Id, name = g.Name, ownerId = g.OwnerId, emblemId = g.EmblemId,
			areGroupFundsVisible = g.AreGroupFundsVisible, isLocked = g.IsLocked,
			isMember = perms != null && await _db.GroupMembers.AnyAsync(x => x.GroupId == groupId && x.UserId == userId!.Value),
			permissions = perms
		});
	}

	/// <summary>
	/// Gets membership detail for apiproxy mapping.
	/// </summary>
	[HttpGet("/i1/groups/{groupId}/members")]
	public async Task<IActionResult> Members(long groupId)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return Key(); // check key

		var rows = await _db.GroupMembers.Where(x => x.GroupId == groupId).ToListAsync();
		var g = await _db.Groups.FindAsync(groupId);
		var data = new List<object>();
		foreach (var m in rows)
		{
			var role = await _db.GroupRoles.FindAsync(m.RoleId);
			data.Add(new
			{
				userId = m.UserId,
				role = role == null ? null : new { id = role.Id, name = role.Name, rank = role.Rank },
				isPrimary = m.IsPrimary
			});
		}
		return Ok(new
		{
			group = g == null ? null : new
			{
				id = g.Id,
				name = g.Name,
				description = g.Description,
				ownerId = g.OwnerId,
				emblemId = g.EmblemId
			},
			members = data
		});
	}

	/// <summary>
	/// Gets a user's groups for apiproxy mapping.
	/// </summary>
	[HttpGet("/i1/users/{userId}/groups")]
	public async Task<IActionResult> UserGroups(long userId)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return Key(); // check key

		var rows = await _db.GroupMembers.Where(x => x.UserId == userId).ToListAsync();
		var data = new List<object>();
		foreach (var m in rows)
		{
			var g = await _db.Groups.FindAsync(m.GroupId);
			var role = await _db.GroupRoles.FindAsync(m.RoleId);
			if (g == null || role == null) continue;
			data.Add(new
			{
				group = new
				{
					id = g.Id,
					name = g.Name,
					description = g.Description,
					ownerId = g.OwnerId,
					emblemId = g.EmblemId
				},
				// resolved (rank defaults applied), catalog reads CreateItems/ManageItems from it
				role = new { id = role.Id, name = role.Name, rank = role.Rank, permissions = GroupPerms.Serialize(GroupPerms.For(role, g.OwnerId == userId)) },
				isPrimary = m.IsPrimary
			});
		}
		return Ok(new { data });
	}
}
