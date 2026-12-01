using Microsoft.EntityFrameworkCore;

namespace Roblox.Badges.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.Badge> Badges => Set<Models.Badge>();
	public DbSet<Models.BadgeAward> BadgeAwards => Set<Models.BadgeAward>();
}
