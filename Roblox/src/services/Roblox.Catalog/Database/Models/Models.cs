namespace Roblox.Catalog.Database.Models;

public class Bundle
{
	public long Id { get; set; }
	public string Name { get; set; } = "";
	public string Description { get; set; } = "";
	public string BundleType { get; set; } = "";
	public long CreatorId { get; set; }
	public int CreatorType { get; set; }
	public int PriceRobux { get; set; }
	public bool IsForSale { get; set; }
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
	// the bundle's UserOutfit (bodyColors/scale) as avatar json, used for thumbs and when wearing it
	public string OutfitJson { get; set; } = "";
}

public class BundleItem
{
	public long Id { get; set; }
	public long BundleId { get; set; }
	public long AssetId { get; set; }
	public string Name { get; set; } = "";
	public string Type { get; set; } = "";
	public int AssetTypeId { get; set; }
}

public class Favorite
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public string TargetType { get; set; } = "";
	public long TargetId { get; set; }
	public DateTime Created { get; set; }
}

public class BundlePurchase
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public long BundleId { get; set; }
	public DateTime Created { get; set; }
}

// one row per asset listed in the catalog, id is the asset id
public class CatalogItem
{
	public long AssetId { get; set; }
	public string Name { get; set; } = "";
	public string Description { get; set; } = "";
	public int AssetTypeId { get; set; }
	public long CreatorId { get; set; }
	public int CreatorType { get; set; }
	public int PriceRobux { get; set; }
	public bool IsForSale { get; set; }
	public bool IsLimited { get; set; }
	public bool IsLimitedUnique { get; set; }
	public int? Stock { get; set; }
	public long Sales { get; set; }
	public string Genres { get; set; } = "All";
	public bool IsFeatured { get; set; }
	public DateTime? OffSaleDeadline { get; set; }
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
}

// a gift: at OpensAt the gift item (same asset id, so every copy anyone owns or wears) gets a new version: the
// content of SourceAssetId (a roblox item imported for it, or a file uploaded for it), optionally a new name and
// description. Until then the source asset is hidden from every public api (catalog query filter here,
// Roblox.ServiceDiscovery.HiddenAssets elsewhere); once opened the source is delisted, the gift carries its content.
// Status Scheduled -> Opening (claimed by one catalog instance, lease in ClaimedAt) -> Opened
public class Gift
{
	public long Id { get; set; }
	public long GiftAssetId { get; set; }
	public long SourceAssetId { get; set; }
	public string SourceKind { get; set; } = "Roblox"; // Roblox (imported item) or Upload (file stored for it)
	public string? NewName { get; set; } // null: keep (or the source's when UseSourceInfo)
	public string? NewDescription { get; set; }
	public bool UseSourceInfo { get; set; } // name/description from the roblox item when not set here
	public DateTime OpensAt { get; set; }
	public string Status { get; set; } = "Scheduled";
	public DateTime? ClaimedAt { get; set; }
	public string? ClaimedBy { get; set; }
	public DateTime? OpenedAt { get; set; }
	public int? PublishedVersion { get; set; } // the gift's version number made at open
	public int AvatarsUpdated { get; set; }
	public int Attempts { get; set; }
	public string? LastError { get; set; }
	public long CreatedBy { get; set; }
	public DateTime Created { get; set; }
	public DateTime Updated { get; set; }
}
