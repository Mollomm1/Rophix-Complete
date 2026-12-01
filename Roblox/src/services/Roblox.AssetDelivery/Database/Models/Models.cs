using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Roblox.AssetDelivery.Database.Models;

public class Asset
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.None)]
	public long Id { get; set; }
	public string Name { get; set; } = "";
	public string Alias { get; set; } = "";
	public int AssetTypeId { get; set; }
	public long CreatorId { get; set; }
	public int CreatorType { get; set; }
	public DateTime Created { get; set; }
	public int CurrentVersion { get; set; }
	public bool IsUnlisted { get; set; } // hidden from library search, still opens by link
	public bool IsLocal { get; set; } // made here (upload, place, pass), id from the 2021 counter; imports keep their roblox id
	public int ModerationStatus { get; set; } // AssetModeration: 0 approved, 1 pending review, 2 rejected
	public long? ModeratedBy { get; set; }
	public DateTime? ModeratedAt { get; set; }
	public string? ModerationNote { get; set; }
}

public class AssetVersion
{
	public long Id { get; set; }
	public long AssetId { get; set; }
	public int Version { get; set; }
	public string ContentHash { get; set; } = "";
	public string StorageKey { get; set; } = "";
	public long Size { get; set; }
	public DateTime Created { get; set; }
}

public class UserAsset
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.None)]
	public long UserAssetId { get; set; }
	public long AssetId { get; set; }
	public long UserId { get; set; }
}
