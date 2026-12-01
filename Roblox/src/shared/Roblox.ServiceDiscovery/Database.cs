using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Roblox.ServiceDiscovery;

public static class DatabaseStartup
{
	// fresh deploy: creates the database + tables (migrations), existing one: applies only what's new.
	// then auto close off: sql express turns it on for every new database, an idle db then shuts down and the next
	// query pays a cold start (the 600-900ms spikes on single row lookups)
	public static async Task PrepareDatabaseAsync<T>(this WebApplication app) where T : DbContext
	{
		using var scope = app.Services.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<T>();
		var log = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Database");
		for (var attempt = 1; ; attempt++)
		{
			try
			{
				if (app.Configuration.GetValue("Database:Migrate", true)) await db.Database.MigrateAsync();
				break;
			}
			catch (Exception e) when (attempt < 10) // sql still starting after a reboot
			{
				log.LogWarning("database not ready ({Message}), retry {Attempt}/10", e.Message, attempt);
				await Task.Delay(3000);
			}
		}
		try
		{
			await db.Database.ExecuteSqlRawAsync("IF DATABASEPROPERTYEX(DB_NAME(), 'IsAutoClose') = 1 EXEC(N'ALTER DATABASE CURRENT SET AUTO_CLOSE OFF')");
		}
		catch (Exception e) { log.LogWarning("could not turn auto close off: {Message}", e.Message); }
	}
}
