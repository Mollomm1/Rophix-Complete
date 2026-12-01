using System.ComponentModel.DataAnnotations.Schema;

namespace Roblox.Avatar.Database.Models;

public class UserAvatar
{
	[System.ComponentModel.DataAnnotations.Key]
	[System.ComponentModel.DataAnnotations.Schema.DatabaseGenerated(
		System.ComponentModel.DataAnnotations.Schema.DatabaseGeneratedOption.None)]
	public long UserId { get; set; }
	public string PlayerAvatarType { get; set; } = "R15";
	public int HeadColorId { get; set; } = 24;
	public int TorsoColorId { get; set; } = 23;
	public int RightArmColorId { get; set; } = 24;
	public int LeftArmColorId { get; set; } = 24;
	public int RightLegColorId { get; set; } = 26;
	public int LeftLegColorId { get; set; } = 26;
	public double Height { get; set; } = 1;
	public double Width { get; set; } = 1;
	public double Head { get; set; } = 1;
	public double Depth { get; set; } = 1;
	public double Proportion { get; set; } = 0;
	public double BodyType { get; set; } = 0;
}

public class WornAsset
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public long AssetId { get; set; }
	public string Name { get; set; } = "";
	public int AssetTypeId { get; set; }
}

public class Outfit
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public string Name { get; set; } = "";
	public bool IsEditable { get; set; } = true;
	public string BodyColorsJson { get; set; } = "";
	public string ScaleJson { get; set; } = "";
	public string PlayerAvatarType { get; set; } = "R15";
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
}

public class OutfitAsset
{
	public long Id { get; set; }
	public long OutfitId { get; set; }
	public long AssetId { get; set; }
	public string Name { get; set; } = "";
	public int AssetTypeId { get; set; }
}

public class RecentItem
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public string ListType { get; set; } = "";
	public long AssetId { get; set; }
	public string Name { get; set; } = "";
	public int AssetTypeId { get; set; }
	public DateTime Created { get; set; }
}

// emote wheel slots 1-8, one asset per slot
public class UserEmote
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public int Position { get; set; }
	public long AssetId { get; set; }
	public string Name { get; set; } = "";
}
