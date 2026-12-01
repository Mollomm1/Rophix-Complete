using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Roblox.Games.Database;
using M = Roblox.Games.Database.Models;

namespace Roblox.Games.Controllers.Internal;

/// <summary>
/// Admin game importer: a public roblox game's universe, places, passes, products and thumbnails under their roblox ids,
/// so scripts that hardcode them keep working. No place files, the owner uploads those.
/// </summary>
[ApiController]
public class GameImportController : ControllerBase
{
	private static readonly string[] Genres = { "All", "Adventure", "Building", "Comedy", "Fighting", "FPS", "Horror", "Medieval", "Military", "Naval", "RPG", "SciFi", "Sports", "TownAndCity", "Western" };
	private static readonly string[] AvatarTypes = { "MorphToR6", "MorphToR15", "PlayerChoice" };

	private readonly AppDbContext _db;
	private readonly string _key;

	public GameImportController(AppDbContext db, IConfiguration config)
	{
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) &&
		string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	private static ObjectResult Err(int status, int code, string msg) => new(new { errors = new[] { new { code, message = msg } } }) { StatusCode = status };

	public class ImportPlace
	{
		public long id { get; set; }
		public string? name { get; set; }
		public string? description { get; set; }
	}

	public class ImportPass
	{
		public long id { get; set; }
		public long productId { get; set; }
		public string? name { get; set; }
		public string? description { get; set; }
		public long iconImageAssetId { get; set; }
		public long price { get; set; }
		public bool isForSale { get; set; }
	}

	public class ImportProduct
	{
		public long id { get; set; } // roblox DeveloperProductId
		public long productId { get; set; } // what scripts pass to PromptProductPurchase
		public string? name { get; set; }
		public string? description { get; set; }
		public long iconImageAssetId { get; set; }
		public long price { get; set; }
	}

	public class ImportBody
	{
		public long universeId { get; set; }
		public long rootPlaceId { get; set; }
		public string? name { get; set; }
		public string? description { get; set; }
		public string? creatorType { get; set; }
		public long creatorId { get; set; }
		public int maxPlayers { get; set; }
		public string? genre { get; set; }
		public string? avatarType { get; set; }
		public bool copyingAllowed { get; set; }
		public long iconImageId { get; set; }
		public List<ImportPlace> places { get; set; } = new();
		public List<ImportPass> gamePasses { get; set; } = new();
		public List<ImportProduct> developerProducts { get; set; } = new();
		public List<long> media { get; set; } = new();
	}

	private static string Cut(string? s, int max) => (s ?? "").Length > max ? s![..max] : s ?? "";

