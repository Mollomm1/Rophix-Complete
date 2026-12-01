using Microsoft.EntityFrameworkCore;
using Roblox.Economy.Database;

namespace Roblox.Economy;

// Roblox Premium bought at checkout (Subscriptions): the monthly Robux come at purchase and at every renewal, the renewal is
// paid from Roblox Credit. Credit short at renewal -> Lapsed, renewal turned off -> Ended at the end of the month; either way
// premiumfeatures is told, and told again until it answers (MembershipOn).
public static class Premium
{
	// the stipend at purchase / renewal (transactions page: Premium Stipends)
	public static void Stipend(AppDbContext db, long userId, long robux, string name, DateTime now)
	{
		db.Transactions.Add(new Database.Models.EconomyTransaction
		{
			UserId = userId, Created = now, Type = "PremiumStipend", Amount = robux, CurrencyType = "Robux",
			AgentType = "User", AgentId = 1, AgentName = "Roblox", ItemName = name
		});
	}

	// one renewal pass: every subscription due now. Each one is claimed by moving its date in one statement, so two
	// economy copies running this at once never renew the same month twice
	public static async Task<int> RenewDueAsync(AppDbContext db, DateTime now, ILogger log)
	{
		// stripe bills its own; a renewal it never confirmed (invoice.paid) lapses two days late
		await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Subscriptions SET Status = 'Lapsed' WHERE Status = 'Active' AND StripeSubscriptionId IS NOT NULL AND RenewsOn < {now.AddDays(-2)}");
		var due = await db.Subscriptions.AsNoTracking().Where(x => x.Status == "Active" && x.StripeSubscriptionId == null && x.RenewsOn <= now).Select(x => x.UserId).Take(200).ToListAsync();
		var done = 0;
		foreach (var userId in due)
		{
			await using var tx = await db.Database.BeginTransactionAsync();
			var sub = await db.Subscriptions.FromSqlInterpolated($"SELECT * FROM Subscriptions WITH (UPDLOCK, ROWLOCK) WHERE UserId = {userId}").FirstOrDefaultAsync();
			if (sub == null || sub.Status != "Active" || sub.RenewsOn > now) { await tx.RollbackAsync(); continue; }
			if (!sub.AutoRenew)
			{
				sub.Status = "Ended";
			}
			else if (await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Credits SET Cents = Cents - {sub.PriceCents} WHERE UserId = {userId} AND Cents >= {sub.PriceCents}") == 1)
			{
				var order = new Database.Models.Order
				{
					UserId = userId, Created = now, ProductId = sub.ProductId, ProductName = sub.Name, PriceCents = sub.PriceCents, Robux = sub.Robux,
					PaymentMethod = "RobloxCredit", Kind = "PremiumRenewal"
				};
				db.Orders.Add(order);
				await db.SaveChangesAsync();
				db.CreditTransactions.Add(new Database.Models.CreditTransaction { UserId = userId, Created = now, Type = "Purchase", Cents = -sub.PriceCents, Description = sub.Name + " (renewal)", OrderId = order.Id });
				await GroupFunds.CreditUserAsync(db, userId, sub.Robux);
				Stipend(db, userId, sub.Robux, sub.Name, now);
				sub.RenewsOn = sub.RenewsOn.AddMonths(1);
				if (sub.RenewsOn <= now) sub.RenewsOn = now.AddMonths(1); // (a long outage: one renewal, not one per missed month)
			}
			else
			{
				sub.Status = "Lapsed";
			}
			await db.SaveChangesAsync();
			await tx.CommitAsync();
			log.LogInformation("premium {UserId}: {Status}{Next}", userId, sub.Status, sub.Status == "Active" ? ", renewed to " + sub.RenewsOn.ToString("u") : "");
			done++;
		}
		return done;
	}

	// premiumfeatures follows the subscriptions: Active = on, anything else = off (admin-granted Premium has no row here, it isn't touched)
	public static async Task SyncMembershipsAsync(AppDbContext db, ServiceCalls calls)
	{
		var stale = await db.Subscriptions.Where(x => (x.Status == "Active") != x.MembershipOn).Take(200).ToListAsync();
		foreach (var s in stale)
		{
			var on = s.Status == "Active";
			if (await calls.SetPremiumAsync(s.UserId, on)) s.MembershipOn = on;
		}
		if (stale.Count > 0) await db.SaveChangesAsync();
	}
}

// renewals and membership sync, every 5 minutes on every economy copy
public class SubscriptionRenewals : BackgroundService
{
	private readonly IServiceScopeFactory _scopes;
	private readonly ILogger<SubscriptionRenewals> _log;

	public SubscriptionRenewals(IServiceScopeFactory scopes, ILogger<SubscriptionRenewals> log)
	{
		_scopes = scopes;
		_log = log;
	}

	protected override async Task ExecuteAsync(CancellationToken stop)
	{
		try { await Task.Delay(TimeSpan.FromSeconds(30), stop); } catch (TaskCanceledException) { return; } // (let the migration finish)
		while (!stop.IsCancellationRequested)
		{
			try
			{
				using var scope = _scopes.CreateScope();
				var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
				await Premium.RenewDueAsync(db, DateTime.UtcNow, _log);
				await Premium.SyncMembershipsAsync(db, scope.ServiceProvider.GetRequiredService<ServiceCalls>());
			}
			catch (Exception e) when (!stop.IsCancellationRequested)
			{
				_log.LogWarning(e, "premium renewals failed, trying again in 5 minutes");
			}
			try { await Task.Delay(TimeSpan.FromMinutes(5), stop); } catch (TaskCanceledException) { }
		}
	}
}
