using Microsoft.EntityFrameworkCore;

namespace Roblox.Inventory.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.UserAsset> UserAssets => Set<Models.UserAsset>();
	public DbSet<Models.UserCollection> UserCollections => Set<Models.UserCollection>();
}
