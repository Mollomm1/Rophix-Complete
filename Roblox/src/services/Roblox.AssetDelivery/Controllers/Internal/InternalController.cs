using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.AssetDelivery.Database;
using Roblox.AssetDelivery.Services;

namespace Roblox.AssetDelivery.Controllers;

[ApiController]
public class InternalController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly string _key;
	private readonly AssetModeration _mod;
	private readonly IStorage _storage;

	public InternalController(AppDbContext db, IConfiguration config, AssetModeration mod, IStorage storage)
	{
		_mod = mod;
		_storage = storage;
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool Open()
	{
		if (string.IsNullOrEmpty(_key)) return false;
		return string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);
	}

	private IActionResult Key() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };

	/// <summary>
	/// Imports a roblox asset through the admin importer for services that may not call admin themselves (games: template
	/// places pinned to a cutoff date, their art). cutoff = roblox's newest version by then instead of end of 2021,
	/// overwrite = replace a stored copy. Answers admin's status and import log.
	/// </summary>
	[HttpPost("/i1/assets/{assetId:long}/import")]
	public async Task<IActionResult> Import(long assetId, [FromQuery] DateTimeOffset? cutoff, [FromQuery] bool? overwrite)
	{
		if (!Open()) return Key();
		if (assetId <= 0 || assetId >= AssetDeliveryController.LocalBase) return BadRequest(new { errors = new[] { new { code = 1, message = "Not a roblox asset id." } } });
		var resolver = HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.IServiceResolver>();
		var http = HttpContext.RequestServices.GetRequiredService<IHttpClientFactory>();
		var path = "/i1/import/asset/" + assetId;
		var q = new List<string>();
		if (cutoff != null) q.Add("cutoff=" + Uri.EscapeDataString(cutoff.Value.ToString("o")));
		if (overwrite == true) q.Add("overwrite=true");
		if (q.Count > 0) path += "?" + string.Join("&", q);
		try
		{
			var svc = await resolver.GetServiceAsync("admin");
			if (svc == null || !svc.Endpoints.Any()) return StatusCode(503);
			var ep = svc.PickEndpoint();
			using var client = http.CreateClient();
			client.Timeout = TimeSpan.FromMinutes(5);
			using var req = new HttpRequestMessage(HttpMethod.Post, "http://" + ep.Host + ":" + ep.Port + path);
			req.Headers.Add("X-Internal-Key", _key);
			using var res = await client.SendAsync(req, HttpContext.RequestAborted);
			return new ContentResult { StatusCode = (int)res.StatusCode, Content = await res.Content.ReadAsStringAsync(), ContentType = "application/json" };
		}
		catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested) { throw; }
		catch { return StatusCode(503); }
	}

	/// <summary>
	/// Gets asset info.
	/// </summary>
	[HttpGet("/i1/assets/{assetId}")]
	public async Task<IActionResult> Info(long assetId)
	{
		if (!Open()) return Key();
		var a = await _db.Assets.FindAsync(assetId);
		if (a == null) return NotFound(new { errors = new[] { new { code = 0, message = "Asset not found." } } });
		return Ok(new
		{
			id = a.Id,
			name = a.Name,
			assetTypeId = a.AssetTypeId,
			creatorId = a.CreatorId,
			creatorType = a.CreatorType,
			currentVersion = a.CurrentVersion,
			isUnlisted = a.IsUnlisted,
			isLocal = a.IsLocal,
			moderationStatus = a.ModerationStatus,
			moderatedBy = a.ModeratedBy,
			moderatedAt = a.ModeratedAt,
			moderationNote = a.ModerationNote,
			alias = a.Alias,
			created = a.Created,
			updated = await _db.AssetVersions.Where(x => x.AssetId == assetId).MaxAsync(x => (DateTime?)x.Created) ?? a.Created
		});
	}

	public class RenameBody { public string? name { get; set; } public bool? isUnlisted { get; set; } }

	/// <summary>
	/// Renames an asset (configure page).
	/// </summary>
	[HttpPatch("/i1/assets/{assetId}")]
	public async Task<IActionResult> Rename(long assetId, [FromBody] RenameBody b)
	{
		if (!Open()) return Key();
		var a = await _db.Assets.FindAsync(assetId);
		if (a == null) return NotFound(new { errors = new[] { new { code = 0, message = "Asset not found." } } });
		if (!string.IsNullOrWhiteSpace(b.name)) a.Name = b.name.Trim();
		if (b.isUnlisted != null) a.IsUnlisted = b.isUnlisted.Value;
		await _db.SaveChangesAsync();
		return Ok(new { id = a.Id, name = a.Name, isUnlisted = a.IsUnlisted });
	}

	/// <summary>
	/// Lists asset versions.
	/// </summary>
	[HttpGet("/i1/assets/{assetId}/versions")]
	public async Task<IActionResult> Versions(long assetId)
	{
		if (!Open()) return Key();
		var rows = await _db.AssetVersions.Where(x => x.AssetId == assetId).OrderBy(x => x.Version).ToListAsync();
		return Ok(new
		{
			data = rows.Select(v => new
			{
				id = v.Id,
				assetId = v.AssetId,
				version = v.Version,
				contentHash = v.ContentHash,
				size = v.Size,
				created = v.Created.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ")
			}).ToList()
		});
	}

	public class RevertBody { public int version { get; set; } }

	/// <summary>
	/// Reverts to an older version: a new version with that version's content, like roblox (history is never rewritten).
	/// </summary>
	[HttpPost("/i1/assets/{assetId}/revert")]
	public async Task<IActionResult> Revert(long assetId, [FromBody] RevertBody b)
	{
		if (!Open()) return Key();
		var a = await _db.Assets.FindAsync(assetId);
		if (a == null) return NotFound(new { errors = new[] { new { code = 0, message = "Asset not found." } } });
		var old = await _db.AssetVersions.AsNoTracking().FirstOrDefaultAsync(x => x.AssetId == assetId && x.Version == b.version);
		if (old == null) return NotFound(new { errors = new[] { new { code = 1, message = "Version not found." } } });
		a.CurrentVersion++;
		var v = new Database.Models.AssetVersion
		{
			AssetId = assetId, Version = a.CurrentVersion, ContentHash = old.ContentHash, StorageKey = old.StorageKey, Size = old.Size, Created = DateTime.UtcNow
		};
		_db.AssetVersions.Add(v);
		await _db.SaveChangesAsync();
		return Ok(new { assetId, version = v.Version, versionId = v.Id, revertedFrom = b.version });
	}

	public class NewVersionBody
	{
		public string? contentBase64 { get; set; }
		public int? expectedVersion { get; set; } // compare-and-swap: refuse when someone else moved the asset meanwhile
		public bool? approved { get; set; } // admin: keep / set approved instead of sending a local asset back to review
	}

	/// <summary>
	/// Swaps an asset's content as one step: the bytes go to (content-addressed) storage first, then the new version row and
	/// the current-version bump commit in one transaction holding the asset row's update lock. Readers see either the old
	/// file or the new one, never a half state; two writers can't both get the same number. Name, type, creator and
	/// listing stay as they are.
	/// </summary>
	/// <response code="409">2: the asset is no longer at expectedVersion</response>
	[HttpPost("/i1/assets/{assetId:long}/versions")]
	public async Task<IActionResult> NewVersion(long assetId, [FromBody] NewVersionBody b)
	{
		if (!Open()) return Key();
		byte[] content;
		try { content = Convert.FromBase64String(b.contentBase64 ?? ""); } catch { content = Array.Empty<byte>(); }
		if (content.Length == 0) return BadRequest(new { errors = new[] { new { code = 1, message = "Content is required." } } });
		if (!await _db.Assets.AnyAsync(x => x.Id == assetId)) return NotFound(new { errors = new[] { new { code = 0, message = "Asset not found." } } });

		var hash = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(content)).ToLowerInvariant();
		var key = hash.Substring(0, 2) + "/" + hash.Substring(2);
		await _storage.PutAsync(key, content); // same key = same bytes, so an unused leftover is harmless

		await using var tx = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
		var a = await _db.Assets.FromSqlRaw("SELECT * FROM Assets WITH (UPDLOCK, ROWLOCK) WHERE Id = {0}", assetId).SingleAsync();
		if (b.expectedVersion != null && a.CurrentVersion != b.expectedVersion.Value)
			return Conflict(new { errors = new[] { new { code = 2, message = "Asset is at version " + a.CurrentVersion + " now, not " + b.expectedVersion + ". Reload and try again." } }, currentVersion = a.CurrentVersion });
		var top = await _db.AssetVersions.Where(x => x.AssetId == assetId).MaxAsync(x => (int?)x.Version) ?? 0;
		var previous = a.CurrentVersion;
		a.CurrentVersion = Math.Max(a.CurrentVersion, top) + 1;
		var v = new Database.Models.AssetVersion
		{
			AssetId = assetId, Version = a.CurrentVersion, ContentHash = hash, StorageKey = key, Size = content.Length, Created = DateTime.UtcNow
		};
		_db.AssetVersions.Add(v);
		if (b.approved == true) { if (a.ModerationStatus == AssetModeration.Pending) a.ModerationStatus = AssetModeration.Approved; }
		else if (a.IsLocal && _mod.StatusForUpload(a.AssetTypeId) == AssetModeration.Pending && a.ModerationStatus != AssetModeration.Rejected)
		{
			a.ModerationStatus = AssetModeration.Pending;
			a.ModeratedAt = null;
			a.ModeratedBy = null;
		}
		await _db.SaveChangesAsync();
		await tx.CommitAsync();
		return Ok(new { assetId, version = v.Version, versionId = v.Id, previousVersion = previous, hash, size = v.Size });
	}

	public class PublishBody { public string? name { get; set; } }

	/// <summary>
	/// A gift opened: the gift asset gets a new version with the source asset's current content (like a revert, history
	/// stays) and the source's asset type (a gear gift can open into a hat), optionally a new name, and the source is
	/// unlisted (its content lives on in the gift). When the gift's current version already is that content nothing
	/// is added, so the gift opener can retry this.
	/// </summary>
	/// <response code="400">1: the source has no content</response>
	[HttpPost("/i1/assets/{assetId:long}/publish-from/{sourceId:long}")]
	public async Task<IActionResult> PublishFrom(long assetId, long sourceId, [FromBody] PublishBody b)
	{
		if (!Open()) return Key();
		var a = await _db.Assets.FindAsync(assetId);
		var s = await _db.Assets.FindAsync(sourceId);
		if (a == null || s == null) return NotFound(new { errors = new[] { new { code = 0, message = "Asset not found." } } });
		var src = await _db.AssetVersions.AsNoTracking().Where(x => x.AssetId == sourceId && x.Version == s.CurrentVersion).FirstOrDefaultAsync()
			?? await _db.AssetVersions.AsNoTracking().Where(x => x.AssetId == sourceId).OrderByDescending(x => x.Version).FirstOrDefaultAsync();
		if (src == null) return BadRequest(new { errors = new[] { new { code = 1, message = "Asset " + sourceId + " has no content yet (still importing?)." } } });
		var cur = await _db.AssetVersions.AsNoTracking().Where(x => x.AssetId == assetId && x.Version == a.CurrentVersion).FirstOrDefaultAsync();
		var added = false;
		if (cur == null || cur.ContentHash != src.ContentHash)
		{
			a.CurrentVersion = Math.Max(a.CurrentVersion, await _db.AssetVersions.Where(x => x.AssetId == assetId).MaxAsync(x => (int?)x.Version) ?? 0) + 1;
			_db.AssetVersions.Add(new Database.Models.AssetVersion
			{
				AssetId = assetId, Version = a.CurrentVersion, ContentHash = src.ContentHash, StorageKey = src.StorageKey, Size = src.Size, Created = DateTime.UtcNow
			});
			added = true;
		}
		if (!string.IsNullOrWhiteSpace(b.name)) a.Name = b.name.Trim();
		var previousType = a.AssetTypeId;
		a.AssetTypeId = s.AssetTypeId;
		s.IsUnlisted = true;
		await _db.SaveChangesAsync();
		return Ok(new { assetId, version = a.CurrentVersion, added, assetTypeId = a.AssetTypeId, previousAssetTypeId = previousType });
	}

	/// <summary>
	/// Searches assets.
	/// </summary>
	[HttpGet("/i1/assets/search")]
	public async Task<IActionResult> Search([FromQuery] string? keyword, [FromQuery] int? assetTypeId,
		[FromQuery] long? after, [FromQuery] int? take, [FromQuery] long? creatorId, [FromQuery] int? creatorType, [FromQuery] bool? listedOnly,
		[FromQuery] int? skip, [FromQuery] bool? withTotal, [FromQuery] int? moderationStatus, [FromQuery] bool? localOnly)
	{
		if (!Open()) return Key();
		var t = Math.Clamp(take ?? 28, 1, 120);
		var q = _db.Assets.AsQueryable();
		if (moderationStatus != null) q = q.Where(x => x.ModerationStatus == moderationStatus.Value);
		if (localOnly == true) q = q.Where(x => x.IsLocal);
		if (!string.IsNullOrWhiteSpace(keyword) && long.TryParse(keyword.Trim(), out var kid)) { var kw = keyword; q = q.Where(x => x.Id == kid || x.Name.Contains(kw)); keyword = null; }
		if (assetTypeId != null) q = q.Where(x => x.AssetTypeId == assetTypeId.Value);
		if (listedOnly == true) q = q.Where(x => !x.IsUnlisted); // library search, owners still see theirs
		if (!string.IsNullOrWhiteSpace(keyword)) q = q.Where(x => x.Name.Contains(keyword));
		if (after != null && after != 0) q = q.Where(x => x.Id < after.Value);
		if (creatorId != null)
		{
			// develop page lists own creations, old rows have type 0 = user
			var ct = creatorType ?? 1;
			q = ct == 2 ? q.Where(x => x.CreatorId == creatorId.Value && x.CreatorType == 2)
				: q.Where(x => x.CreatorId == creatorId.Value && x.CreatorType != 2);
		}
		var total = withTotal == true ? await q.CountAsync() : (int?)null; // toolbox shows a count and pages by number
		var rows = await q.OrderByDescending(x => x.Id).Skip(Math.Max(0, skip ?? 0)).Take(t + 1).ToListAsync();
		return Ok(new
		{
			total,
			data = rows.Take(t).Select(a => new
			{
				id = a.Id,
				name = a.Name,
				assetTypeId = a.AssetTypeId,
				creatorId = a.CreatorId,
				creatorType = a.CreatorType,
				isUnlisted = a.IsUnlisted,
				isLocal = a.IsLocal,
				moderationStatus = a.ModerationStatus,
				moderatedBy = a.ModeratedBy,
				moderatedAt = a.ModeratedAt,
				currentVersion = a.CurrentVersion,
				created = a.Created
			}).ToList(),
			more = rows.Count > t
		});
	}

	public class ModerateBody { public int status { get; set; } public long moderatorId { get; set; } public string? note { get; set; } }

	/// <summary>
	/// Approves, rejects or re-queues an asset.
	/// </summary>
	[HttpPost("/i1/assets/{assetId}/moderate")]
	public async Task<IActionResult> Moderate(long assetId, [FromBody] ModerateBody b)
	{
		if (!Open()) return Key();
		if (b.status is < AssetModeration.Approved or > AssetModeration.Rejected)
			return BadRequest(new { errors = new[] { new { code = 1, message = "Invalid moderation status." } } });
		var a = await _db.Assets.FindAsync(assetId);
		if (a == null) return NotFound(new { errors = new[] { new { code = 0, message = "Asset not found." } } });
		var before = a.ModerationStatus;
		a.ModerationStatus = b.status;
		a.ModeratedBy = b.status == AssetModeration.Pending ? null : b.moderatorId;
		a.ModeratedAt = b.status == AssetModeration.Pending ? null : DateTime.UtcNow;
		a.ModerationNote = string.IsNullOrWhiteSpace(b.note) ? null : b.note.Trim();
		await _db.SaveChangesAsync();
		return Ok(new { id = a.Id, previousStatus = before, moderationStatus = a.ModerationStatus });
	}

	/// <summary>
	/// Assets per moderation state.
	/// </summary>
	[HttpGet("/i1/moderation/counts")]
	public async Task<IActionResult> Counts()
	{
		if (!Open()) return Key();
		var rows = await _db.Assets.GroupBy(x => x.ModerationStatus).Select(g => new { status = g.Key, count = g.Count() }).ToListAsync();
		int C(int s) => rows.FirstOrDefault(r => r.status == s)?.count ?? 0;
		return Ok(new { approved = C(AssetModeration.Approved), pending = C(AssetModeration.Pending), rejected = C(AssetModeration.Rejected) });
	}

	[HttpGet("/i1/moderation/settings")]
	public IActionResult GetSettings() => !Open() ? Key() : Ok(_mod.Current);

	[HttpPut("/i1/moderation/settings")]
	public IActionResult PutSettings([FromBody] AssetModeration.Settings s)
	{
		if (!Open()) return Key();
		s.ReviewTypes = (s.ReviewTypes ?? Array.Empty<int>()).Distinct().Where(x => x > 0).ToArray();
		_mod.Save(s);
		return Ok(_mod.Current);
	}

	/// <summary>
	/// Raw content of a version (latest when omitted), whatever its review state. Admin preview only.
	/// </summary>
	[HttpGet("/i1/assets/{assetId}/content")]
	public async Task<IActionResult> Content(long assetId, [FromQuery] int? version)
	{
		if (!Open()) return Key();
		var q = _db.AssetVersions.AsNoTracking().Where(x => x.AssetId == assetId);
		var v = version != null ? await q.FirstOrDefaultAsync(x => x.Version == version) : await q.OrderByDescending(x => x.Version).FirstOrDefaultAsync();
		if (v == null) return NotFound(new { errors = new[] { new { code = 0, message = "Asset not found." } } });
		var bytes = await _storage.GetAsync(v.StorageKey);
		if (bytes == null) return NotFound(new { errors = new[] { new { code = 0, message = "Asset not found." } } });
		return File(bytes, "application/octet-stream");
	}
}
