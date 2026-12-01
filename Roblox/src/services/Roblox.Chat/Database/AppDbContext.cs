using Microsoft.EntityFrameworkCore;

namespace Roblox.Chat.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.Conversation> Conversations => Set<Models.Conversation>();
	public DbSet<Models.Participant> Participants => Set<Models.Participant>();
	public DbSet<Models.Message> Messages => Set<Models.Message>();

	protected override void OnModelCreating(ModelBuilder b)
	{
		b.Entity<Models.Conversation>().Property(x => x.Title).HasMaxLength(150);
		b.Entity<Models.Conversation>().Property(x => x.Type).HasMaxLength(32);
		b.Entity<Models.Participant>().HasIndex(x => new { x.ConversationId, x.UserId }).IsUnique();
		b.Entity<Models.Participant>().HasIndex(x => x.UserId);
		b.Entity<Models.Message>().HasKey(x => x.Id);
		b.Entity<Models.Message>().Property(x => x.Id).HasMaxLength(36);
		b.Entity<Models.Message>().Property(x => x.MessageType).HasMaxLength(32);
		b.Entity<Models.Message>().Property(x => x.EventType).HasMaxLength(64);
		b.Entity<Models.Message>().Property(x => x.Content).HasMaxLength(4000);
		b.Entity<Models.Message>().HasIndex(x => new { x.ConversationId, x.Sent });
	}
}
