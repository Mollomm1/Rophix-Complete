namespace Roblox.AccountSettings.Database.Models;

// one row per user, created on first change. enum names are stored as strings like the api returns them
public class UserSettings
{
	public long UserId { get; set; }
	public string AppChatPrivacy { get; set; } = "Friends";
	public string GameChatPrivacy { get; set; } = "AllUsers";
	public string PrivateMessagePrivacy { get; set; } = "AllUsers";
	public string InventoryPrivacy { get; set; } = "AllUsers";
	public string TradePrivacy { get; set; } = "All";
	public string TradeValue { get; set; } = "None";
	public string FollowMePrivacy { get; set; } = "Friends"; // who can see my server and join me in it
	public string Theme { get; set; } = "Light";
	public string? Locale { get; set; } // site language (en_us, de_de...), null = never picked
	public DateTime Updated { get; set; }
}

public class Block
{
	public long Id { get; set; }
	public long UserId { get; set; } // who blocked
	public long BlockedUserId { get; set; }
	public DateTime Created { get; set; }
}
