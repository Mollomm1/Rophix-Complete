using Microsoft.EntityFrameworkCore;

namespace Roblox.Notifications.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.StreamNotification> Notifications => Set<Models.StreamNotification>();
	public DbSet<Models.StreamState> States => Set<Models.StreamState>();
	public DbSet<Models.GameUpdate> GameUpdates => Set<Models.GameUpdate>();
	public DbSet<Models.GameUpdateInteraction> GameUpdateInteractions => Set<Models.GameUpdateInteraction>();

	protected override void OnModelCreating(ModelBuilder b)
	{
		b.Entity<Models.StreamNotification>().HasIndex(x => new { x.UserId, x.EventDate });
		b.Entity<Models.StreamNotification>().HasIndex(x => x.PublicId).IsUnique();
		b.Entity<Models.StreamState>().HasKey(x => x.UserId);
		b.Entity<Models.StreamState>().Property(x => x.UserId).ValueGeneratedNever();
		b.Entity<Models.GameUpdate>().HasIndex(x => new { x.UniverseId, x.CreatedOn });
		b.Entity<Models.GameUpdateInteraction>().HasIndex(x => new { x.GameUpdateId, x.UserId, x.Type }).IsUnique();
	}
}
