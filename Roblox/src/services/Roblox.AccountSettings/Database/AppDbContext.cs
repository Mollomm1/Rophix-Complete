using Microsoft.EntityFrameworkCore;

namespace Roblox.AccountSettings.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.UserSettings> Settings => Set<Models.UserSettings>();
	public DbSet<Models.Block> Blocks => Set<Models.Block>();

	protected override void OnModelCreating(ModelBuilder b)
	{
		b.Entity<Models.UserSettings>().HasKey(x => x.UserId);
		b.Entity<Models.UserSettings>().Property(x => x.UserId).ValueGeneratedNever();
		foreach (var p in new[] { "AppChatPrivacy", "GameChatPrivacy", "PrivateMessagePrivacy", "InventoryPrivacy", "TradePrivacy", "TradeValue", "Theme", "FollowMePrivacy" })
			b.Entity<Models.UserSettings>().Property(p).HasMaxLength(40);
		b.Entity<Models.Block>().HasIndex(x => new { x.UserId, x.BlockedUserId }).IsUnique();
		b.Entity<Models.Block>().HasIndex(x => x.BlockedUserId);
	}
}
