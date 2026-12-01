using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Roblox.Economy.Database.Models;

public class Balance
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.None)]
	public long UserId { get; set; }
	public long Robux { get; set; }
}

public class EconomyTransaction
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public DateTime Created { get; set; }
	public bool IsPending { get; set; }
	public string Type { get; set; } = "";
	public long Amount { get; set; }
	public string CurrencyType { get; set; } = "Robux";
	public string? AgentType { get; set; }
	public long? AgentId { get; set; }
	public string? AgentName { get; set; }
	// what changed hands, the transactions page links it
	public long? ItemId { get; set; }
	public string? ItemName { get; set; }
	public string? ItemType { get; set; }
}

public class ResaleListing
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.None)]
	public long UserAssetId { get; set; }
	public long AssetId { get; set; }
	public long SellerId { get; set; }
	public long Price { get; set; }
	public long SerialNumber { get; set; }
}

public class AssetStat
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.None)]
	public long AssetId { get; set; }
	public long AssetStock { get; set; }
	public long Sales { get; set; }
	public long NumberRemaining { get; set; }
	public long RecentAveragePrice { get; set; }
	public long OriginalPrice { get; set; }
}

// one resale, feeds the price chart / volume bars / recent average price
public class ResaleSale
{
	public long Id { get; set; }
	public long AssetId { get; set; }
	public long UserAssetId { get; set; }
	public long SellerId { get; set; }
	public long BuyerId { get; set; }
	public long Price { get; set; }
	public DateTime Created { get; set; }
}

// trades.roblox.com: one row per trade, sender = who sent this version (a counter is a new trade)
public class Trade
{
	public long Id { get; set; }
	public long SenderId { get; set; }
	public long ReceiverId { get; set; }
	public string Status { get; set; } = "Open";
	public long SenderRobux { get; set; }
	public long ReceiverRobux { get; set; }
	public DateTime Created { get; set; }
	public DateTime Expiration { get; set; }
	public DateTime Updated { get; set; }
}

// a copy on one side of a trade, OwnerId is whoever gives it
public class TradeItem
{
	public long Id { get; set; }
	public long TradeId { get; set; }
	public long OwnerId { get; set; }
	public long UserAssetId { get; set; }
	public long AssetId { get; set; }
}

public class GroupBalance
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.None)]
	public long GroupId { get; set; }
	public long Robux { get; set; }
}

// group funds ledger: Sale, GroupPayout (out), RecurringPayout (out), Purchase
public class GroupTransaction
{
	public long Id { get; set; }
	public long GroupId { get; set; }
	public DateTime Created { get; set; }
	public bool IsPending { get; set; }
	public string Type { get; set; } = "";
	public long Amount { get; set; }
	public string? AgentType { get; set; }
	public long? AgentId { get; set; }
	public long? ItemId { get; set; }
	public string? ItemName { get; set; }
	public string? ItemType { get; set; }
}

// a Roblox Card (gift card): a code worth store credit (Kind "Credit", Value in US cents) or Robux (Kind "Robux").
// Only the code's hash is kept: the code is shown once, when an admin makes it (CodeHint is its last 4 for the panel)
public class GiftCard
{
	public long Id { get; set; }
	[MaxLength(64)] public string CodeHash { get; set; } = "";
	[MaxLength(8)] public string CodeHint { get; set; } = "";
	[MaxLength(16)] public string Kind { get; set; } = "Credit";
	[MaxLength(8)] public string Format { get; set; } = "RI";   // PIN format: Numeric | RB | RI (Legacy: the first cards, XXXX-XXXX-XXXX)
	public long Value { get; set; }
	[MaxLength(200)] public string? Note { get; set; }
	[MaxLength(64)] public string? Batch { get; set; }
	public long CreatedBy { get; set; }
	public DateTime Created { get; set; }
	public DateTime? Expires { get; set; }
	public bool Disabled { get; set; }
	public long? RedeemedBy { get; set; }
	public DateTime? Redeemed { get; set; }
}

