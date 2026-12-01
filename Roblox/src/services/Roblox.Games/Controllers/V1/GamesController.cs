using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Games.Database;
using Roblox.ServiceDiscovery;
using Roblox.Users.Client;

namespace Roblox.Games.Controllers;

/// <summary>
/// games.roblox.com v1/v2, 2021 shapes. Playing counts are live from running servers, sorts ranked by GameStats.
/// </summary>
[ApiController]
public class GamesController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly UsersClient _users;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public GamesController(AppDbContext db, AuthClient auth, UsersClient users, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, CreatorNames creators)
	{
		_creators = creators;
		_db = db;
		_auth = auth;
		_users = users;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static IActionResult Err(int status, int code, string message) => new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };
	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;
	private static string Stamp(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

	private static List<long> Ids(string? csv, int max = 100) => (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
		.Select(s => long.TryParse(s.Trim(), out var v) ? v : 0).Where(v => v > 0).Distinct().Take(max).ToList();

	private readonly CreatorNames _creators;
	private Task<string> CreatorNameAsync(long id, string type) => _creators.GetAsync(id, type);
	private GameAccess Access => HttpContext.RequestServices.GetRequiredService<GameAccess>();
	private GameStats Stats => HttpContext.RequestServices.GetRequiredService<GameStats>();

	// what a viewer may see: public games, plus their own
	private IQueryable<Database.Models.Universe> Visible(long? me) => _db.Universes.Where(u => u.IsActive || (me != null && u.CreatorType == "User" && u.CreatorId == me));

	private async Task<(long up, long down)> VotesAsync(long universeId)
	{
		var up = await _db.Votes.CountAsync(v => v.UniverseId == universeId && v.Up);
		var down = await _db.Votes.CountAsync(v => v.UniverseId == universeId && !v.Up);
		return (up, down);
	}

	// GameResponseModel, the game card
	private async Task<object> CardAsync(Database.Models.Universe u, int? playing = null, string? sponsoredClick = null)
	{
		var (up, down) = await VotesAsync(u.Id);
		playing ??= await Stats.PlayingAsync(u.Id);
		return new
		{
			creatorId = u.CreatorId, creatorName = await CreatorNameAsync(u.CreatorId, u.CreatorType), creatorType = u.CreatorType,
			totalUpVotes = up, totalDownVotes = down, universeId = u.Id, name = u.Name, placeId = u.RootPlaceId,
			playerCount = playing.Value, imageToken = "", isSponsored = sponsoredClick != null, nativeAdData = sponsoredClick ?? "", price = u.IsForSale ? u.Price : (long?)null, analyticsIdentifier = (string?)null,
			gameDescription = u.Description, genre = u.Genre
		};
	}

	/// <summary>
	/// Gets a list of games' detail.
	/// </summary>
	[HttpGet("/v1/games")]
	public async Task<IActionResult> Games([FromQuery] string? universeIds)
	{
		var ids = Ids(universeIds, 50);
		if (ids.Count == 0) return Err(400, 8, "No universe IDs were specified.");
		var me = await MeAsync();
		var rows = await _db.Universes.Where(u => ids.Contains(u.Id)).ToListAsync();
		var live = await Stats.PlayingAsync(ids);
		var data = new List<object>();
		foreach (var u in rows)
		{
			var root = await _db.Places.FindAsync(u.RootPlaceId);
			data.Add(new
			{
				id = u.Id, rootPlaceId = u.RootPlaceId, name = u.Name, description = u.Description,
				creator = new { id = u.CreatorId, name = await CreatorNameAsync(u.CreatorId, u.CreatorType), type = u.CreatorType, isRNVAccount = false },
				price = u.IsForSale ? u.Price : (long?)null, allowedGearGenres = new[] { u.AllowGear ? "All" : "None" }, allowedGearCategories = GameAccess.GearList(u),
				isGenreEnforced = false, copyingAllowed = u.IsCopyingAllowed,
				playing = live.GetValueOrDefault(u.Id), visits = u.Visits, maxPlayers = root?.MaxPlayers ?? 10,
				created = Stamp(u.Created), updated = Stamp(u.Updated),
				studioAccessToApisAllowed = u.StudioApiAccess, createVipServersAllowed = false,
				universeAvatarType = u.AvatarType, genre = u.Genre, isAllGenre = u.Genre == "All",
				isFavoritedByUser = me != null && await _db.Favorites.AnyAsync(f => f.UniverseId == u.Id && f.UserId == me),
				favoritedCount = await _db.Favorites.CountAsync(f => f.UniverseId == u.Id)
			});
		}
		return Ok(new { data });
	}

	/// <summary>
	/// Get place details.
	/// </summary>
	[HttpGet("/v1/games/multiget-place-details")]
	public async Task<IActionResult> PlaceDetails([FromQuery] string? placeIds)
	{
		var ids = Ids(placeIds, 50);
		var me = await MeAsync();
		var data = new List<object>();
		foreach (var p in await _db.Places.Where(p => ids.Contains(p.Id)).ToListAsync())
		{
			var u = await _db.Universes.FindAsync(p.UniverseId);
			if (u == null) continue;
			var status = await Access.PlayabilityAsync(u, me);
			data.Add(new
			{
				placeId = p.Id, name = p.Name, description = p.Description,
				url = "https://www.rophix.lol/games/" + p.Id + "/" + Slug(p.Name),
				builder = await CreatorNameAsync(u.CreatorId, u.CreatorType), builderId = u.CreatorId,
				isPlayable = status == "Playable", reasonProhibited = status == "Playable" ? "None" : status,
				universeId = u.Id, universeRootPlaceId = u.RootPlaceId, price = u.IsForSale ? u.Price : 0, imageToken = ""
			});
		}
		return Ok(data);
	}

	internal static string Slug(string name) => System.Text.RegularExpressions.Regex.Replace(name ?? "", "[^a-zA-Z0-9]+", "-").Trim('-') is { Length: > 0 } s ? s : "game";

	/// <summary>
	/// Gets a list of universe playability statuses for the authenticated user.
	/// </summary>
	[HttpGet("/v1/games/multiget-playability-status")]
	public async Task<IActionResult> Playability([FromQuery] string? universeIds)
	{
		var ids = Ids(universeIds, 50);
		var me = await MeAsync();
		var data = new List<object>();
		foreach (var u in await _db.Universes.Where(u => ids.Contains(u.Id)).ToListAsync())
		{
			var status = await Access.PlayabilityAsync(u, me);
			data.Add(new { playabilityStatus = status, isPlayable = status == "Playable", universeId = u.Id });
		}
		return Ok(data);
	}

	// 2021 games page sort rows we can actually fill
	private static readonly (string token, string name, string display)[] Sorts =
	{
		("Popular", "Popular", "Popular"),
		("TopRated", "TopRated", "Top Rated"),
		("MostFavorited", "MostFavorited", "Most Favorited"),
		("UpAndComing", "UpAndComing", "Up-and-Coming"),
		("RecentlyUpdated", "RecentlyUpdated", "Recently Updated")
	};

	private static readonly string[] Genres = { "All", "Adventure", "Building", "Comedy", "Fighting", "FPS", "Horror", "Medieval", "Military", "Naval", "RPG", "SciFi", "Sports", "TownAndCity", "Western" };

	/// <summary>
	/// Gets an ordered list of all sorts.
	/// </summary>
	[HttpGet("/v1/games/sorts")]
	public async Task<IActionResult> GetSorts([FromQuery(Name = "model.gameSortsContext")] string? context)
	{
		var me = await MeAsync();
		var sorts = Sorts.Select(s => (object)new
		{
			token = s.token, name = s.name, displayName = s.display, gameSetTargetId = (long?)null,
			timeOptionsAvailable = false, genreOptionsAvailable = true, numberOfRows = 1, numberOfGames = 0,
			isDefaultSort = true, contextUniverseId = (long?)null, contextCountryRegionId = 1, tokenExpiryInSeconds = 3600.0
		}).ToList();
		var now = DateTime.UtcNow;
		if (await _db.SponsoredGames.AnyAsync(x => !x.Stopped && x.RunStart <= now && x.RunEnd > now))
			sorts.Insert(1, new
			{
				token = "Sponsored", name = "Sponsored", displayName = "Sponsored", gameSetTargetId = (long?)null,
				timeOptionsAvailable = false, genreOptionsAvailable = false, numberOfRows = 1, numberOfGames = 0,
				isDefaultSort = true, contextUniverseId = (long?)null, contextCountryRegionId = 1, tokenExpiryInSeconds = 3600.0
			});
		// home only, the games page (GamesDefaultSorts) has no Recently Played row
		if (me != null && string.Equals(context, "HomeSorts", StringComparison.OrdinalIgnoreCase))
			sorts.Insert(0, new
			{
				token = "MyRecent", name = "MyRecent", displayName = "Recently Played", gameSetTargetId = (long?)null,
				timeOptionsAvailable = false, genreOptionsAvailable = false, numberOfRows = 1, numberOfGames = 0,
				isDefaultSort = true, contextUniverseId = (long?)null, contextCountryRegionId = 1, tokenExpiryInSeconds = 3600.0
			});
		return Ok(new
		{
			sorts,
			timeFilters = Array.Empty<object>(),
			genreFilters = Genres.Select(g => new { token = g, name = g == "All" ? "All Genres" : g, tokenExpiryInSeconds = 3600.0 }),
			gameFilters = new[] { new { token = "Any", name = "Any", tokenExpiryInSeconds = 3600 } },
			pageContext = new { pageId = Guid.NewGuid().ToString(), isSeeAllPage = false },
			gameSortStyle = (string?)null
		});
	}

	/// <summary>
	/// Gets a list of games for a sort or a keyword search.
	/// </summary>
	[HttpGet("/v1/games/list")]
	public async Task<IActionResult> List([FromQuery(Name = "model.sortToken")] string? sortToken, [FromQuery(Name = "model.keyword")] string? keyword,
		[FromQuery(Name = "model.genreFilter")] string? genre, [FromQuery(Name = "model.startRows")] int startRows = 0, [FromQuery(Name = "model.maxRows")] int maxRows = 40)
	{
		var me = await MeAsync();
		maxRows = Math.Clamp(maxRows, 1, 100);
		startRows = Math.Max(0, startRows);
		IQueryable<Database.Models.Universe> q = _db.Universes.Where(u => u.IsActive && !u.IsFriendsOnly); // friends only games stay out of discovery
		if (!string.IsNullOrWhiteSpace(keyword)) q = q.Where(u => u.Name.Contains(keyword) || u.Description.Contains(keyword));
		if (!string.IsNullOrEmpty(genre) && genre != "All" && genre != "1") q = q.Where(u => u.Genre == genre);
		List<Database.Models.Universe> rows;
		var algorithm = sortToken ?? "Popular";
		if (sortToken == "Sponsored")
		{
			// running ads that target this viewer and still have budget, shuffled by daily budget
			var ads = HttpContext.RequestServices.GetRequiredService<AdsController>();
			var now = DateTime.UtcNow;
			var viewer = await ads.ViewerAsync(me, Request.Headers.UserAgent.ToString());
			var runs = (await _db.SponsoredGames.Where(x => !x.Stopped && x.RunStart <= now && x.RunEnd > now).ToListAsync())
				.Where(x => AdsController.HasBudget(x) && AdsController.Targets(x, viewer)).ToList();
			var order = new List<Database.Models.SponsoredGame>();
			while (runs.Count > 0) { var pick = AdsController.Pick(runs, x => x.Bid)!; order.Add(pick); runs.Remove(pick); }
			var sids = order.Select(x => x.UniverseId).Distinct().ToList();
			var smap = await q.Where(u => sids.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
			var shown = order.Where(x => smap.ContainsKey(x.UniverseId) && AdsController.Eligible(smap[x.UniverseId])).GroupBy(x => x.UniverseId).Select(g => g.First()).Skip(startRows).Take(maxRows).ToList();
			var slive = await Stats.PlayingAsync(shown.Select(x => x.UniverseId));
			var scards = new List<object>();
			foreach (var x in shown)
			{
				AdsController.Spend(x);
				scards.Add(await CardAsync(smap[x.UniverseId], slive.GetValueOrDefault(x.UniverseId), AdsController.ClickUrl(_key, "sg", x.Id)));
			}
			await _db.SaveChangesAsync();
			return Ok(ListReply(scards, false, "Sponsored"));
		}
		if (sortToken == "MyRecent")
		{
			if (me == null) return Ok(Empty());
			var recent = await _db.Plays.Where(p => p.UserId == me).GroupBy(p => p.UniverseId)
				.Select(g => new { g.Key, last = g.Max(p => p.Created) }).OrderByDescending(x => x.last).Skip(startRows).Take(maxRows + 1).ToListAsync();
			var rids = recent.Select(r => r.Key).ToList();
			var map = await _db.Universes.Where(u => rids.Contains(u.Id) && (u.IsActive || (u.CreatorType == "User" && u.CreatorId == me))).ToDictionaryAsync(u => u.Id);
			rows = rids.Where(map.ContainsKey).Select(id => map[id]).ToList();
		}
		else if (sortToken == "RecentlyUpdated")
			rows = await q.OrderByDescending(u => u.Updated).Skip(startRows).Take(maxRows + 1).ToListAsync();
		else
		{
			// ranked in memory, the whole catalog is small enough
			var stats = await Stats.RowsAsync(await q.ToListAsync());
			var kw = keyword?.Trim();
			Func<GameStats.Row, double> score = sortToken switch
			{
				"TopRated" => GameStats.TopRated,
				"MostFavorited" => r => r.Favorites + GameStats.Popular(r) * 1e-6,
				"UpAndComing" => GameStats.UpAndComing,
				_ when !string.IsNullOrEmpty(kw) => r => GameStats.Relevance(r, kw!),
				_ => GameStats.Popular
			};
			if (!string.IsNullOrEmpty(kw) && sortToken == null) algorithm = "Search";
			IEnumerable<GameStats.Row> ranked = stats.Select(r => (r, s: score(r))).Where(x => sortToken != "UpAndComing" || x.s >= 0)
				.OrderByDescending(x => x.s).ThenByDescending(x => x.r.U.Visits).ThenByDescending(x => x.r.U.Id).Select(x => x.r);
			var page = ranked.Skip(startRows).Take(maxRows + 1).ToList();
			var cards0 = new List<object>();
			foreach (var r in page.Take(maxRows)) cards0.Add(await CardAsync(r.U, r.Playing));
			return Ok(ListReply(cards0, page.Count > maxRows, algorithm));
		}
		var live = await Stats.PlayingAsync(rows.Select(u => u.Id));
		var games = new List<object>();
		foreach (var u in rows.Take(maxRows)) games.Add(await CardAsync(u, live.GetValueOrDefault(u.Id)));
		return Ok(ListReply(games, rows.Count > maxRows, algorithm));
	}

	private static object ListReply(List<object> games, bool more, string algorithm) => new
	{
		games, suggestedKeyword = (string?)null, correctedKeyword = (string?)null, filteredKeyword = (string?)null,
		hasMoreRows = more, nextPageExclusiveStartId = (long?)null, featuredSearchUniverseId = (long?)null,
		emphasis = false, cutOffIndex = (long?)null, algorithm, algorithmQueryType = "", suggestionAlgorithm = "", relatedGames = Array.Empty<object>()
	};

	private static object Empty() => new { games = Array.Empty<object>(), hasMoreRows = false, relatedGames = Array.Empty<object>() };

	/// <summary>
	/// Get games recommendations based on a given universe.
	/// </summary>
	[HttpGet("/v1/games/recommendations/game/{universeId}")]
	public async Task<IActionResult> Recommendations(long universeId, [FromQuery] int maxRows = 6)
	{
		var u = await _db.Universes.FindAsync(universeId);
		var pool = await _db.Universes.Where(x => x.IsActive && !x.IsFriendsOnly && x.Id != universeId).ToListAsync();
		var rows = await Stats.RecommendAsync(u, pool, Math.Clamp(maxRows, 1, 24));
		var live = await Stats.PlayingAsync(rows.Select(r => r.Id));
		var games = new List<object>();
		foreach (var r in rows) games.Add(await CardAsync(r, live.GetValueOrDefault(r.Id)));
		return Ok(new { games, nextPaginationKey = (string?)null });
	}

	/// <summary>
	/// Gets game product info (paid access).
	/// </summary>
	[HttpGet("/v1/games/games-product-info")]
	public async Task<IActionResult> ProductInfo([FromQuery] string? universeIds)
	{
		var ids = Ids(universeIds, 100);
		var rows = await _db.Universes.Where(u => ids.Contains(u.Id)).ToListAsync();
		return Ok(new { data = rows.Select(u => new { universeId = u.Id, isForSale = u.IsForSale, productId = u.PaidProductId, price = u.IsForSale ? u.Price : (long?)null, sellerId = u.CreatorId }) });
	}

	/// <summary>
	/// Get the game media data (thumbnails, videos).
	/// </summary>
	[HttpGet("/v1/games/{universeId}/media")]
	public IActionResult Media(long universeId) => Ok(new { data = Array.Empty<object>() });

	/// <summary>
	/// Gets the votes for universes.
	/// </summary>
	[HttpGet("/v1/games/votes")]
	public async Task<IActionResult> Votes([FromQuery] string? universeIds)
	{
		var data = new List<object>();
		foreach (var id in Ids(universeIds, 100))
		{
			var (up, down) = await VotesAsync(id);
			data.Add(new { id, upVotes = up, downVotes = down });
		}
		return Ok(new { data });
	}

	/// <summary>
	/// Gets the votes for a universe and the user's vote.
	/// </summary>
	[HttpGet("/v1/games/{universeId}/votes")]
	public async Task<IActionResult> UniverseVotes(long universeId)
	{
		var (up, down) = await VotesAsync(universeId);
		return Ok(new { id = universeId, upVotes = up, downVotes = down });
	}

	/// <summary>
	/// Gets the authenticated user's vote for a universe.
	/// </summary>
	[HttpGet("/v1/games/{universeId}/votes/user")]
	public async Task<IActionResult> UserVote(long universeId)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		var v = await _db.Votes.FirstOrDefaultAsync(x => x.UniverseId == universeId && x.UserId == me);
		var can = await CanVoteAsync(universeId, me.Value);
		return Ok(new { canVote = can, userVote = v == null ? (bool?)null : v.Up, reasonForNotVoteable = can ? "" : "PlayGame" });
	}

	// 2021: you vote on games you've played
	private Task<bool> CanVoteAsync(long universeId, long userId) => _db.Plays.AnyAsync(p => p.UniverseId == universeId && p.UserId == userId);

	public class VoteBody { public bool? vote { get; set; } }

	/// <summary>
	/// Set the user's vote for a game (null clears it).
	/// </summary>
	[HttpPatch("/v1/games/{universeId}/user-votes")]
	public async Task<IActionResult> Vote(long universeId, [FromBody] VoteBody b)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		if (!await _db.Universes.AnyAsync(u => u.Id == universeId)) return Err(404, 3, "The requested universe does not exist.");
		if (b.vote != null && !await CanVoteAsync(universeId, me.Value)) return Err(403, 6, "The user needs to play the game before vote.");
		var v = await _db.Votes.FirstOrDefaultAsync(x => x.UniverseId == universeId && x.UserId == me);
		if (b.vote == null) { if (v != null) _db.Votes.Remove(v); }
		else if (v == null) _db.Votes.Add(new Database.Models.GameVote { UniverseId = universeId, UserId = me.Value, Up = b.vote.Value });
		else v.Up = b.vote.Value;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Returns if a game was marked as favorite for the authenticated user.
	/// </summary>
	[HttpGet("/v1/games/{universeId}/favorites")]
	public async Task<IActionResult> IsFavorited(long universeId)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		return Ok(new { isFavorited = await _db.Favorites.AnyAsync(f => f.UniverseId == universeId && f.UserId == me) });
	}

	public class FavBody { public bool isFavorited { get; set; } }

	/// <summary>
	/// Favors (or unfavors) a game for the authenticated user.
	/// </summary>
	[HttpPost("/v1/games/{universeId}/favorites")]
	public async Task<IActionResult> Favorite(long universeId, [FromBody] FavBody b)
	{
		var me = await MeAsync();
		if (me == null) return Err(401, 0, "Authorization has been denied for this request.");
		if (!await _db.Universes.AnyAsync(u => u.Id == universeId)) return Err(404, 2, "The requested universe does not exist.");
		var f = await _db.Favorites.FirstOrDefaultAsync(x => x.UniverseId == universeId && x.UserId == me);
		if (b.isFavorited && f == null) _db.Favorites.Add(new Database.Models.GameFavorite { UniverseId = universeId, UserId = me.Value, Created = DateTime.UtcNow });
		if (!b.isFavorited && f != null) _db.Favorites.Remove(f);
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Get the favorites count of the a specific game.
	/// </summary>
	[HttpGet("/v1/games/{universeId}/favorites/count")]
	public async Task<IActionResult> FavoriteCount(long universeId) =>
		Ok(new { favoritesCount = await _db.Favorites.CountAsync(f => f.UniverseId == universeId) });

	private async Task<object> V2RowAsync(Database.Models.Universe u) => new
	{
		id = u.Id, name = u.Name, description = u.Description,
		creator = new { id = u.CreatorId, type = u.CreatorType },
		rootPlace = new { id = u.RootPlaceId, type = "Place" },
		created = Stamp(u.Created), updated = Stamp(u.Updated), placeVisits = u.Visits
	};

	private async Task<IActionResult> CreatorGamesAsync(string type, long id, string? cursor, int? limit, string? sortOrder)
	{
		var me = await MeAsync();
		var take = limit is 10 or 25 or 50 or 100 ? limit.Value : 10;
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var q = _db.Universes.Where(u => u.CreatorType == type && u.CreatorId == id && (u.IsActive || (type == "User" && me == id)));
		var asc = string.Equals(sortOrder, "Asc", StringComparison.OrdinalIgnoreCase);
		q = asc ? q.Where(u => u.Id > after).OrderBy(u => u.Id) : q.Where(u => after == 0 || u.Id < after).OrderByDescending(u => u.Id);
		var rows = await q.Take(take + 1).ToListAsync();
		var data = new List<object>();
		foreach (var u in rows.Take(take)) data.Add(await V2RowAsync(u));
		return Ok(new { previousPageCursor = (string?)null, nextPageCursor = rows.Count > take ? rows[take - 1].Id.ToString() : null, data });
	}

	/// <summary>
	/// Gets a user's games.
	/// </summary>
	[HttpGet("/v2/users/{userId}/games")]
	public Task<IActionResult> UserGames(long userId, [FromQuery] string? cursor, [FromQuery] int? limit, [FromQuery] string? sortOrder) =>
		CreatorGamesAsync("User", userId, cursor, limit, sortOrder);

	/// <summary>
	/// Gets a group's games.
	/// </summary>
	[HttpGet("/v2/groups/{groupId}/games")]
	[HttpGet("/v2/groups/{groupId}/gamesV2")]
	public Task<IActionResult> GroupGames(long groupId, [FromQuery] string? cursor, [FromQuery] int? limit, [FromQuery] string? sortOrder) =>
		CreatorGamesAsync("Group", groupId, cursor, limit, sortOrder);

	/// <summary>
	/// Gets a user's favorite games.
	/// </summary>
	[HttpGet("/v2/users/{userId}/favorite/games")]
	public async Task<IActionResult> FavoriteGames(long userId, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		var take = limit is 10 or 25 or 50 or 100 ? limit.Value : 10;
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var favs = await _db.Favorites.Where(f => f.UserId == userId && (after == 0 || f.Id < after)).OrderByDescending(f => f.Id).Take(take + 1).ToListAsync();
		var data = new List<object>();
		foreach (var f in favs.Take(take))
		{
			var u = await _db.Universes.FindAsync(f.UniverseId);
			if (u != null && u.IsActive) data.Add(await V2RowAsync(u));
		}
		return Ok(new { previousPageCursor = (string?)null, nextPageCursor = favs.Count > take ? favs[take - 1].Id.ToString() : null, data });
	}

	/// <summary>
	/// Home page spotlight cards (app). Roblox filled these with events/sponsored games, nothing runs them here.
	/// </summary>
	[HttpGet("/v1/games/list-spotlight")]
	public IActionResult Spotlight() => Ok(new { data = Array.Empty<object>() });

	/// <summary>
	/// Whether the viewer can manage a game (owner or group role with ManageGroupGames), the game page owner menu uses it.
	/// canEdit is true for managers and for team create collaborators while team create is on: they get Edit in Studio only.
	/// </summary>
	[HttpGet("/v1/universes/{universeId:long}/can-manage")]
	public async Task<IActionResult> CanManage(long universeId)
	{
		var me = await MeAsync();
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == universeId);
		var manage = me != null && u != null && await Access.CanManageAsync(me.Value, u);
		var edit = manage || (me != null && u != null && await Access.IsCollaboratorAsync(me.Value, u));
		return Ok(new { canManage = manage, canEdit = edit });
	}

	/// <summary>
	/// Game social links (app game details). Games here have none set.
	/// </summary>
	[HttpGet("/v1/games/{universeId:long}/social-links/list")]
	public async Task<IActionResult> SocialLinks(long universeId)
	{
		if (!await _db.Universes.AnyAsync(x => x.Id == universeId))
			return BadRequest(new { errors = new[] { new { code = 1, message = "The universe's root place is invalid." } } });
		return Ok(new { data = Array.Empty<object>() });
	}
}
