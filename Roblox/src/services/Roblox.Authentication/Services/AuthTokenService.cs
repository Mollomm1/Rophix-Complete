using Microsoft.Extensions.Caching.Distributed;
using Roblox.Authentication.Api.Security;
using System.Collections.Concurrent;
using System.Text.Json;

namespace Roblox.Authentication.Services;

public class SessionTokens
{
	public string CookieValue { get; set; } = "";
	public string CsrfToken { get; set; } = "";
	public long UserId { get; set; }
}

public class SessionInfo
{
	public long UserId { get; set; }
	public string CsrfToken { get; set; } = "";
}

// what the security tab shows per session (token-metadata-service). kept apart from SessionInfo so touching it
// never rewrites the session itself (that would push back its 365 day cap)
public class SessionMeta
{
	public string Id { get; set; } = ""; // public handle, never the cookie or its hash
	public long Created { get; set; } // epoch ms, 0 = made before metadata existed
	public long LastSeen { get; set; }
	public string? Agent { get; set; } // raw user agent, parsed when listed
}

public class SessionListing
{
	public SessionMeta Meta { get; set; } = new();
	public bool Current { get; set; }
}

public class AuthTokenService
{

	private readonly IDistributedCache _cache;
	private readonly IHttpContextAccessor _http;

	public AuthTokenService(IDistributedCache cache, IHttpContextAccessor http)
	{
		_cache = cache;
		_http = http;
	}

	private static readonly TimeSpan TouchEvery = TimeSpan.FromMinutes(5);
	private static readonly ConcurrentDictionary<string, long> LastTouch = new(); // per instance, saves a cache write per request

	private static readonly DistributedCacheEntryOptions SessOptions = new() { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(365), SlidingExpiration = TimeSpan.FromDays(30) }; // long session, but idle 30 days ends it
	private static readonly DistributedCacheEntryOptions MetaOptions = new() { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(365), SlidingExpiration = TimeSpan.FromDays(31) };

	private static string SessKey(string hash) => "sess:" + hash;
	private static string MetaKey(string hash) => "smeta:" + hash;
	private static string TicketKey(string hash) => "ticket:" + hash;
	private static string UserKey(long userId) => "usess:" + userId;

	private async Task<List<string>> GetUserHashesAsync(long userId)
	{
		try
		{
			var body = await _cache.GetStringAsync(UserKey(userId));
			if (body == null) return new List<string>();
			return JsonSerializer.Deserialize<List<string>>(body) ?? new List<string>();
		}
		catch { return new List<string>(); }
	}

