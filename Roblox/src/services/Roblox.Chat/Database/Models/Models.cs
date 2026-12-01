namespace Roblox.Chat.Database.Models;

public class Conversation
{
	public long Id { get; set; }
	public string? Title { get; set; } // null = default title from the members
	public string Type { get; set; } = "OneToOneConversation"; // or MultiUserConversation
	public long InitiatorId { get; set; }
	public long? UniverseId { get; set; }
	public long? RootPlaceId { get; set; }
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
}

public class Participant
{
	public long Id { get; set; }
	public long ConversationId { get; set; }
	public long UserId { get; set; }
	public DateTime JoinedAt { get; set; }
	public DateTime LastReadAt { get; set; }
	public DateTime? LeftAt { get; set; } // left or removed, keeps old messages readable for nobody
}

public class Message
{
	public string Id { get; set; } = ""; // guid string like 2021
	public long ConversationId { get; set; }
	public long SenderId { get; set; }
	public string MessageType { get; set; } = "PlainText"; // PlainText, Link, EventBased
	public string Content { get; set; } = "";
	public long? LinkUniverseId { get; set; }
	public string? EventType { get; set; } // SetConversationUniverse
	public DateTime Sent { get; set; }
}
