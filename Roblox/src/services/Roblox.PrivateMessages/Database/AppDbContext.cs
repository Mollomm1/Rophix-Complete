using Microsoft.EntityFrameworkCore;

namespace Roblox.PrivateMessages.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.Message> Messages => Set<Models.Message>();
	public DbSet<Models.Announcement> Announcements => Set<Models.Announcement>();
	public DbSet<Models.AnnouncementRead> AnnouncementReads => Set<Models.AnnouncementRead>();

	protected override void OnModelCreating(ModelBuilder b)
	{
		b.Entity<Models.AnnouncementRead>().HasIndex(x => new { x.UserId, x.AnnouncementId }).IsUnique();
		// inbox / unread badge on every page, sent box
		b.Entity<Models.Message>().HasIndex(x => new { x.RecipientId, x.RecipientArchived, x.IsRead });
		b.Entity<Models.Message>().HasIndex(x => new { x.SenderId, x.SenderArchived });
	}
}
