using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Database.Models;

namespace Roblox.Authentication.Database;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<UserCredentials> Credentials => Set<UserCredentials>();
    public DbSet<SavedState> SavedStates => Set<SavedState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // one password per account: login, reset and change all read the first row, so a second one would never be the one checked
        modelBuilder.Entity<UserCredentials>().HasIndex(x => x.UserId).IsUnique();
    }
}