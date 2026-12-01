namespace Roblox.UserModeration.Database.Models;

public class Punishment
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public string Type { get; set; } = "Warning"; // see PunishmentTypes
	public string? Reason { get; set; } // abuse type
	public string? OffensiveItem { get; set; }
	public string? ModeratorNote { get; set; }
	public long ModeratorId { get; set; }
	public DateTime Created { get; set; }
	public DateTime? EndDate { get; set; } // bans only
	public DateTime? ReactivatedAt { get; set; } // user agreed and came back
	public DateTime? PardonedAt { get; set; }
	public long? PardonedBy { get; set; }
	public DateTime? PurgedAt { get; set; } // delete only, data gone, can not be pardoned anymore
}
