using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Roblox.Economy.Database;

namespace Roblox.Economy;

// who gets robux from a sale: a user or a group
public record Party(long Id, bool IsGroup);

// Every sale pays out through here, the way Roblox splits it:
//   - Roblox keeps 30% of every sale (the marketplace fee)
//   - the seller gets 70%: catalog items and bundles bought on the site or in a game the seller owns, game passes,
//     developer products, paid access, private servers, limited resales
//   - a catalog item or bundle bought inside someone else's game: the seller gets 60% and the game's owner 10%
//     (an Affiliate Sale on their transactions)
// What anyone earns is pending for Hold (1 day) and only then reaches their balance (PendingRelease). Group earnings go
// to group funds the same way, minus the group's recurring payouts, which members get at once (payouts are never pending).
public static class Payouts
{
	public const double Fee = 0.30;
	public const double AffiliateShare = 0.10;
	public static TimeSpan Hold = TimeSpan.FromDays(1); // Economy:PendingHours (Program.cs)

	public static long SellerCut(long price, bool affiliate) => (long)Math.Floor(price * (affiliate ? 1 - Fee - AffiliateShare : 1 - Fee));
	public static long AffiliateCut(long price) => (long)Math.Floor(price * AffiliateShare);

	// affiliate: the owner of the game the item was bought in (null when bought on the site); nothing extra when it's the seller
	public static async Task PayAsync(AppDbContext db, long buyerId, Party seller, Party? affiliate, long price,
		long? itemId, string? itemName, string? itemType, DateTime now)
	{
		if (price <= 0) return;
		var split = affiliate != null && affiliate != seller;
		await EarnAsync(db, seller, buyerId, SellerCut(price, split), "Sale", itemId, itemName, itemType, now);
		if (split) await EarnAsync(db, affiliate!, buyerId, AffiliateCut(price), "AffiliateSale", itemId, itemName, itemType, now);
	}

	private static async Task EarnAsync(AppDbContext db, Party to, long buyerId, long amount, string kind,
		long? itemId, string? itemName, string? itemType, DateTime now)
	{
		if (amount <= 0) return;
		if (!to.IsGroup)
		{
			if (to.Id == buyerId) return; // buying your own item pays you nothing back
			db.Transactions.Add(new Database.Models.EconomyTransaction
			{
				UserId = to.Id, Created = now, IsPending = true, Type = kind, Amount = amount, CurrencyType = "Robux",
				AgentType = "User", AgentId = buyerId, ItemId = itemId, ItemName = itemName, ItemType = itemType
			});
			return;
		}
		db.GroupTransactions.Add(new Database.Models.GroupTransaction
		{
			GroupId = to.Id, Created = now, IsPending = true, Type = kind, Amount = amount, AgentType = "User", AgentId = buyerId,
			ItemId = itemId, ItemName = itemName, ItemType = itemType
		});
		// recurring payouts: each recipient's % of this revenue, no tax, paid to them at once; the group's ledger keeps the
		// share as pending next to the sale, so the release hands the group only what's left
		var left = amount;
		foreach (var r in await db.GroupRecurringPayouts.AsNoTracking().Where(x => x.GroupId == to.Id).OrderBy(x => x.Id).ToListAsync())
		{
			var share = (long)Math.Floor(amount * r.Percentage / 100.0);
			if (share <= 0 || share > left) continue;
			left -= share;
			db.GroupTransactions.Add(new Database.Models.GroupTransaction
			{
				GroupId = to.Id, Created = now, IsPending = true, Type = "RecurringPayout", Amount = -share, AgentType = "User", AgentId = r.UserId
			});
			await GroupFunds.CreditUserAsync(db, r.UserId, share);
			db.Transactions.Add(new Database.Models.EconomyTransaction
			{
				UserId = r.UserId, Created = now, Type = "GroupPayout", Amount = share, CurrencyType = "Robux",
				AgentType = "Group", AgentId = to.Id
			});
		}
	}

