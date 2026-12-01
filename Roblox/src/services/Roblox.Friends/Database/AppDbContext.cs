using Microsoft.EntityFrameworkCore;

namespace Roblox.Friends.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.Friendship> Friendships => Set<Models.Friendship>();
	public DbSet<Models.FriendRequest> FriendRequests => Set<Models.FriendRequest>();
	public DbSet<Models.Follow> Follows => Set<Models.Follow>();
}
