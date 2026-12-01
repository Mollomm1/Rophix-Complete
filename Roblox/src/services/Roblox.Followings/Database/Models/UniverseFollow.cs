namespace Roblox.Followings.Database.Models;

public class UniverseFollow
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public long UniverseId { get; set; }
	public DateTime Created { get; set; }
}
