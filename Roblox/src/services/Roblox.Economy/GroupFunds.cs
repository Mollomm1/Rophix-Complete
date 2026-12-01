using Microsoft.EntityFrameworkCore;
using Roblox.Economy.Database;

namespace Roblox.Economy;

// balance changes as single SQL statements, so two requests at once can never both spend the same robux
// (no read, add in memory, save). transaction rows still go through the context; callers save them
// group funds: sales of group made items land here (after a day pending, Payouts.cs), recurring payouts take their % off each sale
public static class GroupFunds
{
	// user balance += amount (creates the row)
	public static Task CreditUserAsync(AppDbContext db, long userId, long amount) => db.Database.ExecuteSqlInterpolatedAsync($"""
		MERGE Balances WITH (HOLDLOCK) AS t USING (SELECT {userId} AS UserId) AS s ON t.UserId = s.UserId
		WHEN MATCHED THEN UPDATE SET Robux = t.Robux + {amount}
		WHEN NOT MATCHED THEN INSERT (UserId, Robux) VALUES ({userId}, {amount});
		""");

	// user balance -= amount only if they have it
	public static async Task<bool> DebitUserAsync(AppDbContext db, long userId, long amount) =>
		amount >= 0 && await db.Database.ExecuteSqlInterpolatedAsync(
			$"UPDATE Balances SET Robux = Robux - {amount} WHERE UserId = {userId} AND Robux >= {amount}") == 1;

	public static Task CreditGroupAsync(AppDbContext db, long groupId, long amount) => db.Database.ExecuteSqlInterpolatedAsync($"""
		MERGE GroupBalances WITH (HOLDLOCK) AS t USING (SELECT {groupId} AS GroupId) AS s ON t.GroupId = s.GroupId
		WHEN MATCHED THEN UPDATE SET Robux = t.Robux + {amount}
		WHEN NOT MATCHED THEN INSERT (GroupId, Robux) VALUES ({groupId}, {amount});
		""");

	public static async Task<bool> DebitGroupAsync(AppDbContext db, long groupId, long amount) =>
		amount >= 0 && await db.Database.ExecuteSqlInterpolatedAsync(
			$"UPDATE GroupBalances SET Robux = Robux - {amount} WHERE GroupId = {groupId} AND Robux >= {amount}") == 1;

	public static async Task<long> UserRobuxAsync(AppDbContext db, long userId) =>
		await db.Balances.AsNoTracking().Where(x => x.UserId == userId).Select(x => (long?)x.Robux).FirstOrDefaultAsync() ?? 0;

	public static async Task<long> GroupRobuxAsync(AppDbContext db, long groupId) =>
		await db.GroupBalances.AsNoTracking().Where(x => x.GroupId == groupId).Select(x => (long?)x.Robux).FirstOrDefaultAsync() ?? 0;

	// inside a transaction: reads the balance and holds it until commit (percentage payouts need the amount first)
	public static async Task<long> LockGroupAsync(AppDbContext db, long groupId) =>
		await db.Database.SqlQuery<long>($"SELECT Robux AS Value FROM GroupBalances WITH (UPDLOCK, HOLDLOCK) WHERE GroupId = {groupId}").FirstOrDefaultAsync();

	// 2021 group payouts show on the member's transactions as Group Payouts from the group
	public static void PayoutRow(AppDbContext db, long groupId, long userId, long amount, string groupType, DateTime now)
	{
		db.GroupTransactions.Add(new Database.Models.GroupTransaction
		{
			GroupId = groupId, Created = now, Type = groupType, Amount = -amount, AgentType = "User", AgentId = userId
		});
		db.Transactions.Add(new Database.Models.EconomyTransaction
		{
			UserId = userId, Created = now, Type = "GroupPayout", Amount = amount, CurrencyType = "Robux", AgentType = "Group", AgentId = groupId
		});
	}

	// (group sale revenue and its recurring payouts: Payouts.cs, pending a day before they land)
}
