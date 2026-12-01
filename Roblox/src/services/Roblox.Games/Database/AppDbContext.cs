using Microsoft.EntityFrameworkCore;

namespace Roblox.Games.Database;

public class AppDbContext : DbContext
{
	public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
	{
	}

	public DbSet<Models.Universe> Universes => Set<Models.Universe>();
	public DbSet<Models.Place> Places => Set<Models.Place>();
	public DbSet<Models.GameVote> Votes => Set<Models.GameVote>();
	public DbSet<Models.GameFavorite> Favorites => Set<Models.GameFavorite>();
	public DbSet<Models.GameFollow> Follows => Set<Models.GameFollow>();
	public DbSet<Models.GamePlay> Plays => Set<Models.GamePlay>();
	public DbSet<Models.GamePass> GamePasses => Set<Models.GamePass>();
	public DbSet<Models.DeveloperProduct> DeveloperProducts => Set<Models.DeveloperProduct>();
	public DbSet<Models.GamePassOwnership> PassOwners => Set<Models.GamePassOwnership>();
	public DbSet<Models.Product> Products => Set<Models.Product>();
	public DbSet<Models.ProductReceipt> Receipts => Set<Models.ProductReceipt>();
	public DbSet<Models.GameAccessOwner> AccessOwners => Set<Models.GameAccessOwner>();
	public DbSet<Models.PrivateServer> PrivateServers => Set<Models.PrivateServer>();
	public DbSet<Models.PrivateServerMember> PrivateServerMembers => Set<Models.PrivateServerMember>();
	public DbSet<Models.GameMedia> Media => Set<Models.GameMedia>();
	public DbSet<Models.GameServer> Servers => Set<Models.GameServer>();
	public DbSet<Models.DataStoreEntry> DataStore => Set<Models.DataStoreEntry>();
	public DbSet<Models.PlayerBlob> PlayerBlobs => Set<Models.PlayerBlob>();
	public DbSet<Models.UniverseEditor> Editors => Set<Models.UniverseEditor>();
	public DbSet<Models.StudioData> StudioData => Set<Models.StudioData>();
	public DbSet<Models.LocalizationEntry> LocalizationEntries => Set<Models.LocalizationEntry>();
	public DbSet<Models.UserAd> UserAds => Set<Models.UserAd>();
	public DbSet<Models.SponsoredGame> SponsoredGames => Set<Models.SponsoredGame>();
	public DbSet<Models.PlayerPoints> Points => Set<Models.PlayerPoints>();

	protected override void OnModelCreating(ModelBuilder b)
	{
		// place ids are asset ids, assigned by assetdelivery
		b.Entity<Models.Place>().Property(x => x.Id).ValueGeneratedNever();
		b.Entity<Models.GameVote>().HasIndex(x => new { x.UniverseId, x.UserId }).IsUnique();
		b.Entity<Models.GameFavorite>().HasIndex(x => new { x.UniverseId, x.UserId }).IsUnique();
		b.Entity<Models.GameFollow>().HasIndex(x => new { x.UniverseId, x.UserId }).IsUnique();
		b.Entity<Models.GamePlay>().HasIndex(x => new { x.UserId, x.Created });
		b.Entity<Models.UserAd>().HasIndex(x => new { x.Size, x.RunEnd });
		b.Entity<Models.SponsoredGame>().HasIndex(x => x.RunEnd);
		b.Entity<Models.PlayerPoints>().HasIndex(x => new { x.UniverseId, x.UserId }).IsUnique();
		b.Entity<Models.PlayerPoints>().HasIndex(x => x.UserId);
		b.Entity<Models.GamePlay>().HasIndex(x => new { x.UniverseId, x.Created });
		// 2021-ish counters: pass ids in the tens of millions, product ids past a billion
		b.Entity<Models.GamePass>().ToTable("Passes");
		b.Entity<Models.GamePass>().Property(x => x.Id).UseIdentityColumn(16_000_000, 1);
		b.Entity<Models.GamePass>().HasIndex(x => x.UniverseId);
		b.Entity<Models.GamePass>().HasIndex(x => x.ProductId).IsUnique();
		b.Entity<Models.GamePassOwnership>().HasIndex(x => new { x.GamePassId, x.UserId }).IsUnique();
		b.Entity<Models.GamePassOwnership>().HasIndex(x => x.UserId);
		b.Entity<Models.Product>().Property(x => x.Id).UseIdentityColumn(1_150_000_000, 1);
		b.Entity<Models.ProductReceipt>().HasIndex(x => x.Receipt).IsUnique();
		b.Entity<Models.GameAccessOwner>().HasIndex(x => new { x.UniverseId, x.UserId }).IsUnique();
		b.Entity<Models.PrivateServer>().HasIndex(x => new { x.UniverseId, x.OwnerId });
		b.Entity<Models.PrivateServer>().HasIndex(x => x.JoinCode).IsUnique();
		b.Entity<Models.PrivateServerMember>().HasIndex(x => new { x.ServerId, x.UserId }).IsUnique();
		b.Entity<Models.PrivateServerMember>().HasIndex(x => x.UserId);
		b.Entity<Models.ProductReceipt>().HasIndex(x => new { x.UserId, x.RequestId });
		b.Entity<Models.ProductReceipt>().HasIndex(x => new { x.UserId, x.UniverseId, x.Completed });
		b.Entity<Models.DeveloperProduct>().HasIndex(x => new { x.UniverseId, x.Name }).IsUnique();
		b.Entity<Models.DeveloperProduct>().HasIndex(x => x.ProductId).IsUnique();
		b.Entity<Models.GameMedia>().HasIndex(x => new { x.UniverseId, x.SortOrder });
		b.Entity<Models.GameServer>().Property(x => x.Id).ValueGeneratedNever();
		b.Entity<Models.GameServer>().HasIndex(x => new { x.PlaceId, x.Status });
		b.Entity<Models.GameServer>().HasIndex(x => x.UniverseId);
		b.Entity<Models.UniverseEditor>().HasIndex(x => new { x.UniverseId, x.UserId }).IsUnique();
		b.Entity<Models.UniverseEditor>().HasIndex(x => x.UserId);
		b.Entity<Models.StudioData>().HasIndex(x => new { x.UserId, x.ClientKey }).IsUnique();
		b.Entity<Models.LocalizationEntry>().Property(x => x.Hash).HasMaxLength(40);
		b.Entity<Models.LocalizationEntry>().HasIndex(x => new { x.UniverseId, x.Hash }).IsUnique();
		b.Entity<Models.Universe>().HasIndex(x => x.LocalizationTableId);
		b.Entity<Models.DataStoreEntry>().ToTable("DataStoreEntries");
		b.Entity<Models.DataStoreEntry>().Property(x => x.Type).HasMaxLength(16);
		b.Entity<Models.DataStoreEntry>().Property(x => x.Name).HasMaxLength(100);
		b.Entity<Models.DataStoreEntry>().Property(x => x.Scope).HasMaxLength(100);
		b.Entity<Models.DataStoreEntry>().Property(x => x.Target).HasMaxLength(100);
		b.Entity<Models.DataStoreEntry>().HasIndex(x => new { x.UniverseId, x.Type, x.Name, x.Scope, x.Target }).IsUnique();
		b.Entity<Models.DataStoreEntry>().HasIndex(x => new { x.UniverseId, x.Type, x.Name, x.Scope, x.Number }); // ordered stores
		b.Entity<Models.PlayerBlob>().HasIndex(x => new { x.UniverseId, x.UserId }).IsUnique();
	}
}
