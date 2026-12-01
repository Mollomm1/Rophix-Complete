using Microsoft.EntityFrameworkCore;
using Roblox.Users.Database;
using Roblox.Users.Models.Users;

namespace Roblox.Users.Services;

public class UsersService
{
    private readonly AppDbContext _db;

    public UsersService(AppDbContext db) => _db = db;

    public async Task<CreateUserResponse> CreateUser(long? userId, string username, string? displayName, string? status, long? discordId = null, int? maxDiscordAccounts = null, string? discordUsername = null)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Length > 20 || username.Length < 3)
            return new CreateUserResponse { Status = CreateUserStatus.InvalidUsername };

        if (displayName != null && (displayName.Length > 20 || displayName.Length < 3))
            return new CreateUserResponse { Status = CreateUserStatus.InvalidDisplayName };

        if (status != null && status.Length > 254)
            return new CreateUserResponse { Status = CreateUserStatus.InvalidStatus };

        if (userId > 0 == true && await _db.Users.AnyAsync(x => x.Id == userId.Value))
            return new CreateUserResponse { Status = CreateUserStatus.UserAlreadyExists };

        if (userId < 0 == true)
            return new CreateUserResponse { Status = CreateUserStatus.InvalidUserId };

        if (await _db.Users.AnyAsync(x => x.Username == username))
            return new CreateUserResponse { Status = CreateUserStatus.UsernameAlreadyExists };

        var user = new Database.Models.User
        {
            Username = username,
            DisplayName = displayName,
            Status = status,
            CreatedAt = DateTime.UtcNow,
            DiscordId = discordId ?? null,
            DiscordUsername = discordId is > 0 ? Trim(discordUsername) : null
        };

        try
        {
            if (userId is > 0)
            {
                user.Id = userId.Value;

                await _db.Database.OpenConnectionAsync();

                try
                {
                    await using var transaction = await _db.Database.BeginTransactionAsync();

                    try
                    {
                        await _db.Database.ExecuteSqlRawAsync("SET IDENTITY_INSERT dbo.Users ON");
                        _db.Users.Add(user);
                        await _db.SaveChangesAsync();
                        await _db.Database.ExecuteSqlRawAsync("SET IDENTITY_INSERT dbo.Users OFF");
                        await transaction.CommitAsync();
                    }
                    catch
                    {
                        await _db.Database.ExecuteSqlRawAsync("SET IDENTITY_INSERT dbo.Users OFF");
                        await transaction.RollbackAsync();
                        throw;
                    }
                }
                finally
                {
                    await _db.Database.CloseConnectionAsync();
                }
            }
            else if (discordId is > 0 && maxDiscordAccounts is > 0)
            {
                // count + insert under a key-range lock on DiscordId, so two signups racing
                // with the same Discord account cannot both get under the limit
                await using var transaction = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

                var linked = await _db.Database
                    .SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE DiscordId = {discordId.Value}")
                    .SingleAsync();

                if (linked >= maxDiscordAccounts.Value)
                {
                    await transaction.RollbackAsync();
                    return new CreateUserResponse { Status = CreateUserStatus.DiscordLimitReached };
                }

                _db.Users.Add(user);
                await _db.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            else
            {
                _db.Users.Add(user);
                await _db.SaveChangesAsync();
            }

            return new CreateUserResponse
            {
                Status = CreateUserStatus.Success,
                User = user
            };
        }
        catch
        {
            return new CreateUserResponse
            {
                Status = CreateUserStatus.UnknownError
            };
        }
    }

    public enum LinkDiscordStatus { Success, UserNotFound, AlreadyLinked, DiscordLimitReached }

    private static string? Trim(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : name.Trim().Length > 64 ? name.Trim()[..64] : name.Trim();

    /// <summary>
    /// Links a Discord account to an existing user. The per-Discord count and the update run
    /// under a key-range lock, like signup, so racing links can't go over the limit.
    /// </summary>
    public async Task<LinkDiscordStatus> LinkDiscord(long userId, long discordId, string? discordUsername, int maxDiscordAccounts)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);

        var user = await _db.Users.FirstOrDefaultAsync(x => x.Id == userId);
        if (user == null)
            return LinkDiscordStatus.UserNotFound;

        if (user.DiscordId == discordId)
        {
            user.DiscordUsername = Trim(discordUsername) ?? user.DiscordUsername; // already this one: just refresh the name
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
            return LinkDiscordStatus.Success;
        }

        if (user.DiscordId != null)
            return LinkDiscordStatus.AlreadyLinked;

        var linked = await _db.Database
            .SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE DiscordId = {discordId}")
            .SingleAsync();

        if (linked >= Math.Max(1, maxDiscordAccounts))
            return LinkDiscordStatus.DiscordLimitReached;

        user.DiscordId = discordId;
        user.DiscordUsername = Trim(discordUsername);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return LinkDiscordStatus.Success;
    }

    /// <summary>Keeps the shown Discord username current (called on Discord login).</summary>
    public Task<int> SetDiscordUsername(long discordId, string? discordUsername)
    {
        var name = Trim(discordUsername);
        return name == null
            ? Task.FromResult(0)
            : _db.Users.Where(x => x.DiscordId == discordId).ExecuteUpdateAsync(s => s.SetProperty(x => x.DiscordUsername, name));
    }
}
