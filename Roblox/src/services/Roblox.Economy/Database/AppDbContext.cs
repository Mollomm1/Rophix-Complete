using Microsoft.EntityFrameworkCore;

namespace Roblox.Economy.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.Balance> Balances => Set<Models.Balance>();
	public DbSet<Models.EconomyTransaction> Transactions => Set<Models.EconomyTransaction>();
	public DbSet<Models.ResaleListing> ResaleListings => Set<Models.ResaleListing>();
	public DbSet<Models.AssetStat> AssetStats => Set<Models.AssetStat>();
	public DbSet<Models.ResaleSale> ResaleSales => Set<Models.ResaleSale>();
	public DbSet<Models.Trade> Trades => Set<Models.Trade>();
	public DbSet<Models.TradeItem> TradeItems => Set<Models.TradeItem>();
	public DbSet<Models.GroupBalance> GroupBalances => Set<Models.GroupBalance>();
	public DbSet<Models.GroupTransaction> GroupTransactions => Set<Models.GroupTransaction>();
	public DbSet<Models.GroupRecurringPayout> GroupRecurringPayouts => Set<Models.GroupRecurringPayout>();
	public DbSet<Models.GiftCard> GiftCards => Set<Models.GiftCard>();
	public DbSet<Models.Credit> Credits => Set<Models.Credit>();
	public DbSet<Models.CreditTransaction> CreditTransactions => Set<Models.CreditTransaction>();
	public DbSet<Models.Order> Orders => Set<Models.Order>();
	public DbSet<Models.Subscription> Subscriptions => Set<Models.Subscription>();
	public DbSet<Models.StarCode> StarCodes => Set<Models.StarCode>();
	public DbSet<Models.StarCodeAffiliate> StarCodeAffiliates => Set<Models.StarCodeAffiliate>();
	public DbSet<Models.PromoCode> PromoCodes => Set<Models.PromoCode>();
	public DbSet<Models.PromoCodeRedemption> PromoCodeRedemptions => Set<Models.PromoCodeRedemption>();
	public DbSet<Models.ToyCodeBatch> ToyCodeBatches => Set<Models.ToyCodeBatch>();
	public DbSet<Models.ToyCode> ToyCodes => Set<Models.ToyCode>();
	public DbSet<Models.CodeItem> CodeItems => Set<Models.CodeItem>();

	protected override void OnModelCreating(ModelBuilder b)
	{
		b.Entity<Models.StarCode>().HasIndex(x => x.Code).IsUnique();
		b.Entity<Models.PromoCode>().HasIndex(x => x.Code).IsUnique();
		b.Entity<Models.PromoCodeRedemption>().HasIndex(x => new { x.PromoCodeId, x.UserId }).IsUnique(); // once per account
		b.Entity<Models.PromoCodeRedemption>().HasIndex(x => x.UserId);
		b.Entity<Models.ToyCodeBatch>().HasIndex(x => x.Batch).IsUnique();
		b.Entity<Models.ToyCode>().HasIndex(x => x.CodeHash).IsUnique();
		b.Entity<Models.ToyCode>().HasIndex(x => x.BatchId);
		b.Entity<Models.CodeItem>().HasIndex(x => new { x.Owner, x.OwnerId });
		b.Entity<Models.StarCode>().HasIndex(x => x.UserId);
		b.Entity<Models.StarCodeAffiliate>().HasIndex(x => x.StarCodeId);
		b.Entity<Models.Order>().HasIndex(x => x.StarCodeUserId);
		b.Entity<Models.Subscription>().HasIndex(x => new { x.Status, x.RenewsOn });
		b.Entity<Models.GiftCard>().HasIndex(x => x.CodeHash).IsUnique();   // redeem looks a card up by its hash
		b.Entity<Models.GiftCard>().HasIndex(x => x.Batch);
		b.Entity<Models.CreditTransaction>().HasIndex(x => x.UserId);
		b.Entity<Models.Order>().HasIndex(x => x.UserId);
		b.Entity<Models.Order>().Property(x => x.Currency).HasDefaultValue("USD");
		b.Entity<Models.Order>().HasIndex(x => x.ExternalRef).IsUnique().HasFilter("[ExternalRef] IS NOT NULL");
		b.Entity<Models.Order>().HasIndex(x => x.PaymentRef).HasFilter("[PaymentRef] IS NOT NULL");
		b.Entity<Models.Subscription>().HasIndex(x => x.StripeSubscriptionId).IsUnique().HasFilter("[StripeSubscriptionId] IS NOT NULL");
	}
}
