using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Catalog.Database;
using Roblox.ServiceDiscovery;

namespace Roblox.Catalog.Services;

/// <summary>
/// Gifts: at OpensAt the gift item gets a new version with the source asset's content (a roblox item imported for it
/// or a file uploaded for it), and optionally a new name and description. Same asset id, so every copy in every
/// inventory and on every avatar is the opened item at once; wearers' thumbnails redraw. The gift goes off sale.
///
/// Runs in every catalog instance; a gift is claimed with one UPDATE (Status Scheduled -> Opening + lease), so only
/// one instance opens it. A crashed or restarted opener leaves it in Opening, the lease runs out and the next tick
/// (any instance) finishes it. Every step is idempotent (assetdelivery won't add the version twice), so a finish
/// after a half done run is safe.
/// </summary>
public static class GiftStore
{
	public const string Scheduled = "Scheduled";
	public const string Opening = "Opening";
	public const string Opened = "Opened";

	private static HashSet<long> _hidden = new();
	private static DateTime _at = DateTime.MinValue;

	/// <summary>Sources (next versions) of gifts that aren't open yet, a few seconds old at most.</summary>
	public static async Task<HashSet<long>> HiddenAsync(AppDbContext db)
	{
		if (DateTime.UtcNow - _at < TimeSpan.FromSeconds(3)) return _hidden;
		_hidden = (await db.Gifts.AsNoTracking().Where(g => g.Status != Opened).Select(g => g.SourceAssetId).ToListAsync()).ToHashSet();
		_at = DateTime.UtcNow;
		return _hidden;
	}

	public static void Forget() => _at = DateTime.MinValue;
}

