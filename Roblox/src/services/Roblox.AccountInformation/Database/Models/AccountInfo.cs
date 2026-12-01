using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Roblox.AccountInformation.Database.Models;

public class AccountInfo
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.None)]
	public long UserId { get; set; }
	public int? BirthMonth { get; set; }
	public int? BirthDay { get; set; }
	public int? BirthYear { get; set; }
	public string Description { get; set; } = "";
	public int Gender { get; set; } = 1;
	// social networks (promotion channels)
	public string Facebook { get; set; } = "";
	public string Twitter { get; set; } = "";
	public string Youtube { get; set; } = "";
	public string Twitch { get; set; } = "";
	public string PromotionChannelsVisibility { get; set; } = "AllUsers";
}
