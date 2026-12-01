using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Gifts page: at the open time the gift item gets a new version (same asset id, so every copy anyone owns or wears
/// changes at once) from a Roblox item imported for it or a file uploaded for it, optionally under a new name and
/// description. The gift can be any item on the site, or imported from Roblox here.
/// Catalog keeps and opens them (Roblox.Catalog GiftsController / GiftOpener); the next version is hidden from every
/// public api until then.
/// </summary>
public class GiftsController : AdminBase
{
	private readonly Internal _i;
	private readonly ImportJobs _jobs;
	private readonly IConfiguration _config;

	public GiftsController(Internal i, ImportJobs jobs, IConfiguration config)
	{
		_i = i;
		_jobs = jobs;
		_config = config;
	}

	[HttpGet("gifts")]
	[Perm("catalog.view", "catalog.edit")]
	public async Task<IActionResult> List() => Pass(await _i.GetAsync("catalog", "/i1/gifts"));

	public class CreateForm
	{
		public string? gift { get; set; } // id or link of the gift item
		public bool importGift { get; set; } // not on the site yet: import it from roblox
		public bool giftForSale { get; set; } = true; // imported gift: listed for sale
		public int? giftPrice { get; set; } // imported gift: null keeps the roblox price
		public string? sourceKind { get; set; } // Roblox or Upload: where the next version comes from
		public string? robloxItem { get; set; } // Roblox: id or link of the item whose content it gets
		public IFormFile? file { get; set; } // Upload: the new content (.rbxm / .rbxmx)
		public int? assetTypeId { get; set; } // Upload: what kind of item it opens as (a gear gift can open into a hat), default the gift's
		public string? name { get; set; } // name once opened, empty keeps it
		public string? description { get; set; }
		public bool useRobloxInfo { get; set; } // Roblox: name/description of the roblox item when not set above
		public DateTime? opensAt { get; set; }
	}

	private static long? OneAsset(string? text)
	{
		var p = RobloxLinks.Parse(text);
		return p.Unreadable.Count == 0 && p.Bundles.Count == 0 && p.Assets.Count == 1 ? p.Assets[0] : null;
	}

	private async Task<int?> StoredTypeAsync(long id)
	{
		var r = await _i.GetAsync("assetdelivery", "/i1/assets/" + id);
		return r.Ok && r.Body is { } b ? b.GetProperty("assetTypeId").GetInt32() : null;
	}

	/// <summary>
	/// Makes a gift. Multipart form (the upload carries a file), see CreateForm.
	/// </summary>
	[HttpPost("gifts")]
	[Perm("catalog.edit")]
	[RequestSizeLimit(100_000_000)]
	public async Task<IActionResult> Create([FromForm] CreateForm f)
	{
		var gift = OneAsset(f.gift);
		if (gift == null) return Bad("Enter one gift item id or link.");
		if (f.opensAt == null) return Bad("Set an open time.");
		var upload = f.sourceKind == "Upload";
		var imports = new List<long>();

		var giftType = await StoredTypeAsync(gift.Value);
		if (giftType == null)
		{
			if (!f.importGift) return Bad("Asset " + gift + " isn't on the site. Upload or import it, or tick Import from Roblox.");
			imports.Add(gift.Value);
		}

		long source;
		if (upload)
		{
			if (f.file == null || f.file.Length == 0) return Bad("Choose the file for the next version.");
			var type = f.assetTypeId is > 0 ? f.assetTypeId : giftType;
			if (type == null) return Bad("Pick what kind of item the next version is.");
			using var ms = new MemoryStream();
			await f.file.CopyToAsync(ms);
			var bytes = ms.ToArray();
			// same rewrite as uploads and imports
			try { bytes = AssetPatcher.Patch(bytes, new HashSet<long>()); } catch (Exception e) { return Bad("Could not read file: " + e.Message); }
			var stored = await _i.CallAsync("assetdelivery", "POST", "/i1/assets", new
			{
				name = string.IsNullOrWhiteSpace(f.name) ? Path.GetFileNameWithoutExtension(f.file.FileName) : f.name.Trim(),
				assetTypeId = type,
				creatorId = _config.GetValue("Importer:CreatorId", 1L),
				contentBase64 = Convert.ToBase64String(bytes),
				isUnlisted = true,
				approved = true,
				prerender = false // drawn when the gift opens, under the gift's id
			}, TimeSpan.FromMinutes(2));
			if (!stored.Ok || stored.Body is not { } sb) return Pass(stored);
			source = sb.GetProperty("assetId").GetInt64();
		}
		else
		{
			var r = OneAsset(f.robloxItem);
			if (r == null) return Bad("Enter one Roblox item id or link for the next version.");
			source = r.Value;
			if (source == gift) return Bad("The gift and its next version must be different items.");
			if (await StoredTypeAsync(source) == null) imports.Add(source);
		}
		if (imports.Count > 0 && !Can("assets.import")) return Forbidden("You don't have permission to import from Roblox.");

		// the gift first: catalog hides the next version from this moment, so an import lists it already hidden
		var res = await _i.PostAsync("catalog", "/i1/gifts", new
		{
			giftAssetId = gift, sourceAssetId = source, sourceKind = upload ? "Upload" : "Roblox",
			newName = f.name, newDescription = f.description, useSourceInfo = !upload && f.useRobloxInfo,
			opensAt = f.opensAt, createdBy = AdminId, pending = imports
		});
		if (!res.Ok) return Pass(res);
		var giftId = res.Body is { } body && body.TryGetProperty("id", out var idv) ? idv.GetInt64() : 0;
		AuditTarget("gift", giftId);

		var jobs = new List<string>();
		if (imports.Contains(gift.Value))
			jobs.Add(_jobs.Start(new List<long> { gift.Value }, new RobloxImporter.Options
			{
				List = true, ForSale = f.giftForSale, Price = f.giftPrice is >= 0 ? f.giftPrice : null, Recursive = true, Prerender = true
			}, AdminId).Id);
		if (imports.Contains(source))
			jobs.Add(_jobs.Start(new List<long> { source }, new RobloxImporter.Options
			{
				List = true, ForSale = false, Recursive = true, Prerender = false // listed (hidden) for its name and description
			}, AdminId).Id);
		Audit(new { gift, source, kind = upload ? "Upload" : "Roblox", opensAt = f.opensAt, imported = imports, jobs });
		return Ok(new { gift = res.Body, importJobs = jobs });
	}

	public class EditBody
	{
		public DateTime? opensAt { get; set; }
		public string? name { get; set; } // "" clears
		public string? description { get; set; } // "" clears
		public bool? useRobloxInfo { get; set; }
	}

	/// <summary>
	/// Changes the open time, name or description of a gift that hasn't opened yet.
	/// </summary>
	[HttpPatch("gifts/{id:long}")]
	[Perm("catalog.edit")]
	public async Task<IActionResult> Edit(long id, [FromBody] EditBody b)
	{
		AuditTarget("gift", id);
		Audit(b);
		return Pass(await _i.CallAsync("catalog", "PATCH", "/i1/gifts/" + id,
			new { opensAt = b.opensAt, newName = b.name, newDescription = b.description, useSourceInfo = b.useRobloxInfo }));
	}

	/// <summary>
	/// Opens a gift now: the gift item gets its next version within a few seconds.
	/// </summary>
	[HttpPost("gifts/{id:long}/open")]
	[Perm("catalog.edit")]
	public async Task<IActionResult> OpenNow(long id)
	{
		AuditTarget("gift", id);
		return Pass(await _i.PostAsync("catalog", "/i1/gifts/" + id + "/open", null));
	}

	/// <summary>
	/// Removes a gift that hasn't opened. Its next version stops being hidden (an upload stays unlisted).
	/// </summary>
	[HttpDelete("gifts/{id:long}")]
	[Perm("catalog.edit")]
	public async Task<IActionResult> Delete(long id)
	{
		AuditTarget("gift", id);
		return Pass(await _i.CallAsync("catalog", "DELETE", "/i1/gifts/" + id));
	}
}
