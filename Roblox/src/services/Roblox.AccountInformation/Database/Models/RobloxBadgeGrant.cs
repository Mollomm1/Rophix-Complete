namespace Roblox.AccountInformation.Database.Models;

// hand awarded roblox badges (official model maker, retired ones), the rest are worked out live
public class RobloxBadgeGrant
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public int BadgeId { get; set; }
	public DateTime Granted { get; set; }
}
