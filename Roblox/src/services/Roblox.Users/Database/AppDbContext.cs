using Microsoft.EntityFrameworkCore;
using Roblox.Users.Database.Models;
using Roblox.Users.Database.Models.Audit;
using Roblox.Users.Database.Models.Usernames;

namespace Roblox.Users.Database;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users { get; set; }

    public DbSet<DisplayNameChange> DisplayNameChanges { get; set; }
    public DbSet<StatusChange> StatusChanges { get; set; }
    public DbSet<UsernameChange> UsernameChanges { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.HasIndex(x => x.Username);

            entity.HasIndex(x => x.DisplayName);

            entity.HasIndex(x => x.DiscordId); // discord login + per-discord account limit

            entity.Property(x => x.DiscordUsername)
                .HasMaxLength(64);

            entity.Property(x => x.Username)
                .HasMaxLength(50)
                .IsRequired();

            entity.Property(x => x.DisplayName)
                .HasMaxLength(20);

            entity.Property(x => x.Status)
                .HasMaxLength(255);
        });

        modelBuilder.Entity<DisplayNameChange>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.HasIndex(x => new
            {
                x.UserId,
                x.ChangedAt
            });

            entity.Property(x => x.DisplayName)
                .HasMaxLength(20)
                .IsRequired();

            entity.Property(x => x.Cause)
                .IsRequired();
        });

        modelBuilder.Entity<StatusChange>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.HasIndex(x => new
            {
                x.UserId,
                x.ChangedAt
            });

            entity.Property(x => x.Status)
                .HasMaxLength(255)
                .IsRequired();

            entity.Property(x => x.Cause)
                .IsRequired();
        });

        modelBuilder.Entity<UsernameChange>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.HasIndex(x => new
            {
                x.UserId,
                x.ChangedAt
            });

            entity.Property(x => x.Username)
                .HasMaxLength(50)
                .IsRequired();

            entity.Property(x => x.Cause)
                .IsRequired();
        });
    }
}