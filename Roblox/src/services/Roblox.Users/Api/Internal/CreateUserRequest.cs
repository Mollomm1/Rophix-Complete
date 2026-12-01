namespace Roblox.Users.Api.Internal;

public class CreateUserRequest
{
    public long? userId { get; set; }
    public required string username { get; set; }
    public string? displayName { get; set; }
    public string? status { get; set; }
    public string? discordId {get; set;}
    /// <summary>When set with discordId, creation fails (code 9) if that many accounts already use the Discord account.</summary>
    public int? maxDiscordAccounts { get; set; }
    public string? discordUsername { get; set; }
}

public class LinkDiscordRequest
{
    public required string discordId { get; set; }
    public string? discordUsername { get; set; }
    /// <summary>Fails (code 9) when the Discord account already has this many accounts.</summary>
    public int maxDiscordAccounts { get; set; } = 1;
}

public class DiscordUsernameRequest
{
    public string? discordUsername { get; set; }
}
