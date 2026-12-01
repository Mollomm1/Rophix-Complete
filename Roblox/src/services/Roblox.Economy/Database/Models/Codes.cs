using System.ComponentModel.DataAnnotations;

namespace Roblox.Economy.Database.Models;

// Promo codes: a custom code (ROPHIXLAUNCH) that gives Robux and/or items, used by many people (each once), until it
// runs out of uses or expires. Redeemed on /redeem along with Roblox Cards and toy codes.
public class PromoCode
{
	public long Id { get; set; }
	[MaxLength(32)] public string Code { get; set; } = "";   // upper case, letters and digits
	public long Robux { get; set; }
	public int? MaxUses { get; set; }                         // null: no limit
	public int Uses { get; set; }
	public DateTime? Expires { get; set; }
	public bool Disabled { get; set; }
	[MaxLength(200)] public string? Note { get; set; }
	public long CreatedBy { get; set; }
	public DateTime Created { get; set; }
}

public class PromoCodeRedemption
{
	public long Id { get; set; }
	public long PromoCodeId { get; set; }
	public long UserId { get; set; }
	public DateTime Created { get; set; }
}

// Toy codes: like the codes in a toy's box. Made in batches like Roblox Cards (only the hash is kept), each one works
// once, and every code of a batch gives the same Robux and/or items.
public class ToyCodeBatch
{
	public long Id { get; set; }
	[MaxLength(64)] public string Batch { get; set; } = "";
	public long Robux { get; set; }
	public int Count { get; set; }
	[MaxLength(200)] public string? Note { get; set; }
	public DateTime? Expires { get; set; }
	public long CreatedBy { get; set; }
	public DateTime Created { get; set; }
}

public class ToyCode
{
	public long Id { get; set; }
	public long BatchId { get; set; }
	[MaxLength(64)] public string CodeHash { get; set; } = "";
	[MaxLength(8)] public string CodeHint { get; set; } = "";
	public bool Disabled { get; set; }
	public long? RedeemedBy { get; set; }
	public DateTime? Redeemed { get; set; }
}

// the items a promo code or a toy code batch gives
public class CodeItem
{
	public long Id { get; set; }
	[MaxLength(8)] public string Owner { get; set; } = "Promo"; // Promo (PromoCodes.Id) | Toy (ToyCodeBatches.Id)
	public long OwnerId { get; set; }
	public long AssetId { get; set; }
	public int AssetTypeId { get; set; }
	[MaxLength(100)] public string Name { get; set; } = "";
}
