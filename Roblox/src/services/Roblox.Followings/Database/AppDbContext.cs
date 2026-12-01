using Microsoft.EntityFrameworkCore;

namespace Roblox.Followings.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.UniverseFollow> UniverseFollows => Set<Models.UniverseFollow>();
}