public class GiftOpener : BackgroundService
{
	private static readonly TimeSpan Tick = TimeSpan.FromSeconds(15);
	private static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);
	private static readonly SemaphoreSlim Wake = new(0, 1);
	private static readonly string Me = Environment.MachineName + ":" + Environment.ProcessId + ":" + Guid.NewGuid().ToString("N")[..8];

	private readonly IServiceScopeFactory _scopes;
	private readonly ILogger<GiftOpener> _log;

	public GiftOpener(IServiceScopeFactory scopes, ILogger<GiftOpener> log)
	{
		_scopes = scopes;
		_log = log;
	}

	/// <summary>Open now / new open time: look right away instead of at the next tick (this instance).</summary>
	public static void Poke()
	{
		try { if (Wake.CurrentCount == 0) Wake.Release(); } catch (SemaphoreFullException) { }
	}

	protected override async Task ExecuteAsync(CancellationToken stop)
	{
		try { await Task.Delay(TimeSpan.FromSeconds(10), stop); } catch (TaskCanceledException) { return; } // database migrated, consul up
		while (!stop.IsCancellationRequested)
		{
			try
			{
				// as many due gifts as there are, one claim at a time
				for (var i = 0; i < 20 && !stop.IsCancellationRequested; i++)
					if (!await OpenNextAsync(stop)) break;
			}
			catch (Exception e) when (!stop.IsCancellationRequested)
			{
				_log.LogWarning(e, "gift opener tick failed");
			}
			try { await Wake.WaitAsync(Tick, stop); } catch (OperationCanceledException) { }
		}
	}

	private async Task<bool> OpenNextAsync(CancellationToken stop)
	{
		using var scope = _scopes.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
		var now = DateTime.UtcNow;
		var stale = now - Lease;
		// the claim: one statement, so of all running catalogs exactly one gets each due gift
		var claimed = await db.Database.SqlQuery<long>($@"
UPDATE TOP (1) Gifts WITH (ROWLOCK, READPAST)
SET Status = {GiftStore.Opening}, ClaimedAt = {now}, ClaimedBy = {Me}, Attempts = Attempts + 1, Updated = {now}
OUTPUT INSERTED.Id AS Value
WHERE (Status = {GiftStore.Scheduled} AND OpensAt <= {now}) OR (Status = {GiftStore.Opening} AND ClaimedAt < {stale})").ToListAsync(stop);
		if (claimed.Count == 0) return false;
		var id = claimed[0];
		try
		{
			await OpenAsync(scope.ServiceProvider, db, id, stop);
		}
		catch (Exception e) when (!stop.IsCancellationRequested)
		{
			// stays Opening; retried in 30s (lease shortened), from the top
			_log.LogWarning(e, "opening gift {Id} failed, retrying", id);
			var msg = e.Message.Length > 1000 ? e.Message[..1000] : e.Message;
			await db.Gifts.Where(g => g.Id == id && g.ClaimedBy == Me)
				.ExecuteUpdateAsync(s => s.SetProperty(g => g.LastError, msg).SetProperty(g => g.ClaimedAt, DateTime.UtcNow - Lease + TimeSpan.FromSeconds(30)), CancellationToken.None);
		}
		return true;
	}

	private static async Task Heartbeat(AppDbContext db, long id)
	{
		var n = await db.Gifts.Where(g => g.Id == id && g.ClaimedBy == Me && g.Status == GiftStore.Opening)
			.ExecuteUpdateAsync(s => s.SetProperty(g => g.ClaimedAt, DateTime.UtcNow));
		if (n == 0) throw new InvalidOperationException("lost the claim on gift " + id);
	}

	private async Task OpenAsync(IServiceProvider sp, AppDbContext db, long id, CancellationToken stop)
	{
		var g = await db.Gifts.AsNoTracking().FirstAsync(x => x.Id == id, stop);
		var calls = sp.GetRequiredService<GiftCalls>();
		_log.LogInformation("opening gift {Id}: asset {Gift} gets the content of {Source}", id, g.GiftAssetId, g.SourceAssetId);

		// what it's called once open: set here, else the roblox item's (when asked), else unchanged
		var source = await db.Items.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.AssetId == g.SourceAssetId, stop);
		var name = !string.IsNullOrWhiteSpace(g.NewName) ? g.NewName.Trim() : g.UseSourceInfo ? source?.Name : null;
		var description = g.NewDescription ?? (g.UseSourceInfo ? source?.Description : null);
		if (g.UseSourceInfo && string.IsNullOrWhiteSpace(g.NewName) && source == null)
		{
			var sa = await calls.RequireAsync("assetdelivery", "GET", "/i1/assets/" + g.SourceAssetId, null);
			name = sa.TryGetProperty("name", out var nv) ? nv.GetString() : null;
		}
		if (string.IsNullOrWhiteSpace(name)) name = null;

		// 1. the new version (assetdelivery: same content already current = nothing to do, so a retry can't add two)
		await Heartbeat(db, id);
		var pub = await calls.RequireAsync("assetdelivery", "POST", "/i1/assets/" + g.GiftAssetId + "/publish-from/" + g.SourceAssetId, new { name });
		var version = pub.TryGetProperty("version", out var vv) ? vv.GetInt32() : 0;
		var type = pub.TryGetProperty("assetTypeId", out var tv) ? tv.GetInt32() : 0;

		// 2. listing: new name/description, off sale. the source's own listing goes (its content lives on in the gift)
		var now = DateTime.UtcNow;
		var item = await db.Items.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.AssetId == g.GiftAssetId, stop);
		if (item != null)
		{
			if (name != null) item.Name = name;
			if (description != null) item.Description = description;
			if (type > 0) item.AssetTypeId = type; // a gear gift opened into a hat sits with the hats now
			item.IsForSale = false;
			item.Updated = now;
			await db.SaveChangesAsync(stop);
		}
		await db.Items.IgnoreQueryFilters().Where(x => x.AssetId == g.SourceAssetId).ExecuteDeleteAsync(stop);

		// 3. name and type are copied into inventories and avatars
		await Heartbeat(db, id);
		int? newType = type > 0 ? type : null;
		if (name != null || newType != null) await calls.RequireAsync("inventory", "POST", "/i1/assets/" + g.GiftAssetId + "/update", new { name, assetTypeId = newType });
		var av = await calls.RequireAsync("avatar", "POST", "/i1/gifts/opened", new { assetId = g.GiftAssetId, name, assetTypeId = newType });
		var users = av.TryGetProperty("userIds", out var uv) ? uv.EnumerateArray().Select(x => x.GetInt64()).ToList() : new List<long>();
		var outfits = av.TryGetProperty("outfitIds", out var ov) ? ov.EnumerateArray().Select(x => x.GetInt64()).ToList() : new List<long>();

		// 4. pictures: the item, everyone wearing it, outfits with it (best effort, a missed one redraws on the next change)
		await calls.TryAsync("thumbnails", "POST", "/i1/cache/rerender", new { kind = "Asset", id = g.GiftAssetId });
		await calls.TryAsync("thumbnails", "POST", "/i1/cache/prerender", new { kind = "Asset", id = g.GiftAssetId });
		var n = 0;
		foreach (var u in users)
		{
			if (++n % 50 == 0) await Heartbeat(db, id);
			await calls.TryAsync("thumbnails", "POST", "/i1/cache/rerender", new { kind = "User", id = u });
		}
		foreach (var o in outfits)
			await calls.TryAsync("thumbnails", "POST", "/i1/cache/rerender", new { kind = "Outfit", id = o });

		// 5. done
		var done = DateTime.UtcNow;
		var marked = await db.Gifts.Where(x => x.Id == id && x.ClaimedBy == Me && x.Status == GiftStore.Opening)
			.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, GiftStore.Opened).SetProperty(x => x.OpenedAt, done)
				.SetProperty(x => x.PublishedVersion, version).SetProperty(x => x.AvatarsUpdated, users.Count)
				.SetProperty(x => x.LastError, (string?)null).SetProperty(x => x.Updated, done), CancellationToken.None);
		if (marked == 0) throw new InvalidOperationException("lost the claim on gift " + id + " before marking it opened");
		GiftStore.Forget();
		_log.LogInformation("gift {Id} opened: asset {Gift} version {Version}, {Users} avatars", id, g.GiftAssetId, version, users.Count);
	}
}

