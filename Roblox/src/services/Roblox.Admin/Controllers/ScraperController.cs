using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Roblox scraper: scans a roblox catalog search and imports what we don't list yet (Services/RobloxScraper.cs).
/// </summary>
public class ScraperController : AdminBase
{
	private readonly RobloxScraper _scraper;
	private readonly ImportJobs _jobs;

	public ScraperController(RobloxScraper scraper, ImportJobs jobs)
	{
		_scraper = scraper;
		_jobs = jobs;
	}

	public const int PageSize = 100;

	private static object View(RobloxScraper.Scan s, List<RobloxScraper.Entry>? items = null, int page = 0)
	{
		int count;
		lock (s.New) count = s.New.Count;
		return new
		{
			id = s.Id, url = s.Url, state = s.State, pages = s.Pages, queries = s.Queries, unreached = s.Unreached, found = s.Found, tooNew = s.TooNew, listed = s.Listed, newCount = count,
			error = s.Error, created = s.Created, finished = s.Finished, startedBy = s.StartedBy, importJobId = s.ImportJobId,
			decision = s.Decision, decidedBy = s.DecidedBy, removed = s.Removed, pageLimit = s.PageLimit, page, pageSize = PageSize,
			items = items?.Select(e => new { id = e.Id, kind = e.Kind, name = e.Name, assetType = e.AssetType, bundleType = e.BundleType, price = e.Price, created = e.Created })
		};
	}

	public class ScanBody
	{
		public string? url { get; set; } // a pasted catalog link wins over the fields
		public string? taxonomy { get; set; }
		public string? creator { get; set; }
		public string? keyword { get; set; }
		public int sortType { get; set; }
		public int? sortAggregation { get; set; }
		public string? currency { get; set; }
		public long? minPrice { get; set; }
		public long? maxPrice { get; set; }
		public bool limitedOnly { get; set; }
		public int? maxPages { get; set; } // stop after this many pages (120 items each), empty = no limit
	}

	/// <summary>
	/// Roblox's catalog categories that hold anything a 2021 client can use, for the search form.
	/// </summary>
	[HttpGet("scraper/categories")]
	[Perm("catalog.scrape")]
	public async Task<IActionResult> Categories(CancellationToken ct)
	{
		try { return Ok(new { data = await _scraper.CategoriesAsync(ct) }); }
		catch (Exception) { return Ok(new { data = Array.Empty<object>() }); } // roblox down: the form still works with All
	}

	[HttpPost("scraper/scans")]
	[Perm("catalog.scrape")]
	public IActionResult Start([FromBody] ScanBody b)
	{
		var url = (b.url ?? "").Trim();
		if (url.Length == 0)
		{
			if (b.minPrice > b.maxPrice) return Bad("The lowest price is above the highest.");
			url = RobloxScraper.Link(new RobloxScraper.Search
			{
				Taxonomy = b.taxonomy, Creator = b.creator, Keyword = b.keyword, SortType = b.sortType, SortAggregation = b.sortAggregation,
				Currency = b.currency is "free" or "any" ? b.currency : "robux", MinPrice = b.minPrice, MaxPrice = b.maxPrice, LimitedOnly = b.limitedOnly
			});
		}
		if (RobloxScraper.Query(url) == null) return Bad("Paste a link to a Roblox catalog search.");
		var s = _scraper.Start(url, AdminId, b.maxPages ?? 0);
		AuditTarget("scrape", s.Id);
		return Ok(View(s));
	}

	[HttpGet("scraper/scans")]
	[Perm("catalog.scrape")]
	public IActionResult List() => Ok(new { data = _scraper.All.Select(s => View(s)) });

	[HttpGet("scraper/scans/{id}")]
	[Perm("catalog.scrape")]
	public async Task<IActionResult> Get(string id, [FromQuery] int page, CancellationToken ct)
	{
		var s = _scraper.Get(id);
		if (s == null) return Missing("No scan with that id.");
		List<RobloxScraper.Entry> items;
		lock (s.New) items = s.New.Skip(Math.Max(0, page) * PageSize).Take(PageSize).ToList();
		await _scraper.ResolveThumbsAsync(items, ct); // one lookup a page, the pictures come through Thumb below
		return Ok(View(s, items, Math.Max(0, page)));
	}

	/// <summary>
	/// A review list picture, fetched from roblox's cdn here (the panel only loads its own images).
	/// </summary>
	[HttpGet("scraper/thumb/{kind}/{id:long}")]
	[Perm("catalog.scrape")]
	public async Task<IActionResult> Thumb(string kind, long id, CancellationToken ct)
	{
		if (kind is not ("Asset" or "Bundle")) return NotFound();
		var b = await _scraper.ThumbAsync(kind, id, ct);
		if (b == null) return NotFound();
		Response.Headers.CacheControl = "private, max-age=86400";
		return File(b, "image/png");
	}

	/// <summary>
	/// Drops the whole list, nothing gets imported.
	/// </summary>
	[HttpPost("scraper/scans/{id}/reject")]
	[Perm("catalog.scrape")]
	public IActionResult Reject(string id)
	{
		var s = _scraper.Get(id);
		if (s == null) return Missing("No scan with that id.");
		if (s.Decision != null) return Bad("This scan was reviewed already.");
		if (s.State == "Running") return Bad("Wait for the scan to finish.");
		s.Decision = "Rejected";
		s.DecidedBy = AdminId;
		AuditTarget("scrape", s.Id);
		return Ok(View(s));
	}

	[HttpPost("scraper/scans/{id}/cancel")]
	[Perm("catalog.scrape")]
	public IActionResult Cancel(string id) => _scraper.Cancel(id) ? Ok(new { }) : Bad("The scan is not running.");

	public class ImportBody
	{
		public bool forSale { get; set; } = true;
		public List<string>? remove { get; set; } // "Asset:123", "Bundle:45": left out
	}

	/// <summary>
	/// Approves the list: everything but what was picked for removal gets imported and listed at its roblox price.
	/// </summary>
	[HttpPost("scraper/scans/{id}/approve")]
	[Perm("catalog.scrape")]
	public IActionResult Import(string id, [FromBody] ImportBody b)
	{
		var s = _scraper.Get(id);
		if (s == null) return Missing("No scan with that id.");
		if (s.State != "Done") return Bad("Wait for the scan to finish.");
		if (s.Decision != null) return Bad("This scan was reviewed already.");
		var remove = new HashSet<string>(b.remove ?? new(), StringComparer.Ordinal);
		List<RobloxScraper.Entry> items;
		lock (s.New) items = s.New.Where(e => !remove.Contains(e.Kind + ":" + e.Id)).ToList();
		if (items.Count == 0) return Bad("Nothing new to import.");
		s.Decision = "Approved";
		s.DecidedBy = AdminId;
		lock (s.New) s.Removed = s.New.Count - items.Count;
		var job = _jobs.Start(items.Where(e => e.Kind == "Asset").Select(e => e.Id).ToList(),
			new RobloxImporter.Options { List = true, ForSale = b.forSale, Price = null, Recursive = true, Prerender = true },
			AdminId, items.Where(e => e.Kind == "Bundle").Select(e => e.Id).ToList());
		s.ImportJobId = job.Id;
		AuditTarget("import", job.Id);
		return Ok(new { jobId = job.Id, assets = job.AssetIds.Count, bundles = job.BundleIds.Count, removed = s.Removed });
	}
}
