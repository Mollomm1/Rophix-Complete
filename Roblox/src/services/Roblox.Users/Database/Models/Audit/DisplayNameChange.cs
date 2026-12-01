namespace Roblox.Users.Database.Models.Audit;

public class DisplayNameChange
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string DisplayName { get; set; }
    public DateTime ChangedAt { get; set; }
    public string Cause { get; set; }
}