/// <summary>Internal calls for the gift opener, with this service's key.</summary>
public class GiftCalls
{
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public GiftCalls(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private async Task<(int status, JsonElement? body)> CallAsync(string service, string method, string path, object? body)
	{
		var svc = await _resolver.GetServiceAsync(service);
		if (svc == null || !svc.Endpoints.Any()) return (0, null);
		var ep = svc.PickEndpoint();
		using var client = _http.CreateClient();
		client.Timeout = TimeSpan.FromSeconds(120); // a popular gift is a lot of rows
		using var req = new HttpRequestMessage(new HttpMethod(method), "http://" + ep.Host + ":" + ep.Port + path);
		req.Headers.Add("X-Internal-Key", _key);
		if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
		using var res = await client.SendAsync(req);
		var text = await res.Content.ReadAsStringAsync();
		JsonElement? json = null;
		try { if (text.Length > 0) json = JsonDocument.Parse(text).RootElement.Clone(); } catch { }
		return ((int)res.StatusCode, json);
	}

	/// <summary>Throws unless the call answered 2xx (the open is retried); the error says what the service answered.</summary>
	public async Task<JsonElement> RequireAsync(string service, string method, string path, object? body)
	{
		var (st, json) = await CallAsync(service, method, path, body);
		if (st >= 200 && st < 300) return json ?? default;
		var msg = json is { } j && j.ValueKind == JsonValueKind.Object && j.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Array && e.GetArrayLength() > 0
			&& e[0].TryGetProperty("message", out var m) ? ": " + m.GetString() : "";
		throw new InvalidOperationException(service + " " + path + " answered " + (st == 0 ? "nothing (not running?)" : st.ToString()) + msg);
	}

	public async Task<JsonElement?> TryAsync(string service, string method, string path, object? body)
	{
		try
		{
			var (st, json) = await CallAsync(service, method, path, body);
			return st is >= 200 and < 300 ? json : null;
		}
		catch { return null; }
	}
}
