namespace Roblox.UserModeration.Database.Models;

/// <summary>
/// One report: from the site's report pages (users, items, games, badges, messages) or from the in-game report menu.
/// Moderators work through them in the admin panel; reports never punish anyone by themselves.
/// </summary>
public class AbuseReport
{
	public long Id { get; set; }
	public long ReporterId { get; set; }
	public bool ReporterVerified { get; set; } = true; // false: in-game report without a session, the id is what the client said
	public string TargetType { get; set; } = "User"; // see AbuseReports.Types
	public long TargetId { get; set; }
	public long? AbuserId { get; set; } // the user it's about, when known
	public string Category { get; set; } = "Other";
	public string? Comment { get; set; }
	public string Source { get; set; } = "Web"; // Web | InGame
	public long? PlaceId { get; set; }
	public string? JobId { get; set; }
	public string? ChatLog { get; set; } // in-game: the chat lines the client sent along
	public DateTime Created { get; set; }
	public string Status { get; set; } = "Open"; // Open | Resolved | Dismissed
	public long? HandledBy { get; set; }
	public DateTime? HandledAt { get; set; }
	public string? HandledNote { get; set; }
}
