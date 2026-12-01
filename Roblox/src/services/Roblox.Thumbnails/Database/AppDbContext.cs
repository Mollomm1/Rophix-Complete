using Microsoft.EntityFrameworkCore;

namespace Roblox.Thumbnails.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.RenderCache> Renders => Set<Models.RenderCache>();
	public DbSet<Models.PendingRender> Pending => Set<Models.PendingRender>();
	public DbSet<Models.ThumbFile> Files => Set<Models.ThumbFile>();
	public DbSet<Models.AppearanceRender> AppearanceRenders => Set<Models.AppearanceRender>();

	protected override void OnModelCreating(ModelBuilder b)
	{
		b.Entity<Models.AppearanceRender>(e =>
		{
			e.Property(x => x.Hash).HasMaxLength(64);
			e.Property(x => x.Kind).HasMaxLength(64);
			e.Property(x => x.Size).HasMaxLength(128);
			e.HasIndex(x => new { x.Hash, x.Kind, x.Size }).IsUnique();
		});
		b.Entity<Models.ThumbFile>(e =>
		{
			e.HasKey(x => x.Hash);
			e.Property(x => x.Hash).HasMaxLength(64);
		});
	}
}
