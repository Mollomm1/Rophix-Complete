namespace Roblox.Users.Database.Models;

public class User
{
    public long Id { get; set; }

    public string Username { get; set; }
    public string? DisplayName { get; set; }
    public string? Status { get; set; }
    public long? DiscordId {get; set; }
    /// <summary>Discord username as of the last signup, link or Discord login (shown in account settings).</summary>
    public string? DiscordUsername { get; set; }

    public DateTime CreatedAt { get; set; }
}