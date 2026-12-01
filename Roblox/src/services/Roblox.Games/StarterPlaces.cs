using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Games.Database;
using Roblox.ServiceDiscovery;

namespace Roblox.Games;

/// <summary>
/// Every account gets its own place like 2016-2021 roblox: "&lt;Username&gt;'s Place", a private copy of the Starting Place
/// template (showing the default art, DefaultArt). Runs a few minutes after start and then every few minutes for new sign-ups,
/// one account at a time. Who already got one is kept as a StudioData row (UserId, "rophix.starterplace" = universe id),
/// so a renamed or deleted starter place isn't made again.
/// </summary>
public class StarterPlaces : BackgroundService
{
	public const string Marker = "rophix.starterplace";
	// what roblox put on every account's own place
	public const string Description = "This is your very first Roblox creation. Check it out, then make it your own with Roblox Studio!";

	private readonly IServiceScopeFactory _scopes;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly ILogger<StarterPlaces> _log;
	private readonly string _key;

	public StarterPlaces(IServiceScopeFactory scopes, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, ILogger<StarterPlaces> log)
	{
		_scopes = scopes;
		_resolver = resolver;
		_http = http;
		_log = log;
		_key = config["Internal:AccessKey"] ?? "";
	}

	// every account (id, username), from users' admin paging
	private async Task<List<(long id, string name)>?> UsersAsync(CancellationToken ct)
	{
		var all = new List<(long, string)>();
		try
		{
			var svc = await _resolver.GetServiceAsync("users");
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(30);
			for (var page = 1; page < 10_000; page++)
			{
				using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + "/i1/users?page=" + page + "&pageSize=200");
				req.Headers.Add("X-Internal-Key", _key);
				using var res = await client.SendAsync(req, ct);
				if (!res.IsSuccessStatusCode) return null;
				using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
				var rows = doc.RootElement.GetProperty("data");
				foreach (var r in rows.EnumerateArray()) all.Add((r.GetProperty("id").GetInt64(), r.GetProperty("name").GetString() ?? ""));
				if (rows.GetArrayLength() < 200) break;
			}
			return all;
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
		catch { return null; }
	}

	protected override async Task ExecuteAsync(CancellationToken ct)
	{
		await Task.Delay(TimeSpan.FromMinutes(3), ct); // after TemplateWarmup has the Starting Place in
		while (!ct.IsCancellationRequested)
		{
			try { await GiveAsync(ct); }
			catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
			catch (Exception e) { _log.LogWarning(e, "starter places pass failed"); }
			await Task.Delay(TimeSpan.FromMinutes(5), ct);
		}
	}

	// takes the marker row for a user; false when another instance (or an earlier run) has it
	private static async Task<bool> ClaimAsync(AppDbContext db, long userId, string key)
	{
		db.StudioData.Add(new Database.Models.StudioData { UserId = userId, ClientKey = key, Value = "", Updated = DateTime.UtcNow });
		try { await db.SaveChangesAsync(); return true; }
		catch (DbUpdateException) { return false; } // unique (UserId, ClientKey)
	}

	private async Task GiveAsync(CancellationToken ct)
	{
		var users = await UsersAsync(ct);
		if (users == null) { _log.LogInformation("starter places: users service unavailable, next pass in 5 minutes"); return; }
		HashSet<long> done;
		using (var scope = _scopes.CreateScope())
			done = (await scope.ServiceProvider.GetRequiredService<AppDbContext>().StudioData.AsNoTracking()
				.Where(x => x.ClientKey == Marker).Select(x => x.UserId).ToListAsync(ct)).ToHashSet();
		var todo = users.Where(u => u.id > 0 && !done.Contains(u.id)).OrderBy(u => u.id).ToList();
		if (todo.Count == 0) return;
		byte[]? place = null;
		var made = 0;
		foreach (var (id, name) in todo)
		{
			ct.ThrowIfCancellationRequested();
			using var scope = _scopes.CreateScope();
			var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
			var factory = scope.ServiceProvider.GetRequiredService<GameFactory>();
			place ??= await factory.TemplatePlaceAsync(GameTemplates.StarterPlaceId);
			if (place == null) { _log.LogWarning("starter places: the Starting Place template is not available, next pass in 5 minutes"); return; }
			if (!await ClaimAsync(db, id, Marker)) continue;
			var title = (name.Length > 0 ? name : "Player" + id) + "'s Place";
			// many at once: no place render per copy, they show the default art
			var u = await factory.NewGameAsync(title, Description, "User", id, place, GameTemplates.Starter, prerender: false);
			var row = await db.StudioData.FirstAsync(x => x.UserId == id && x.ClientKey == Marker, ct);
			if (u == null)
			{
				db.StudioData.Remove(row); // next pass tries again
				await db.SaveChangesAsync(ct);
				_log.LogWarning("starter place for user {Id} could not be stored, next pass tries again", id);
				return;
			}
			row.Value = u.Id.ToString();
			row.Updated = DateTime.UtcNow;
			await db.SaveChangesAsync(ct);
			made++;
		}
		_log.LogInformation("starter places: made {Count} ({Left} accounts had one already)", made, users.Count - todo.Count);
	}
}
