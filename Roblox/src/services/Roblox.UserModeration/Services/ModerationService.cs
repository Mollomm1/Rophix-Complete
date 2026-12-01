using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Roblox.UserModeration.Database;
using Roblox.UserModeration.Database.Models;

namespace Roblox.UserModeration.Services;

public record PunishmentType(string Name, string Description, int Days, bool Ban, bool Delete);

public static class PunishmentTypes
{
	// same set the 2021 moderation tools had
	public static readonly PunishmentType[] All =
	{
		new("Reminder", "Reminder", 0, false, false),
		new("Warning", "Warn", 0, false, false),
		new("Ban1Day", "Ban 1 Day", 1, true, false),
		new("Ban3Days", "Ban 3 Days", 3, true, false),
		new("Ban7Days", "Ban 7 Days", 7, true, false),
		new("Ban14Days", "Ban 14 Days", 14, true, false),
		new("Delete", "Delete", 0, false, true)
	};

	public static PunishmentType? Get(string? name) => All.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
}

public class ModerationService
{

	private readonly AppDbContext _db;
	private readonly IDistributedCache _cache;

	public ModerationService(AppDbContext db, IDistributedCache cache)
	{
		_db = db;
		_cache = cache;
	}

	// auth reads this on every session check
	public static string FlagKey(long userId) => "moderated:" + userId;
	// users 404s these
	public static string DeletedKey(long userId) => "deleted:" + userId;

	public static bool IsDelete(Punishment p) => PunishmentTypes.Get(p.Type)?.Delete == true;

	public static bool IsActive(Punishment p) => p.ReactivatedAt == null && p.PardonedAt == null;

	// can the user clear it themselves right now
	public static bool CanReactivate(Punishment p)
	{
		var t = PunishmentTypes.Get(p.Type);
		if (t == null || t.Delete) return false;
		return !t.Ban || (p.EndDate != null && p.EndDate <= DateTime.UtcNow);
	}

	public Task<List<Punishment>> ActiveAsync(long userId) =>
		_db.Punishments.Where(x => x.UserId == userId && x.ReactivatedAt == null && x.PardonedAt == null)
			.OrderByDescending(x => x.Created).ToListAsync();

	// what the not-approved page shows: deletes beat running bans beat the newest
	public static Punishment? Governing(List<Punishment> active) =>
		active.FirstOrDefault(p => PunishmentTypes.Get(p.Type)?.Delete == true)
		?? active.Where(p => !CanReactivate(p)).OrderByDescending(p => p.EndDate).FirstOrDefault()
		?? active.FirstOrDefault();

	public async Task SyncFlagAsync(long userId)
	{
		var active = await ActiveAsync(userId);
		if (active.Count > 0) await _cache.SetStringAsync(FlagKey(userId), "1");
		else await _cache.RemoveAsync(FlagKey(userId));
		if (active.Any(IsDelete)) await _cache.SetStringAsync(DeletedKey(userId), "1");
		else await _cache.RemoveAsync(DeletedKey(userId));
	}

	// redis can be flushed, put the flags back on boot
	public async Task SyncAllAsync()
	{
		var ids = await _db.Punishments.Where(x => x.ReactivatedAt == null && x.PardonedAt == null)
			.Select(x => x.UserId).Distinct().ToListAsync();
		foreach (var id in ids) await SyncFlagAsync(id);
	}

}