	private async Task SetUserHashesAsync(long userId, List<string> hashes) =>
		await _cache.SetStringAsync(UserKey(userId), JsonSerializer.Serialize(hashes),
			new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(365) });

	public async Task<SessionTokens> CreateSessionAsync(long userId)
	{
		var secret = RobloSecurity.NewSecret();
		var csrf = RobloSecurity.NewCsrf();

		var body = JsonSerializer.Serialize(new SessionInfo { UserId = userId, CsrfToken = csrf });
		var hash = RobloSecurity.Hash(secret);
		await _cache.SetStringAsync(SessKey(hash), body, SessOptions);

		var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
		var ctx = _http.HttpContext; // every caller is the visitor's own login / redeem request
		await SetMetaAsync(hash, new SessionMeta { Id = NewId(), Created = now, LastSeen = now, Agent = ctx == null ? null : UserAgent(ctx) }); // no ip: we keep none
		LastTouch[hash] = now;

		var hashes = await GetUserHashesAsync(userId); // track user sessions
		if (!hashes.Contains(hash)) hashes.Add(hash);
		await SetUserHashesAsync(userId, hashes);

		return new SessionTokens { CookieValue = RobloSecurity.Build(secret), CsrfToken = csrf, UserId = userId };
	}

	public async Task<SessionInfo?> ValidateSessionAsync(string? cookieValue)
	{
		if (!RobloSecurity.TryParse(cookieValue, out var secret)) return null;
		var body = await _cache.GetStringAsync(SessKey(RobloSecurity.Hash(secret)));
		if (body == null) return null;
		return JsonSerializer.Deserialize<SessionInfo>(body);
	}

	public bool ValidateCsrf(SessionInfo session, string? csrf) =>
		!string.IsNullOrEmpty(csrf) && RobloSecurity.SlowEquals(session.CsrfToken, csrf); // compare safe

	public async Task RevokeSessionAsync(string? cookieValue)
	{
		if (!RobloSecurity.TryParse(cookieValue, out var secret)) return;
		var hash = RobloSecurity.Hash(secret);

		SessionInfo? info = null;
		try
		{
			var body = await _cache.GetStringAsync(SessKey(hash)); // read owner first
			if (body != null) info = JsonSerializer.Deserialize<SessionInfo>(body);
		}
		catch { }

		await _cache.RemoveAsync(SessKey(hash));
		await _cache.RemoveAsync(MetaKey(hash));
		LastTouch.TryRemove(hash, out _);
		if (info == null) return;

		var hashes = await GetUserHashesAsync(info.UserId);
		hashes.Remove(hash);
		await SetUserHashesAsync(info.UserId, hashes);
	}

	public async Task RevokeAllExceptAsync(long userId, string? cookieValue)
	{
		string current = "";
		if (RobloSecurity.TryParse(cookieValue, out var secret)) current = RobloSecurity.Hash(secret);

		var hashes = await GetUserHashesAsync(userId);
		var keep = new List<string>();
		foreach (var h in hashes)
		{
			if (h == current) { keep.Add(h); continue; } // keep current
			await _cache.RemoveAsync(SessKey(h));
			await _cache.RemoveAsync(MetaKey(h));
			LastTouch.TryRemove(h, out _);
		}
		await SetUserHashesAsync(userId, keep);
	}

	// ---- session metadata (security tab) ----

	private static string NewId() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

	public static string? UserAgent(HttpContext ctx)
	{
		var ua = ctx.Request.Headers.UserAgent.ToString();
		return string.IsNullOrWhiteSpace(ua) ? null : ua.Length > 400 ? ua[..400] : ua;
	}

	private async Task<SessionMeta?> GetMetaAsync(string hash)
	{
		try
		{
			var body = await _cache.GetStringAsync(MetaKey(hash));
			return body == null ? null : JsonSerializer.Deserialize<SessionMeta>(body);
		}
		catch { return null; }
	}

	private Task SetMetaAsync(string hash, SessionMeta meta) =>
		_cache.SetStringAsync(MetaKey(hash), JsonSerializer.Serialize(meta), MetaOptions);

	/// <summary>
	/// Marks a session as used now. agent only when the request is the visitor's own (other services validate
	/// on the visitor's behalf and only move the time). At most one write per session every few minutes.
	/// </summary>
	public async Task TouchAsync(string? cookieValue, string? agent)
	{
		if (!RobloSecurity.TryParse(cookieValue, out var secret)) return;
		var hash = RobloSecurity.Hash(secret);
		var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
		if (LastTouch.TryGetValue(hash, out var last) && now - last < TouchEvery.TotalMilliseconds) return;
		if (LastTouch.Count > 200_000) LastTouch.Clear(); // only a throttle, losing it costs a few writes
		LastTouch[hash] = now;
		try
		{
			var meta = await GetMetaAsync(hash) ?? new SessionMeta { Id = NewId() }; // sessions from before metadata
			meta.LastSeen = now;
			if (!string.IsNullOrEmpty(agent)) meta.Agent = agent;
			await SetMetaAsync(hash, meta);
		}
		catch { } // never fail a request over this
	}

	/// <summary>
	/// The user's live sessions, current one first then most recently used. Drops expired ones from the user's list.
	/// </summary>
	public async Task<List<SessionListing>> ListSessionsAsync(long userId, string? currentCookie)
	{
		string current = "";
		if (RobloSecurity.TryParse(currentCookie, out var secret)) current = RobloSecurity.Hash(secret);

		var hashes = await GetUserHashesAsync(userId);
		var alive = new List<string>();
		var list = new List<SessionListing>();
		foreach (var h in hashes)
		{
			if (await _cache.GetStringAsync(SessKey(h)) == null) { await _cache.RemoveAsync(MetaKey(h)); continue; } // idled out
			alive.Add(h);
			var meta = await GetMetaAsync(h);
			if (meta == null) { meta = new SessionMeta { Id = NewId() }; await SetMetaAsync(h, meta); } // needs a handle to be logged out
			list.Add(new SessionListing { Meta = meta, Current = h == current });
		}
		if (alive.Count != hashes.Count) await SetUserHashesAsync(userId, alive);

		return list.OrderByDescending(x => x.Current).ThenByDescending(x => x.Meta.LastSeen).ThenByDescending(x => x.Meta.Created).ToList();
	}

	/// <summary>
	/// Ends one of the user's sessions by its public id. False when the user has no such session.
	/// </summary>
	public async Task<bool> RevokeByIdAsync(long userId, string id)
	{
		if (string.IsNullOrEmpty(id)) return false;
		var hashes = await GetUserHashesAsync(userId);
		foreach (var h in hashes)
		{
			var meta = await GetMetaAsync(h);
			if (meta == null || !RobloSecurity.SlowEquals(meta.Id, id)) continue;
			await _cache.RemoveAsync(SessKey(h));
			await _cache.RemoveAsync(MetaKey(h));
			LastTouch.TryRemove(h, out _);
			hashes.Remove(h);
			await SetUserHashesAsync(userId, hashes);
			return true;
		}
		return false;
	}

	public async Task<string> CreateTicketAsync(long userId)
	{
		var ticket = RobloSecurity.NewTicket(); // single use

		var body = JsonSerializer.Serialize(new { userId });
		await _cache.SetStringAsync(TicketKey(RobloSecurity.Hash(ticket)), body,
			new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5) });
		return ticket;
	}

	public async Task<SessionTokens?> RedeemTicketAsync(string? ticket)
	{
		if (string.IsNullOrEmpty(ticket)) return null;
		var key = TicketKey(RobloSecurity.Hash(ticket));
		var body = await _cache.GetStringAsync(key);
		if (body == null) return null;
		await _cache.RemoveAsync(key);

		long userId;
		try { userId = JsonDocument.Parse(body).RootElement.GetProperty("userId").GetInt64(); }
		catch { return null; }
		return await CreateSessionAsync(userId);
	}

	public static CookieOptions SessionCookie(string? domain) => new()
	{
		HttpOnly = true,
		Secure = true,
		SameSite = SameSiteMode.None,
		Domain = domain,
		Expires = DateTimeOffset.UtcNow.AddYears(1)
	};

	public static CookieOptions DeadCookie(string? domain) => new()
	{
		HttpOnly = true,
		Secure = true,
		SameSite = SameSiteMode.None,
		Domain = domain,
		Expires = DateTimeOffset.UnixEpoch
	};

}
