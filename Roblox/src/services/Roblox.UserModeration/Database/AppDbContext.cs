using Microsoft.EntityFrameworkCore;

namespace Roblox.UserModeration.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.Punishment> Punishments => Set<Models.Punishment>();
	public DbSet<Models.AbuseReport> AbuseReports => Set<Models.AbuseReport>();

	protected override void OnModelCreating(ModelBuilder b)
	{
		b.Entity<Models.Punishment>().HasIndex(x => x.UserId);
		b.Entity<Models.Punishment>().Property(x => x.Type).HasMaxLength(32);
		b.Entity<Models.Punishment>().Property(x => x.Reason).HasMaxLength(100);
		b.Entity<Models.Punishment>().Property(x => x.OffensiveItem).HasMaxLength(1000);
		b.Entity<Models.Punishment>().Property(x => x.ModeratorNote).HasMaxLength(2000);

		var r = b.Entity<Models.AbuseReport>();
		r.HasIndex(x => new { x.Status, x.Id });
		r.HasIndex(x => x.AbuserId);
		r.HasIndex(x => new { x.ReporterId, x.Created });
		r.HasIndex(x => new { x.TargetType, x.TargetId });
		r.Property(x => x.TargetType).HasMaxLength(16);
		r.Property(x => x.Category).HasMaxLength(32);
		r.Property(x => x.Comment).HasMaxLength(1000);
		r.Property(x => x.Source).HasMaxLength(8);
		r.Property(x => x.JobId).HasMaxLength(64);
		r.Property(x => x.ChatLog).HasMaxLength(4000);
		r.Property(x => x.Status).HasMaxLength(12);
		r.Property(x => x.HandledNote).HasMaxLength(1000);
	}
}
