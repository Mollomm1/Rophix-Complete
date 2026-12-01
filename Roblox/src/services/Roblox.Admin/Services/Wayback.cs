using Dapper;

namespace Roblox.Admin.Services;

/// <summary>
/// Whether the wayback machine answers. A probe checks in the background (more often while it's down) and imports
/// report dead answers so it flips right away. While it's down imports take live roblox.
/// Wayback firewalls the ip for about an hour when it goes over its rate limit, so every call shares one spaced out gate.
/// </summary>
public class Wayback : BackgroundService
{
	private readonly IHttpClientFactory _http;
	private readonly ILogger<Wayback> _log;
	private readonly TimeSpan _spacing, _checkUp, _checkDown;

	private readonly SemaphoreSlim _gate = new(1, 1);
	private readonly SemaphoreSlim _kick = new(0, 1);
	private DateTime _next = DateTime.MinValue;
	private int _strikes;

	public bool Enabled { get; }
	public bool Up { get; private set; } = true; // until something says otherwise
	public DateTime Since { get; private set; } = DateTime.UtcNow;
	public string Why { get; private set; } = "";
	public bool Usable => Enabled && Up;

	public Wayback(IHttpClientFactory http, IConfiguration config, ILogger<Wayback> log)
	{
		_http = http;
		_log = log;
		Enabled = config.GetValue("Importer:Wayback", true);
		_spacing = TimeSpan.FromMilliseconds(config.GetValue("Importer:WaybackSpacingMs", 1500));
		_checkUp = TimeSpan.FromSeconds(config.GetValue("Importer:WaybackCheckUpSeconds", 600));
		_checkDown = TimeSpan.FromSeconds(config.GetValue("Importer:WaybackCheckDownSeconds", 120));
	}

	// the redo-after-an-outage queue is gone (2026-11-13), drop its table
	public static void Ensure(System.Data.IDbConnection c) => c.Execute("IF OBJECT_ID('WaybackPending') IS NOT NULL DROP TABLE WaybackPending");

	// --- the gate every wayback request goes through

	public async Task WaitTurnAsync(CancellationToken ct)
	{
		await _gate.WaitAsync(ct);
		try
		{
			var wait = _next - DateTime.UtcNow;
			if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
			_next = DateTime.UtcNow + _spacing;
		}
		finally { _gate.Release(); }
	}

	// 429: back everyone off, pushing through it is what gets the ip firewalled
	public void Backoff(TimeSpan wait)
	{
		var until = DateTime.UtcNow + wait;
		if (until > _next) _next = until;
	}

	public void Answered() => _strikes = 0;

	// timeouts, refused connections, 5xx. a few in a row and it counts as down until the probe sees it back
	public void Failed(string why)
	{
		if (Interlocked.Increment(ref _strikes) < 3) return;
		_strikes = 0;
		Set(false, why);
	}

	private void Set(bool up, string why)
	{
		if (Up == up) return;
		Up = up;
		Since = DateTime.UtcNow;
		Why = up ? "" : why;
		_log.LogWarning(up ? "wayback is back" : "wayback is down ({Why}), importing from live roblox", why);
		// imports flipped it down while the probe sleeps the long up interval, get it onto the down one
		if (!up && _kick.CurrentCount == 0) try { _kick.Release(); } catch (SemaphoreFullException) { }
	}

	// --- the probe

	private async Task<(bool up, string why)> ProbeAsync(CancellationToken ct)
	{
		await WaitTurnAsync(ct);
		using var client = _http.CreateClient("roblox");
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(TimeSpan.FromSeconds(30));
		try
		{
			using var res = await client.GetAsync("https://web.archive.org/cdx/search/cdx?url=roblox.com/robots.txt&limit=1&output=json", cts.Token);
			var st = (int)res.StatusCode;
			// a 429 still means it answers, the gate backs off
			return st < 500 ? (true, "") : (false, "answered " + st);
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
		catch (OperationCanceledException) { return (false, "timed out"); }
		catch (Exception e) { return (false, e.InnerException?.Message ?? e.Message); }
	}

	protected override async Task ExecuteAsync(CancellationToken ct)
	{
		if (!Enabled) return;
		try { await Task.Delay(TimeSpan.FromSeconds(10), ct); } catch { return; }
		while (!ct.IsCancellationRequested)
		{
			try
			{
				// just went down: give it a full round before asking again
				var left = Since + _checkDown - DateTime.UtcNow;
				if (!Up && left > TimeSpan.Zero) await Task.Delay(left, ct);
				var (up, why) = await ProbeAsync(ct);
				if (up) Answered();
				Set(up, why);
			}
			catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
			catch (Exception e) { _log.LogError(e, "wayback check failed"); }
			try { await _kick.WaitAsync(Up ? _checkUp : _checkDown, ct); } catch { return; }
		}
	}
}
