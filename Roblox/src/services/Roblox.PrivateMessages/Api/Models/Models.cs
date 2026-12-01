namespace Roblox.PrivateMessages.Api.Models;

public class SendMessageRequest
{
	public long? recipientId { get; set; }
	public string? subject { get; set; }
	public string? body { get; set; }
	public long? replyMessageId { get; set; }
}

public class BatchMessagesRequest
{
	public long[]? messageIds { get; set; }
}
