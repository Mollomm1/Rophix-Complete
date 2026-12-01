namespace Roblox.Users.Database.Models.Usernames;

public class UsernameChange
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Username { get; set; }
    public DateTime ChangedAt { get; set; }
    public string Cause { get; set; } // FOR AUDIT
}
