using Microsoft.EntityFrameworkCore;

namespace Roblox.Avatar.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.UserAvatar> Avatars => Set<Models.UserAvatar>();
	public DbSet<Models.WornAsset> WornAssets => Set<Models.WornAsset>();
	public DbSet<Models.Outfit> Outfits => Set<Models.Outfit>();
	public DbSet<Models.OutfitAsset> OutfitAssets => Set<Models.OutfitAsset>();
	public DbSet<Models.RecentItem> RecentItems => Set<Models.RecentItem>();
	public DbSet<Models.UserEmote> Emotes => Set<Models.UserEmote>();
}