	// Credits everything pending since before the cutoff, in one transaction: each row is flipped once (whichever economy
	// instance gets it) and its amount added to the balance in the same commit. A group's recurring payout rows carry
	// the sale's timestamp, so the sale and its payouts are released together.
	private const string ReleaseSql = """
		SET XACT_ABORT ON;
		BEGIN TRAN;
		DECLARE @u TABLE (UserId bigint, Amount bigint);
		UPDATE Transactions SET IsPending = 0 OUTPUT inserted.UserId, inserted.Amount INTO @u WHERE IsPending = 1 AND Created < @cutoff;
		MERGE Balances WITH (HOLDLOCK) AS t
		USING (SELECT UserId, SUM(Amount) AS Amount FROM @u GROUP BY UserId) AS s ON t.UserId = s.UserId
		WHEN MATCHED THEN UPDATE SET Robux = t.Robux + s.Amount
		WHEN NOT MATCHED THEN INSERT (UserId, Robux) VALUES (s.UserId, s.Amount);
		DECLARE @g TABLE (GroupId bigint, Amount bigint);
		UPDATE GroupTransactions SET IsPending = 0 OUTPUT inserted.GroupId, inserted.Amount INTO @g WHERE IsPending = 1 AND Created < @cutoff;
		MERGE GroupBalances WITH (HOLDLOCK) AS t
		USING (SELECT GroupId, SUM(Amount) AS Amount FROM @g GROUP BY GroupId) AS s ON t.GroupId = s.GroupId
		WHEN MATCHED THEN UPDATE SET Robux = t.Robux + s.Amount
		WHEN NOT MATCHED THEN INSERT (GroupId, Robux) VALUES (s.GroupId, s.Amount);
		COMMIT;
		SELECT CAST((SELECT COUNT(*) FROM @u) AS bigint) AS Value UNION ALL SELECT CAST((SELECT COUNT(*) FROM @g) AS bigint);
		""";

	public static async Task<(long users, long groups)> ReleaseAsync(AppDbContext db, DateTime cutoff)
	{
		var counts = await db.Database.SqlQueryRaw<long>(ReleaseSql, new SqlParameter("@cutoff", cutoff)).ToListAsync();
		return (counts.ElementAtOrDefault(0), counts.ElementAtOrDefault(1));
	}

	// the release looks only at pending rows: keep that cheap however long the ledgers get
	public const string IndexesSql = """
		IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Transactions_Pending')
			CREATE INDEX IX_Transactions_Pending ON Transactions (Created) INCLUDE (UserId, Amount) WHERE IsPending = 1;
		IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_GroupTransactions_Pending')
			CREATE INDEX IX_GroupTransactions_Pending ON GroupTransactions (Created) INCLUDE (GroupId, Amount) WHERE IsPending = 1;
		""";
}

// releases pending robux once a minute (every economy instance runs it; the release is safe to run side by side)
public class PendingRelease : BackgroundService
{
	private readonly IServiceScopeFactory _scopes;
	private readonly ILogger<PendingRelease> _log;

	public PendingRelease(IServiceScopeFactory scopes, ILogger<PendingRelease> log)
	{
		_scopes = scopes;
		_log = log;
	}

	protected override async Task ExecuteAsync(CancellationToken stop)
	{
		var indexed = false;
		while (!stop.IsCancellationRequested)
		{
			try
			{
				using var scope = _scopes.CreateScope();
				var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
				if (!indexed) { await db.Database.ExecuteSqlRawAsync(Payouts.IndexesSql, stop); indexed = true; }
				var (users, groups) = await Payouts.ReleaseAsync(db, DateTime.UtcNow - Payouts.Hold);
				if (users + groups > 0) _log.LogInformation("released pending robux: {Users} user rows, {Groups} group rows", users, groups);
			}
			catch (Exception e) when (!stop.IsCancellationRequested)
			{
				_log.LogWarning(e, "pending release failed, trying again in a minute");
			}
			try { await Task.Delay(TimeSpan.FromMinutes(1), stop); } catch (TaskCanceledException) { }
		}
	}
}
