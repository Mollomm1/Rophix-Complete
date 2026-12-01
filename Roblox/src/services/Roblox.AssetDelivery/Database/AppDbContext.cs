using Microsoft.EntityFrameworkCore;

namespace Roblox.AssetDelivery.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.Asset> Assets => Set<Models.Asset>();
	public DbSet<Models.AssetVersion> AssetVersions => Set<Models.AssetVersion>();
	public DbSet<Models.UserAsset> UserAssets => Set<Models.UserAsset>();

	protected override void OnModelCreating(ModelBuilder modelBuilder)
	{
		modelBuilder.Entity<Models.AssetVersion>().HasIndex(x => new { x.AssetId, x.Version });
	}
}
