namespace Roblox.Badges.Database.Models;

public class Badge
{
	public long Id { get; set; }
	public string Name { get; set; } = "";
	public string Description { get; set; } = "";
	public bool Enabled { get; set; } = true;
	public long IconImageId { get; set; }
	public long CreatorId { get; set; }
	public int CreatorType { get; set; }
	public long UniverseId { get; set; }
	public long AwardCount { get; set; }
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
}

public class BadgeAward
{
	public long Id { get; set; }
	public long BadgeId { get; set; }
	public long UserId { get; set; }
	public DateTime Awarded { get; set; }
}
