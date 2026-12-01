using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Roblox.PremiumFeatures.Database.Models;

public class Membership
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.None)]
	public long UserId { get; set; }
	public bool IsPremium { get; set; }
	public DateTime? Since { get; set; }
}
