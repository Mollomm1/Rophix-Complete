namespace Roblox.Groups.Database.Models;

public class Group
{
	public long Id { get; set; }
	public string Name { get; set; } = "";
	public string Description { get; set; } = "";
	public long OwnerId { get; set; }
	public long EmblemId { get; set; }
	public bool IsPublic { get; set; } = true;
	public bool IsApprovalRequired { get; set; }
	public string Shout { get; set; } = "";
	public long ShoutPosterId { get; set; }
	public DateTime? ShoutCreated { get; set; }
	public DateTime? ShoutUpdated { get; set; }
	public bool IsLocked { get; set; }
	// 2021 configure settings
	public bool AreEnemiesAllowed { get; set; }
	public bool AreGroupFundsVisible { get; set; }
	public bool AreGroupGamesVisible { get; set; } = true;
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
}

public class GroupRole
{
	public long Id { get; set; }
	public long GroupId { get; set; }
	public string Name { get; set; } = "";
	public string Description { get; set; } = "";
	public int Rank { get; set; }
	public string PermissionsJson { get; set; } = "{}";
}

public class GroupMember
{
	public long Id { get; set; }
	public long GroupId { get; set; }
	public long UserId { get; set; }
	public long RoleId { get; set; }
	public bool IsPrimary { get; set; }
	public DateTime Created { get; set; }
}

public class JoinRequest
{
	public long Id { get; set; }
	public long GroupId { get; set; }
	public long UserId { get; set; }
	public DateTime Created { get; set; }
}

public class WallPost
{
	public long Id { get; set; }
	public long GroupId { get; set; }
	public long UserId { get; set; }
	public string Body { get; set; } = "";
	public DateTime Created { get; set; }
}

public class NameHistory
{
	public long Id { get; set; }
	public long GroupId { get; set; }
	public string Name { get; set; } = "";
	public DateTime Created { get; set; }
}

public class AuditEntry
{
	public long Id { get; set; }
	public long GroupId { get; set; }
	public long ActorId { get; set; }
	public string ActionType { get; set; } = "";
	public string DetailsJson { get; set; } = "{}"; // 2021 audit description fields (role names, shout text...)
	public long TargetId { get; set; }
	public DateTime Created { get; set; }
}

public class Relationship
{
	public long Id { get; set; }
	public long GroupId { get; set; }
	public long RelatedGroupId { get; set; }
	public string Type { get; set; } = "";
	public string Status { get; set; } = "";
	public DateTime Created { get; set; }
}

public class SocialLink
{
	public long Id { get; set; }
	public long GroupId { get; set; }
	public string Type { get; set; } = "";
	public string Title { get; set; } = "";
	public string Url { get; set; } = "";
}
