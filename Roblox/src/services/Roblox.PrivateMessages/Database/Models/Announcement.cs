namespace Roblox.PrivateMessages.Database.Models;

// News tab posts, everyone sees the same list
public class Announcement
{
	public long Id { get; set; }
	public long SenderId { get; set; } // admin who posted it
	public string Subject { get; set; } = "";
	public string Body { get; set; } = "";
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
}

// news the user opened, the News tab badge counts the rest
public class AnnouncementRead
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public long AnnouncementId { get; set; }
	public DateTime Created { get; set; }
}
