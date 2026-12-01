namespace Roblox.PrivateMessages.Database.Models;

public class Message
{
	public long Id { get; set; }
	public long SenderId { get; set; }
	public long RecipientId { get; set; }
	public string Subject { get; set; } = "";
	public string Body { get; set; } = "";
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
	public bool IsRead { get; set; }
	public bool IsSystemMessage { get; set; }
	public bool SenderArchived { get; set; }
	public bool RecipientArchived { get; set; }
}
