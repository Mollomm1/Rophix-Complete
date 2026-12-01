using Microsoft.EntityFrameworkCore;
using Roblox.ServiceDiscovery;
using Roblox.UserModeration.Database;

namespace Roblox.UserModeration.Services;

// deleted accounts keep their data for the hold period, then everything but the registry record goes
public class PurgeWorker : BackgroundService
{

	// services with per-user data. friends + messages stay, those are other people's relations too
	public static readonly string[] Services =
	{
		"users", "accountinformation", "avatar", "inventory", "assetdelivery", "economy", "catalog",
		"badges", "groups", "followings", "premiumfeatures", "thumbnails", "notifications"
	};

	private readonly IServiceScopeFactory _scopes;
	private readonly IHttpClientFactory _http;
	private readonly ILogger<PurgeWorker> _log;
	private readonly string _key;
	private readonly TimeSpan _hold;

	public PurgeWorker(IServiceScopeFactory scopes, IHttpClientFactory http, IConfiguration config, ILogger<PurgeWorker> log)
	{
		_scopes = scopes;
		_http = http;
		_log = log;
		_key = config["Internal:AccessKey"] ?? "";
		_hold = TimeSpan.FromDays(config.GetValue("Purge:HoldDays", 21.0));
	}

	public DateTime PurgeAfter(DateTime created) => created + _hold;

	protected override async Task ExecuteAsync(CancellationToken stop)
	{
		await Task.Delay(TimeSpan.FromSeconds(30), stop); // let consul fill up first
		while (!stop.IsCancellationRequested)
		{
			try { await RunOnceAsync(stop); }
			catch (Exception e) when (!stop.IsCancellationRequested) { _log.LogWarning(e, "purge pass failed"); }
			await Task.Delay(TimeSpan.FromHours(1), stop);
		}
	}

	public async Task RunOnceAsync(CancellationToken stop)
	{
		using var scope = _scopes.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
		var resolver = scope.ServiceProvider.GetRequiredService<IServiceResolver>();
		var cutoff = DateTime.UtcNow - _hold;
		var due = await db.Punishments.Where(x => x.Type == "Delete" && x.PardonedAt == null && x.PurgedAt == null && x.Created <= cutoff)
			.ToListAsync(stop);
		foreach (var p in due)
		{
			if (await PurgeUserAsync(resolver, p.UserId, stop))
			{
				p.PurgedAt = DateTime.UtcNow;
				await db.SaveChangesAsync(stop);
				_log.LogInformation("purged user {User} for punishment {Id}", p.UserId, p.Id);
			}
		}
	}

	// all or nothing per pass, a failed service gets retried next hour
	private async Task<bool> PurgeUserAsync(IServiceResolver resolver, long userId, CancellationToken stop)
	{
		var ok = true;
		foreach (var name in Services)
		{
			try
			{
				var svc = await resolver.GetServiceAsync(name);
				var ep = svc.PickEndpoint();
				using var client = _http.CreateClient();
				client.Timeout = TimeSpan.FromSeconds(60);
				client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
				using var res = await client.PostAsync("http://" + ep.Host + ":" + ep.Port + "/i1/users/" + userId + "/purge", null, stop);
				if (!res.IsSuccessStatusCode) { ok = false; _log.LogWarning("purge {User} on {Svc} got {Status}", userId, name, (int)res.StatusCode); }
			}
			catch (Exception e) when (!stop.IsCancellationRequested)
			{
				ok = false;
				_log.LogWarning(e, "purge {User} on {Svc} failed", userId, name);
			}
		}
		return ok;
	}

}