// Roblox Credit: what redeemed cards leave on an account, spent at checkout (US cents)
public class Credit
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.None)]
	public long UserId { get; set; }
	public long Cents { get; set; }
}

// the credit ledger: GiftCard (in), Purchase (out), Adjustment
public class CreditTransaction
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public DateTime Created { get; set; }
	[MaxLength(32)] public string Type { get; set; } = "";
	public long Cents { get; set; }
	[MaxLength(200)] public string? Description { get; set; }
	public long? GiftCardId { get; set; }
	public long? OrderId { get; set; }
}

// a checkout: what was bought, how it was paid, what it gave
public class Order
{
	public long Id { get; set; }
	public long UserId { get; set; }
	public DateTime Created { get; set; }
	[MaxLength(32)] public string ProductId { get; set; } = "";
	[MaxLength(100)] public string ProductName { get; set; } = "";
	public long PriceCents { get; set; }
	public long Robux { get; set; }
	[MaxLength(32)] public string PaymentMethod { get; set; } = "";
	[MaxLength(16)] public string Status { get; set; } = "Completed";
	[MaxLength(16)] public string Kind { get; set; } = "Robux";          // Robux, Premium, PremiumRenewal
	[MaxLength(32)] public string? StarCode { get; set; }                 // the star code used, and what its creator got
	public long? StarCodeUserId { get; set; }
	public long StarCodeCents { get; set; }           // the creator's 5% of the price, paid into their Roblox Credit
	[MaxLength(3)] public string Currency { get; set; } = "USD";
	[MaxLength(100)] public string? ExternalRef { get; set; }            // stripe checkout session or invoice: one order each
	[MaxLength(100)] public string? PaymentRef { get; set; }             // stripe payment intent, what refunds and disputes point at
	public long RefundedCents { get; set; }                              // refunded so far (stripe's running total)
	[MaxLength(16)] public string? Dispute { get; set; }                 // open, won, lost
	public long ReversedRobux { get; set; }                              // taken back for refunds / disputes so far
	public long ReversedStarCents { get; set; }
}

// Roblox Premium bought at checkout: one row per user, renewed monthly from Roblox Credit (SubscriptionRenewals)
public class Subscription
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.None)]
	public long UserId { get; set; }
	[MaxLength(32)] public string ProductId { get; set; } = "";
	[MaxLength(100)] public string Name { get; set; } = "";
	public long Robux { get; set; }
	public long PriceCents { get; set; }
	public DateTime Started { get; set; }
	public DateTime RenewsOn { get; set; }
	public bool AutoRenew { get; set; } = true;
	[MaxLength(16)] public string Status { get; set; } = "Active";      // Active, Lapsed (credit ran out), Ended (cancelled)
	public bool MembershipOn { get; set; }                               // what premiumfeatures was last told
	[MaxLength(100)] public string? StripeSubscriptionId { get; set; }   // billed by stripe, not renewed from credit
}

// a creator's star code: purchases made with it pay them 5% of the price as Roblox Credit, on top (StarCodes.cs)
public class StarCode
{
	public long Id { get; set; }
	[MaxLength(32)] public string Code { get; set; } = "";             // upper case, letters and digits
	public long UserId { get; set; }
	public bool Active { get; set; } = true;
	[MaxLength(200)] public string? Note { get; set; }
	public long CreatedBy { get; set; }
	public DateTime Created { get; set; }
}

// share of every incoming sale paid straight to a member
public class GroupRecurringPayout
{
	public long Id { get; set; }
	public long GroupId { get; set; }
	public long UserId { get; set; }
	public int Percentage { get; set; }
}

// the star code saved on an account (accountinformation /v1/star-code-affiliates); checkout uses it
public class StarCodeAffiliate
{
	[Key]
	[DatabaseGenerated(DatabaseGeneratedOption.None)]
	public long UserId { get; set; }
	public long StarCodeId { get; set; }
	public DateTime Created { get; set; }
}
