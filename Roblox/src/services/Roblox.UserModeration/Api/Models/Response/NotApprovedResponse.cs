namespace Roblox.UserModeration.Api.Models.Response;

public class NotApprovedResponse
{
	public long punishedUserId { get; set; }
	public string? messageToUser { get; set; }
	public string? punishmentTypeDescription { get; set; }
	public long punishmentId { get; set; }
	public string? beginDate { get; set; }
	public string? endDate { get; set; }
	public Client.BadUtterance[] badUtterances { get; set; } = Array.Empty<Client.BadUtterance>();
}
