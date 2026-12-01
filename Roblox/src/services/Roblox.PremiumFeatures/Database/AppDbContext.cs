using Microsoft.EntityFrameworkCore;

namespace Roblox.PremiumFeatures.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.Membership> Memberships => Set<Models.Membership>();
}