	/// <summary>
	/// Creates a universe from a roblox game, keeping roblox ids. Private until the owner uploads the place files.
	/// </summary>
	/// <response code="400">1: A universe id, root place and places are required.</response>
	/// <response code="403">0: Invalid access key</response>
	/// <response code="409">2: Universe already here. 3: Place ids already used.</response>
	[HttpPost("/i1/import/universe")]
	public async Task<IActionResult> Import([FromBody] ImportBody b)
	{
		if (!KeyOk()) return Err(403, 0, "Invalid access key");
		if (b.universeId <= 0 || b.rootPlaceId <= 0 || b.creatorId <= 0 || !b.places.Any(p => p.id == b.rootPlaceId))
			return Err(400, 1, "A universe id, root place and places are required.");
		if (await _db.Universes.AnyAsync(u => u.Id == b.universeId))
			return Err(409, 2, "Universe " + b.universeId + " is already here.");
		var placeIds = b.places.Select(p => p.id).Distinct().ToList();
		var takenPlaces = await _db.Places.Where(p => placeIds.Contains(p.Id)).Select(p => p.Id).ToListAsync();
		if (takenPlaces.Count > 0)
			return Err(409, 3, "Place ids already used: " + string.Join(", ", takenPlaces) + ".");

		var skipped = new List<string>();
		var now = DateTime.UtcNow;
		var creatorType = b.creatorType == "Group" ? "Group" : "User";
		await using var tx = await _db.Database.BeginTransactionAsync();

		// explicit ids push identity counters up, put each back after so local creates continue where they were
		var tables = new[] { "Universes", "Products", "Passes", "DeveloperProducts" };
		var seeds = new Dictionary<string, long?>();
		foreach (var t in tables) seeds[t] = await IdentAsync(t);

		await WithIdentityInsert("Universes", () =>
		{
			_db.Universes.Add(new M.Universe
			{
				Id = b.universeId, Name = Cut(b.name, 50), Description = Cut(b.description, 1000),
				CreatorId = b.creatorId, CreatorType = creatorType, RootPlaceId = b.rootPlaceId,
				IsActive = false, // no place file yet
				Genre = Genres.Contains(b.genre) ? b.genre! : "All",
				AvatarType = AvatarTypes.Contains(b.avatarType) ? b.avatarType! : "MorphToR15",
				IsCopyingAllowed = b.copyingAllowed, IconImageId = b.iconImageId,
				Created = now, Updated = now
			});
			return _db.SaveChangesAsync();
		});

		var maxPlayers = Math.Clamp(b.maxPlayers, 1, 100);
		foreach (var p in b.places.DistinctBy(p => p.id))
			_db.Places.Add(new M.Place
			{
				Id = p.id, UniverseId = b.universeId, Name = Cut(p.name, 50), Description = Cut(p.description, 1000),
				MaxPlayers = maxPlayers, Created = now, Updated = now
			});
		await _db.SaveChangesAsync();

		// passes and products keep both roblox ids, anything already taken here is skipped (never overwritten)
		var passIds = b.gamePasses.Select(x => x.id).ToList();
		var productIds = b.gamePasses.Select(x => x.productId).Concat(b.developerProducts.Select(x => x.productId)).ToList();
		var devIds = b.developerProducts.Select(x => x.id).ToList();
		var takenPass = (await _db.GamePasses.Where(x => passIds.Contains(x.Id)).Select(x => x.Id).ToListAsync()).ToHashSet();
		var takenProduct = (await _db.Products.Where(x => productIds.Contains(x.Id)).Select(x => x.Id).ToListAsync()).ToHashSet();
		var takenDev = (await _db.DeveloperProducts.Where(x => devIds.Contains(x.Id)).Select(x => x.Id).ToListAsync()).ToHashSet();
		var usedProducts = new HashSet<long>();

		var passes = new List<ImportPass>();
		foreach (var x in b.gamePasses)
		{
			if (x.id <= 0 || x.productId <= 0) { skipped.Add("pass " + x.id + ": missing ids"); continue; }
			if (takenPass.Contains(x.id) || takenProduct.Contains(x.productId) || !usedProducts.Add(x.productId)) { skipped.Add("pass " + x.id + ": id already used"); continue; }
			takenPass.Add(x.id);
			passes.Add(x);
		}
		var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var products = new List<ImportProduct>();
		foreach (var x in b.developerProducts)
		{
			var name = Cut(x.name, 50).Trim();
			if (x.id <= 0 || x.productId <= 0 || name.Length == 0) { skipped.Add("product " + x.productId + ": missing ids or name"); continue; }
			if (takenDev.Contains(x.id) || takenProduct.Contains(x.productId) || !usedProducts.Add(x.productId)) { skipped.Add("product " + x.productId + ": id already used"); continue; }
			if (!names.Add(name)) { skipped.Add("product " + x.productId + ": duplicate name"); continue; }
			takenDev.Add(x.id);
			products.Add(x);
		}

		await WithIdentityInsert("Products", () =>
		{
			foreach (var x in passes) _db.Products.Add(new M.Product { Id = x.productId, Kind = "GamePass", TargetId = x.id });
			foreach (var x in products) _db.Products.Add(new M.Product { Id = x.productId, Kind = "DeveloperProduct", TargetId = x.id });
			return _db.SaveChangesAsync();
		});
		await WithIdentityInsert("Passes", () =>
		{
			foreach (var x in passes)
				_db.GamePasses.Add(new M.GamePass
				{
					Id = x.id, ProductId = x.productId, UniverseId = b.universeId, Name = Cut(x.name, 50), Description = Cut(x.description, 1000),
					IconImageAssetId = x.iconImageAssetId, Price = Math.Max(0, x.price), IsForSale = x.isForSale, Created = now, Updated = now
				});
			return _db.SaveChangesAsync();
		});
		await WithIdentityInsert("DeveloperProducts", () =>
		{
			foreach (var x in products)
				_db.DeveloperProducts.Add(new M.DeveloperProduct
				{
					Id = x.id, ProductId = x.productId, UniverseId = b.universeId, Name = Cut(x.name, 50).Trim(), Description = Cut(x.description, 1000),
					IconImageAssetId = x.iconImageAssetId, PriceInRobux = Math.Max(0, x.price), Created = now, Updated = now
				});
			return _db.SaveChangesAsync();
		});

		// the owner gets their own passes, like creating one here does
		if (creatorType == "User")
			foreach (var x in passes) _db.PassOwners.Add(new M.GamePassOwnership { GamePassId = x.id, UserId = b.creatorId, Created = now });
		var order = 0;
		foreach (var imageId in b.media.Where(i => i > 0).Distinct())
			_db.Media.Add(new M.GameMedia { UniverseId = b.universeId, AssetTypeId = 1, ImageId = imageId, SortOrder = order++, Created = now });
		await _db.SaveChangesAsync();

		foreach (var t in tables)
			if (seeds[t] is long s) await _db.Database.ExecuteSqlRawAsync("DBCC CHECKIDENT ('[" + t + "]', RESEED, " + s + ") WITH NO_INFOMSGS");
		await tx.CommitAsync();

		return Ok(new
		{
			universeId = b.universeId, rootPlaceId = b.rootPlaceId, places = placeIds.Count,
			gamePasses = passes.Count, developerProducts = products.Count, media = order, skipped
		});
	}

	private async Task<long?> IdentAsync(string table)
	{
		var c = _db.Database.GetDbConnection();
		await using var cmd = c.CreateCommand();
		cmd.CommandText = "SELECT CAST(IDENT_CURRENT('" + table + "') AS bigint)";
		cmd.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();
		var v = await cmd.ExecuteScalarAsync();
		return v is long l ? l : null;
	}

	// only one table per session can take explicit identity values at a time
	private async Task WithIdentityInsert(string table, Func<Task> work)
	{
		await _db.Database.ExecuteSqlRawAsync("SET IDENTITY_INSERT [" + table + "] ON");
		try { await work(); }
		finally { await _db.Database.ExecuteSqlRawAsync("SET IDENTITY_INSERT [" + table + "] OFF"); }
	}
}
