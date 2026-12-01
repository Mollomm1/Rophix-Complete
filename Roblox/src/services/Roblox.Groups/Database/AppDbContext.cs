using Microsoft.EntityFrameworkCore;

namespace Roblox.Groups.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.Group> Groups => Set<Models.Group>();
	public DbSet<Models.GroupRole> GroupRoles => Set<Models.GroupRole>();
	public DbSet<Models.GroupMember> GroupMembers => Set<Models.GroupMember>();

	protected override void OnModelCreating(ModelBuilder b)
	{
		// members of a group by role (member lists, counts), groups of a user (profile, nav)
		b.Entity<Models.GroupMember>().HasIndex(x => new { x.GroupId, x.RoleId });
		b.Entity<Models.GroupMember>().HasIndex(x => x.UserId);
	}
	public DbSet<Models.JoinRequest> JoinRequests => Set<Models.JoinRequest>();
	public DbSet<Models.WallPost> WallPosts => Set<Models.WallPost>();
	public DbSet<Models.NameHistory> NameHistory => Set<Models.NameHistory>();
	public DbSet<Models.AuditEntry> AuditLog => Set<Models.AuditEntry>();
	public DbSet<Models.Relationship> Relationships => Set<Models.Relationship>();
	public DbSet<Models.SocialLink> SocialLinks => Set<Models.SocialLink>();
}
