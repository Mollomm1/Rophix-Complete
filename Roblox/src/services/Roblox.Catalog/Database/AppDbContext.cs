using Microsoft.EntityFrameworkCore;

namespace Roblox.Catalog.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.Bundle> Bundles => Set<Models.Bundle>();
	public DbSet<Models.BundleItem> BundleItems => Set<Models.BundleItem>();
	public DbSet<Models.Favorite> Favorites => Set<Models.Favorite>();
	public DbSet<Models.BundlePurchase> BundlePurchases => Set<Models.BundlePurchase>();
	public DbSet<Models.CatalogItem> Items => Set<Models.CatalogItem>();
	public DbSet<Models.Gift> Gifts => Set<Models.Gift>();

	protected override void OnModelCreating(ModelBuilder b)
	{
		b.Entity<Models.CatalogItem>(e =>
		{
			e.HasKey(x => x.AssetId);
			e.Property(x => x.AssetId).ValueGeneratedNever(); // asset id, not ours to pick
			e.HasIndex(x => new { x.AssetTypeId, x.IsForSale });
			e.HasIndex(x => x.Updated);
			// the source (next version) of an unopened gift doesn't exist for the public endpoints. internal (i1) ones and the
			// gift opener use IgnoreQueryFilters()
			e.HasQueryFilter(x => !Gifts.Any(g => g.SourceAssetId == x.AssetId && g.Status != "Opened"));
		});
		b.Entity<Models.Gift>(e =>
		{
			e.HasIndex(x => x.GiftAssetId); // one at a time (checked on create), the next gift can give it another version later
			e.HasIndex(x => x.SourceAssetId).IsUnique();
			e.Property(x => x.SourceKind).HasMaxLength(16);
			e.Property(x => x.NewName).HasMaxLength(200);
			e.HasIndex(x => new { x.Status, x.OpensAt });
			e.Property(x => x.Status).HasMaxLength(16);
			e.Property(x => x.ClaimedBy).HasMaxLength(64);
		});
	}
}
