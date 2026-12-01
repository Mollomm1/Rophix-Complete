using Microsoft.EntityFrameworkCore;

namespace Roblox.AccountInformation.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.AccountInfo> AccountInfos => Set<Models.AccountInfo>();
	public DbSet<Models.RobloxBadgeGrant> RobloxBadgeGrants => Set<Models.RobloxBadgeGrant>();

	protected override void OnModelCreating(ModelBuilder b)
	{
		b.Entity<Models.RobloxBadgeGrant>().HasIndex(x => new { x.UserId, x.BadgeId }).IsUnique();
	}
}
