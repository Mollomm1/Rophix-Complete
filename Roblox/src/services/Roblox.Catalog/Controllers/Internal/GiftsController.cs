using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Catalog.Database;
using Roblox.Catalog.Services;

namespace Roblox.Catalog.Controllers;

/// <summary>
/// Gifts for the admin panel (a gift item, the source of its next version, the open time, open early) and the hidden
/// list the other services read (Roblox.ServiceDiscovery.HiddenAssets).
/// </summary>
[ApiController]
public class GiftsController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly GiftCalls _calls;
	private readonly string _key;

	public GiftsController(AppDbContext db, GiftCalls calls, IConfiguration config)
	{
		_db = db;
		_calls = calls;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) &&
		string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	private static IActionResult Key() => new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };
	private static IActionResult Bad(int code, string message) => new BadRequestObjectResult(new { errors = new[] { new { code, message } } });

	/// <summary>
	/// Asset ids no public endpoint may show yet (sources of unopened gifts).
	/// </summary>
	[HttpGet("/i1/gifts/hidden")]
	public async Task<IActionResult> Hidden()
	{
		if (!KeyOk()) return Key();
		return Ok(new { assetIds = await GiftStore.HiddenAsync(_db) });
	}

	private async Task<object> RowAsync(Database.Models.Gift g)
	{
		var ids = new[] { g.GiftAssetId, g.SourceAssetId };
		var items = await _db.Items.IgnoreQueryFilters().AsNoTracking().Where(x => ids.Contains(x.AssetId))
			.Select(x => new { x.AssetId, x.Name, x.IsForSale, x.AssetTypeId }).ToListAsync();
		async Task<object> Item(long id)
		{
			var i = items.FirstOrDefault(x => x.AssetId == id);
			string? name = i?.Name;
			int? type = i?.AssetTypeId;
			var stored = false;
			if (await _calls.TryAsync("assetdelivery", "GET", "/i1/assets/" + id, null) is { } a)
			{
				stored = true;
				name ??= a.GetProperty("name").GetString();
				type ??= a.GetProperty("assetTypeId").GetInt32();
			}
			return new { id, name, stored, isListed = i != null, isForSale = i?.IsForSale ?? false, assetTypeId = type };
		}
		return new
		{
			id = g.Id, gift = await Item(g.GiftAssetId), source = await Item(g.SourceAssetId), sourceKind = g.SourceKind,
			newName = g.NewName, newDescription = g.NewDescription, useSourceInfo = g.UseSourceInfo,
			opensAt = g.OpensAt, status = g.Status, openedAt = g.OpenedAt, claimedAt = g.ClaimedAt, attempts = g.Attempts, lastError = g.LastError,
			publishedVersion = g.PublishedVersion, avatarsUpdated = g.AvatarsUpdated, createdBy = g.CreatedBy, created = g.Created, updated = g.Updated
		};
	}

	/// <summary>
	/// Every gift, unopened first.
	/// </summary>
	[HttpGet("/i1/gifts")]
	public async Task<IActionResult> List()
	{
		if (!KeyOk()) return Key();
		var rows = await _db.Gifts.AsNoTracking().OrderBy(g => g.Status == GiftStore.Opened).ThenBy(g => g.OpensAt).Take(500).ToListAsync();
		var data = new List<object>();
		foreach (var g in rows) data.Add(await RowAsync(g));
		return Ok(new { data });
	}

	[HttpGet("/i1/gifts/{id:long}")]
	public async Task<IActionResult> Get(long id)
	{
		if (!KeyOk()) return Key();
		var g = await _db.Gifts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
		return g == null ? NotFound() : Ok(await RowAsync(g));
	}

	public class CreateBody
	{
		public long giftAssetId { get; set; }
		public long sourceAssetId { get; set; }
		public string? sourceKind { get; set; } // Roblox or Upload
		public string? newName { get; set; }
		public string? newDescription { get; set; }
		public bool useSourceInfo { get; set; }
		public DateTime opensAt { get; set; }
		public long createdBy { get; set; }
		public List<long>? pending { get; set; } // being imported right now (admin started the job), not stored yet
	}

	private static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : DateTime.SpecifyKind(d, DateTimeKind.Utc);
	private static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > max ? s.Trim()[..max] : s.Trim();

	/// <summary>
	/// Makes a gift: at opensAt the gift item gets the source asset's content as a new version. The source is hidden
	/// (and off sale) from now on.
	/// </summary>
	/// <response code="400">1: bad ids, 2: already part of a gift, 3: not stored here</response>
	[HttpPost("/i1/gifts")]
	public async Task<IActionResult> Create([FromBody] CreateBody b)
	{
		if (!KeyOk()) return Key();
		if (b.giftAssetId <= 0 || b.sourceAssetId <= 0 || b.giftAssetId == b.sourceAssetId)
			return Bad(1, "The gift and its next version must be different items.");
		var ids = new[] { b.giftAssetId, b.sourceAssetId };
		if (await _db.Gifts.AnyAsync(g => g.Status != GiftStore.Opened && (ids.Contains(g.GiftAssetId) || ids.Contains(g.SourceAssetId)))
			|| await _db.Gifts.AnyAsync(g => g.SourceAssetId == b.sourceAssetId || g.GiftAssetId == b.sourceAssetId))
			return Bad(2, "One of these items is already part of a gift that hasn't opened.");
		foreach (var id in ids)
		{
			// stored here (uploaded or imported), unless the admin is importing it now
			if (b.pending != null && b.pending.Contains(id)) continue;
			if (await _calls.TryAsync("assetdelivery", "GET", "/i1/assets/" + id, null) == null)
				return Bad(3, "Asset " + id + " isn't on the site. Upload or import it, or tick Import from Roblox.");
		}
		// the types may differ: the gift opens as the next version's kind of item (a gear into a hat)
		var now = DateTime.UtcNow;
		var g = new Database.Models.Gift
		{
			GiftAssetId = b.giftAssetId, SourceAssetId = b.sourceAssetId, SourceKind = b.sourceKind == "Upload" ? "Upload" : "Roblox",
			NewName = Clean(b.newName, 200), NewDescription = Clean(b.newDescription, 4000), UseSourceInfo = b.useSourceInfo,
			OpensAt = Utc(b.opensAt), Status = GiftStore.Scheduled, CreatedBy = b.createdBy, Created = now, Updated = now
		};
		_db.Gifts.Add(g);
		try { await _db.SaveChangesAsync(); }
		catch (DbUpdateException) { return Bad(2, "One of these items is already part of a gift that hasn't opened."); } // unique index, a double click
		// nobody buys the next version on its own
		await _db.Items.IgnoreQueryFilters().Where(x => x.AssetId == b.sourceAssetId)
			.ExecuteUpdateAsync(s => s.SetProperty(x => x.IsForSale, false).SetProperty(x => x.Updated, now));
		GiftStore.Forget();
		GiftOpener.Poke(); // an open time in the past opens right away
		return Ok(await RowAsync(g));
	}

	public class PatchBody
	{
		public DateTime? opensAt { get; set; }
		public string? newName { get; set; } // "" clears
		public string? newDescription { get; set; } // "" clears
		public bool? useSourceInfo { get; set; }
	}

	/// <summary>
	/// Changes the open time, name or description of a gift that hasn't opened.
	/// </summary>
	/// <response code="400">4: already opening or opened</response>
	[HttpPatch("/i1/gifts/{id:long}")]
	public async Task<IActionResult> Patch(long id, [FromBody] PatchBody b)
	{
		if (!KeyOk()) return Key();
		var g = await _db.Gifts.FirstOrDefaultAsync(x => x.Id == id);
		if (g == null) return NotFound();
		if (b.opensAt != null) g.OpensAt = Utc(b.opensAt.Value);
		if (b.newName != null) g.NewName = Clean(b.newName, 200);
		if (b.newDescription != null) g.NewDescription = Clean(b.newDescription, 4000);
		if (b.useSourceInfo != null) g.UseSourceInfo = b.useSourceInfo.Value;
		g.Updated = DateTime.UtcNow;
		// only while Scheduled: the opener may have claimed it since we read it
		var n = await _db.Gifts.Where(x => x.Id == id && x.Status == GiftStore.Scheduled).ExecuteUpdateAsync(s => s
			.SetProperty(x => x.OpensAt, g.OpensAt).SetProperty(x => x.NewName, g.NewName).SetProperty(x => x.NewDescription, g.NewDescription)
			.SetProperty(x => x.UseSourceInfo, g.UseSourceInfo).SetProperty(x => x.Updated, g.Updated));
		if (n == 0) return Bad(4, "This gift is already opening or open.");
		GiftOpener.Poke();
		return Ok(await RowAsync(await _db.Gifts.AsNoTracking().FirstAsync(x => x.Id == id)));
	}

	/// <summary>
	/// Opens a gift now (the opener picks it up within seconds, on whichever catalog claims it).
	/// </summary>
	[HttpPost("/i1/gifts/{id:long}/open")]
	public async Task<IActionResult> OpenNow(long id)
	{
		if (!KeyOk()) return Key();
		var now = DateTime.UtcNow;
		var n = await _db.Gifts.Where(g => g.Id == id && g.Status == GiftStore.Scheduled)
			.ExecuteUpdateAsync(s => s.SetProperty(g => g.OpensAt, now).SetProperty(g => g.Updated, now));
		if (n == 0 && !await _db.Gifts.AnyAsync(g => g.Id == id)) return NotFound();
		// Opening after a failure (waiting to retry): go now
		if (n == 0) await _db.Gifts.Where(g => g.Id == id && g.Status == GiftStore.Opening && g.LastError != null)
			.ExecuteUpdateAsync(s => s.SetProperty(g => g.ClaimedAt, now.AddHours(-1)));
		GiftOpener.Poke();
		return Ok(await RowAsync(await _db.Gifts.AsNoTracking().FirstAsync(g => g.Id == id)));
	}

	/// <summary>
	/// Removes a gift that hasn't opened. Its source stops being hidden (still off sale).
	/// </summary>
	[HttpDelete("/i1/gifts/{id:long}")]
	public async Task<IActionResult> Delete(long id)
	{
		if (!KeyOk()) return Key();
		var n = await _db.Gifts.Where(g => g.Id == id && g.Status == GiftStore.Scheduled).ExecuteDeleteAsync();
		if (n == 0) return await _db.Gifts.AnyAsync(g => g.Id == id) ? Bad(4, "This gift is already opening or open.") : NotFound();
		GiftStore.Forget();
		return Ok(new { });
	}
}
