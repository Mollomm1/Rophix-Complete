using Microsoft.EntityFrameworkCore;
using Roblox.Games.Database;
using Roblox.Games.Database.Models;

namespace Roblox.Games;

// live player counts + discovery ranking (popular, top rated, up and coming, search relevance, recommendations)
public class GameStats
{
	private readonly AppDbContext _db;

	public GameStats(AppDbContext db)
	{
		_db = db;
	}

	public record Row(Universe U, int Playing, int Plays24h, int Plays7d, int Players7d, int Up, int Down, int Favorites);

	// playing per universe, public + private servers. cloud edit / team test sessions aren't players
	public async Task<Dictionary<long, int>> PlayingAsync(IEnumerable<long>? ids = null)
	{
		var q = _db.Servers.AsNoTracking().Where(s => s.Status == "Running" && s.PrivateServerId >= 0);
		if (ids != null) { var l = ids.ToList(); q = q.Where(s => l.Contains(s.UniverseId)); }
		return await q.GroupBy(s => s.UniverseId).Select(g => new { g.Key, n = g.Sum(s => s.Playing) }).ToDictionaryAsync(x => x.Key, x => x.n);
	}

	public async Task<int> PlayingAsync(long universeId) => (await PlayingAsync(new[] { universeId })).GetValueOrDefault(universeId);

	// every number the rankings need, in a handful of grouped queries
	public async Task<List<Row>> RowsAsync(List<Universe> unis)
	{
		var ids = unis.Select(u => u.Id).ToList();
		var now = DateTime.UtcNow;
		var d1 = now.AddDays(-1);
		var d7 = now.AddDays(-7);
		var playing = await PlayingAsync(ids);
		var plays = await _db.Plays.AsNoTracking().Where(p => ids.Contains(p.UniverseId) && p.Created >= d7)
			.GroupBy(p => p.UniverseId)
			.Select(g => new { g.Key, day = g.Count(p => p.Created >= d1), week = g.Count(), users = g.Select(p => p.UserId).Distinct().Count() })
			.ToDictionaryAsync(x => x.Key);
		var votes = await _db.Votes.AsNoTracking().Where(v => ids.Contains(v.UniverseId)).GroupBy(v => v.UniverseId)
			.Select(g => new { g.Key, up = g.Count(v => v.Up), down = g.Count(v => !v.Up) }).ToDictionaryAsync(x => x.Key);
		var favs = await _db.Favorites.AsNoTracking().Where(f => ids.Contains(f.UniverseId)).GroupBy(f => f.UniverseId)
			.Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n);
		return unis.Select(u =>
		{
			plays.TryGetValue(u.Id, out var p);
			votes.TryGetValue(u.Id, out var v);
			return new Row(u, playing.GetValueOrDefault(u.Id), p?.day ?? 0, p?.week ?? 0, p?.users ?? 0, v?.up ?? 0, v?.down ?? 0, favs.GetValueOrDefault(u.Id));
		}).ToList();
	}

	// wilson score lower bound (95%), so 3/3 likes doesn't beat 900/1000
	public static double Wilson(int up, int down)
	{
		var n = up + down;
		if (n == 0) return 0;
		const double z = 1.96;
		var p = (double)up / n;
		return (p + z * z / (2 * n) - z * Math.Sqrt((p * (1 - p) + z * z / (4 * n)) / n)) / (1 + z * z / n);
	}

	// unrated games sit at neutral instead of zero
	private static double Rating(Row r) => r.Up + r.Down == 0 ? 0.5 : Wilson(r.Up, r.Down);

	// popular: who's playing right now dominates, recent unique players + plays keep games up between sessions,
	// lifetime visits only as a slow tiebreak. like ratio scales it 0.6x - 1.2x
	public static double Popular(Row r)
	{
		var activity = r.Playing * 40.0 + r.Players7d * 6.0 + r.Plays24h * 3.0 + r.Plays7d + Math.Log10(1 + r.U.Visits) * 2;
		var fresh = (DateTime.UtcNow - r.U.Updated).TotalDays < 14 ? 1.05 : 1.0;
		return activity * (0.6 + 0.6 * Rating(r)) * fresh;
	}

	// top rated: wilson, pulled toward neutral when there's barely any votes
	public static double TopRated(Row r) => Wilson(r.Up, r.Down) + Math.Log10(1 + r.Up + r.Down) * 0.01;

	// up and coming: recent players relative to age, games older than 90 days don't qualify
	public static double UpAndComing(Row r)
	{
		var age = Math.Max((DateTime.UtcNow - r.U.Created).TotalDays, 0);
		if (age > 90) return -1;
		var growth = r.Players7d * 4.0 + r.Plays7d + r.Playing * 10.0 + r.Favorites * 2.0;
		return growth / Math.Pow(age + 2, 0.7) * (0.6 + 0.6 * Rating(r));
	}

	// search: name match beats description match, then popularity
	public static double Relevance(Row r, string kw)
	{
		var name = r.U.Name ?? "";
		var k = kw.Trim();
		double s = 0;
		if (name.Equals(k, StringComparison.OrdinalIgnoreCase)) s = 1000;
		else if (name.StartsWith(k, StringComparison.OrdinalIgnoreCase)) s = 600;
		else if (name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => w.StartsWith(k, StringComparison.OrdinalIgnoreCase))) s = 400;
		else if (name.Contains(k, StringComparison.OrdinalIgnoreCase)) s = 250;
		else if ((r.U.Description ?? "").Contains(k, StringComparison.OrdinalIgnoreCase)) s = 50;
		return s + Math.Log10(1 + Popular(r)) * 40;
	}

	// recommendations: games people who played this also played, same genre / creator as a boost, popularity to fill
	public async Task<List<Universe>> RecommendAsync(Universe? src, List<Universe> pool, int take)
	{
		if (pool.Count == 0) return pool;
		var rows = await RowsAsync(pool);
		var co = new Dictionary<long, int>();
		if (src != null)
		{
			var since = DateTime.UtcNow.AddDays(-60);
			var players = await _db.Plays.AsNoTracking().Where(p => p.UniverseId == src.Id && p.Created >= since)
				.Select(p => p.UserId).Distinct().Take(500).ToListAsync();
			if (players.Count > 0)
				co = await _db.Plays.AsNoTracking().Where(p => players.Contains(p.UserId) && p.UniverseId != src.Id && p.Created >= since)
					.GroupBy(p => p.UniverseId).Select(g => new { g.Key, n = g.Select(p => p.UserId).Distinct().Count() })
					.ToDictionaryAsync(x => x.Key, x => x.n);
		}
		return rows.OrderByDescending(r =>
				co.GetValueOrDefault(r.U.Id) * 50.0
				+ (src != null && r.U.Genre == src.Genre && src.Genre != "All" ? 30 : 0)
				+ (src != null && r.U.CreatorType == src.CreatorType && r.U.CreatorId == src.CreatorId ? 20 : 0)
				+ Math.Log10(1 + Popular(r)) * 10)
			.Take(take).Select(r => r.U).ToList();
	}
}
