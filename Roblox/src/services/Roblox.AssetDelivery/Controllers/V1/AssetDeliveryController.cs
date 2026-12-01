using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.AssetDelivery.Database;
using Roblox.AssetDelivery.Database.Models;
using Roblox.AssetDelivery.Services;
using Roblox.ServiceDiscovery;
using System.Security.Cryptography;

namespace Roblox.AssetDelivery.Controllers;
[ApiController]
public class AssetDeliveryController : ControllerBase
{

	private static readonly Dictionary<string, int> AssetTypes = new(StringComparer.OrdinalIgnoreCase)
	{
		{ "Image", 1 }, { "TeeShirt", 2 }, { "TShirt", 2 }, { "Audio", 3 }, { "Mesh", 4 }, { "Lua", 5 },
		{ "Hat", 8 }, { "Place", 9 }, { "Model", 10 }, { "Shirt", 11 }, { "Pants", 12 },
		{ "Decal", 13 }, { "Head", 17 }, { "Face", 18 }, { "Gear", 19 }, { "Badge", 21 },
		{ "Animation", 24 }, { "Torso", 27 }, { "RightArm", 28 }, { "LeftArm", 29 },
		{ "LeftLeg", 30 }, { "RightLeg", 31 }, { "Package", 32 }, { "GamePass", 34 },
		{ "Plugin", 38 }, { "SolidModel", 39 }, { "MeshPart", 40 }, { "HairAccessory", 41 }, { "FaceAccessory", 42 },
		{ "NeckAccessory", 43 }, { "ShoulderAccessory", 44 }, { "FrontAccessory", 45 },
		{ "BackAccessory", 46 }, { "WaistAccessory", 47 }, { "ClimbAnimation", 48 },
		{ "DeathAnimation", 49 }, { "FallAnimation", 50 }, { "IdleAnimation", 51 },
		{ "JumpAnimation", 52 }, { "RunAnimation", 53 }, { "SwimAnimation", 54 },
		{ "WalkAnimation", 55 }, { "PoseAnimation", 56 }, { "EarAccessory", 57 },
		{ "EyeAccessory", 58 }, { "EmoteAnimation", 61 }, { "Video", 62 },
		{ "TShirtAccessory", 64 }, { "ShirtAccessory", 65 }, { "PantsAccessory", 66 },
		{ "JacketAccessory", 67 }, { "SweaterAccessory", 68 }, { "ShortsAccessory", 69 },
		{ "LeftShoeAccessory", 70 }, { "RightShoeAccessory", 71 }, { "DressSkirtAccessory", 72 }
	};

	private readonly AppDbContext _db;
	private readonly IStorage _storage;
	private readonly IHttpClientFactory _http;
	private readonly IServiceResolver _resolver;
	private readonly string _key;
	private readonly AssetModeration _mod;

	public AssetDeliveryController(AppDbContext db, IStorage storage, IHttpClientFactory http, IServiceResolver resolver, IConfiguration config, AssetModeration mod)
	{
		_mod = mod;
		_db = db;
		_storage = storage;
		_http = http;
		_resolver = resolver;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private static object ItemError(int code, string message) =>
		new { Location = (string?)null, Errors = new[] { new { Code = code, Message = message } }, RequestId = (string?)null, IsHashDynamic = false, IsCopyrightProtected = false, IsArchived = false };

	private object Item(AssetVersion v, string api) => new
	{
		Location = "https://assetdelivery.rophix.lol/" + api + "/assetVersionId/" + v.Id,
		Errors = new object[] { },
		RequestId = (string?)null,
		IsHashDynamic = false,
		IsCopyrightProtected = false,
		IsArchived = false
	};

	private async Task<AssetVersion?> ByIdAsync(long assetId, int? version)
	{
		AssetVersion? v;
		if (version != null)
			v = await _db.AssetVersions.FirstOrDefaultAsync(x => x.AssetId == assetId && x.Version == version);
		else
			v = await _db.AssetVersions.Where(x => x.AssetId == assetId).OrderByDescending(x => x.Version).FirstOrDefaultAsync();
		if (v == null && version == null) v = await ProxyAsync(assetId); // miss goes through the admin importer
		else if (v == null && await _db.Assets.AnyAsync(x => x.Id == assetId && !x.IsLocal))
		{
			// imports keep one version, roblox's newest by 2021. another roblox version number gets that one instead of nothing
			v = await _db.AssetVersions.Where(x => x.AssetId == assetId).OrderByDescending(x => x.Version).FirstOrDefaultAsync();
		}
		return v;
	}

	// a missing asset goes through the admin importer (wayback 2021 first, then live roblox, patched like a panel import).
	// null when neither has it
	private async Task<AssetVersion?> ProxyAsync(long assetId)
	{
		if (await _db.Assets.AnyAsync(x => x.Id == assetId)) return null; // raced seed
		if (!await ImportAsync(assetId)) return null;
		return await _db.AssetVersions.AsNoTracking().Where(x => x.AssetId == assetId).OrderByDescending(x => x.Version).FirstOrDefaultAsync();
	}

	// http only (no db context), so a batch can run its misses side by side
	private async Task<bool> ImportAsync(long assetId)
	{
		if (assetId <= 0 || assetId >= LocalBase) return false; // local ids were never roblox's
		try
		{
			var svc = await _resolver.GetServiceAsync("admin");
			if (svc == null || !svc.Endpoints.Any()) return false;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(90); // wayback is slow, an import that outlives this still lands for the next request
			using var req = new HttpRequestMessage(HttpMethod.Post, "http://" + ep.Host + ":" + ep.Port + "/i1/import/asset/" + assetId);
			req.Headers.Add("X-Internal-Key", _key);
			using var res = await client.SendAsync(req);
			return res.IsSuccessStatusCode;
		}
		catch { return false; }
	}

	// the next version of an unopened gift: only rcc (renders, game servers) gets it until the gift opens
	private async Task<bool> HiddenAsync(long assetId) =>
		!_mod.IsRcc(Request) && await HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.HiddenAssets>().IsHiddenAsync(assetId);

	private async Task<IActionResult> ServeAsync(AssetVersion? v, string api)
	{
		if (v == null)
			return NotFound(new { errors = new[] { new { code = 0, message = "Asset not found." } } });

		var status = await _db.Assets.Where(x => x.Id == v.AssetId).Select(x => x.ModerationStatus).FirstOrDefaultAsync();
		if (!_mod.CanServe(status, Request))
			return StatusCode(403, new { errors = new[] { new { code = 0, message = AssetModeration.Message(status) } } });
		if (await HiddenAsync(v.AssetId))
			return NotFound(new { errors = new[] { new { code = 0, message = "Asset not found." } } });

		var bytes = await _storage.GetAsync(v.StorageKey); // read bytes
		if (bytes == null)
			return NotFound(new { errors = new[] { new { code = 0, message = "Asset not found." } } });

		return File(OldDomain(bytes), "application/octet-stream");
	}

	// assets stored before the move still point at zegs32.com, same length so binary formats stay intact
	private static readonly byte[] _old = System.Text.Encoding.ASCII.GetBytes("zegs32.com");
	private static readonly byte[] _new = System.Text.Encoding.ASCII.GetBytes("rophix.lol");

	private static byte[] OldDomain(byte[] b)
	{
		var i = b.AsSpan().IndexOf(_old);
		if (i < 0) return b;
		var span = b.AsSpan();
		while (i >= 0)
		{
			_new.CopyTo(span.Slice(i));
			var next = span.Slice(i + _old.Length).IndexOf(_old);
			i = next < 0 ? -1 : i + _old.Length + next;
		}
		return b;
	}

	private async Task<object> ItemOrErrorAsync(long? assetId, int? version, long? assetVersionId, string? hash, long? userAssetId, string? expectedAssetType, string api)
	{
		AssetVersion? v = null;
		if (assetVersionId != null)
			v = await _db.AssetVersions.FindAsync(assetVersionId.Value);
		else if (!string.IsNullOrEmpty(hash))
			v = await _db.AssetVersions.FirstOrDefaultAsync(x => x.ContentHash == hash);
		else if (userAssetId != null)
		{
			var ua = await _db.UserAssets.FindAsync(userAssetId.Value);
			if (ua != null) v = await ByIdAsync(ua.AssetId, version);
		}
		else if (assetId != null)
			v = await ByIdAsync(assetId.Value, version);

		if (v == null) return ItemError(0, "Asset not found.");

		var asset = await _db.Assets.FindAsync(v.AssetId);
		if (asset != null && !_mod.CanServe(asset.ModerationStatus, Request))
			return ItemError(0, AssetModeration.Message(asset.ModerationStatus)); // under review or rejected
		if (await HiddenAsync(v.AssetId)) return ItemError(0, "Asset not found.");

		if (!string.IsNullOrEmpty(expectedAssetType))
		{
			if (asset != null && AssetTypes.TryGetValue(expectedAssetType, out var want) && asset.AssetTypeId != want)
				return ItemError(0, "Asset type mismatch."); // wrong type
		}

		return Item(v, api);
	}

	private async Task<IActionResult> RedirectOrMissingAsync(long? assetId, int? version, long? assetVersionId, string? hash, long? userAssetId, string? expectedAssetType, string api)
	{
		if (assetVersionId != null)
		{
			var v = await _db.AssetVersions.FindAsync(assetVersionId.Value);
			if (v == null) return NotFound(new { errors = new[] { new { code = 0, message = "Asset not found." } } });
			return Redirect("https://assetdelivery.rophix.lol/" + api + "/assetVersionId/" + v.Id); // dump redirect
		}

		var item = await ItemOrErrorAsync(assetId, version, null, hash, userAssetId, expectedAssetType, api);
		var loc = item.GetType().GetProperty("Location")?.GetValue(item) as string;
		if (loc == null) return NotFound(new { errors = new[] { new { code = 0, message = "Asset not found." } } });
		return Redirect(loc); // dump redirect
	}

	/// <summary>
	/// Fetches an asset, redirects to content.
	/// </summary>
	[HttpGet("/v1/asset")]
	public Task<IActionResult> FetchV1([FromQuery] long? id, [FromQuery] long? userAssetId, [FromQuery] long? assetVersionId, [FromQuery] int? version, [FromQuery] string? hash, [FromQuery] string? expectedAssetType) =>
		RedirectOrMissingAsync(id, version, assetVersionId, hash, userAssetId, expectedAssetType, "v1");

	[HttpGet("/v2/asset")]
	public Task<IActionResult> FetchV2([FromQuery] long? id, [FromQuery] long? userAssetId, [FromQuery] long? assetVersionId, [FromQuery] int? version, [FromQuery] string? hash, [FromQuery] string? expectedAssetType) =>
		RedirectOrMissingAsync(id, version, assetVersionId, hash, userAssetId, expectedAssetType, "v2");

	[HttpGet("/v1/alias/{alias}")]
	public async Task<IActionResult> AliasV1(string alias)
	{
		var asset = await _db.Assets.FirstOrDefaultAsync(x => x.Alias == alias || x.Name == alias); // named lookup
		if (asset == null) return Ok(ItemError(0, "Asset not found."));
		return Ok(await ItemOrErrorAsync(asset.Id, null, null, null, null, null, "v1"));
	}

	[HttpGet("/v2/alias/{alias}")]
	public async Task<IActionResult> AliasV2(string alias)
	{
		var asset = await _db.Assets.FirstOrDefaultAsync(x => x.Alias == alias || x.Name == alias); // named lookup
		if (asset == null) return Ok(ItemError(0, "Asset not found."));
		return Ok(await ItemOrErrorAsync(asset.Id, null, null, null, null, null, "v2"));
	}

	[HttpGet("/v1/assetId/{assetId}")]
	public async Task<IActionResult> ByIdV1(long assetId, [FromQuery] string? expectedAssetType) =>
		Ok(await ItemOrErrorAsync(assetId, null, null, null, null, expectedAssetType, "v1"));

	[HttpGet("/v2/assetId/{assetId}")]
	public async Task<IActionResult> ByIdV2(long assetId, [FromQuery] string? expectedAssetType) =>
		Ok(await ItemOrErrorAsync(assetId, null, null, null, null, expectedAssetType, "v2"));

	[HttpGet("/v1/assetId/{assetId}/version/{version}")]
	public async Task<IActionResult> ByIdVersionV1(long assetId, int version, [FromQuery] string? expectedAssetType) =>
		Ok(await ItemOrErrorAsync(assetId, version, null, null, null, expectedAssetType, "v1"));

	[HttpGet("/v2/assetId/{assetId}/version/{version}")]
	public async Task<IActionResult> ByIdVersionV2(long assetId, int version, [FromQuery] string? expectedAssetType) =>
		Ok(await ItemOrErrorAsync(assetId, version, null, null, null, expectedAssetType, "v2"));

	[HttpGet("/v1/assetVersionId/{assetVersionId}")]
	public async Task<IActionResult> ByVersionIdV1(long assetVersionId)
	{
		var v = await _db.AssetVersions.FindAsync(assetVersionId);
		return await ServeAsync(v, "v1"); // raw bytes
	}

	[HttpGet("/v2/assetVersionId/{assetVersionId}")]
	public async Task<IActionResult> ByVersionIdV2(long assetVersionId)
	{
		var v = await _db.AssetVersions.FindAsync(assetVersionId);
		return await ServeAsync(v, "v2"); // raw bytes
	}

	[HttpGet("/v1/assetHash/{hash}")]
	public async Task<IActionResult> ByHashV1(string hash, [FromQuery] string? expectedAssetType) =>
		Ok(await ItemOrErrorAsync(null, null, null, hash, null, expectedAssetType, "v1"));

	[HttpGet("/v2/assetHash/{hash}")]
	public async Task<IActionResult> ByHashV2(string hash, [FromQuery] string? expectedAssetType) =>
		Ok(await ItemOrErrorAsync(null, null, null, hash, null, expectedAssetType, "v2"));

	[HttpGet("/v1/userAssetId/{userAssetId}")]
	public async Task<IActionResult> ByUserAssetV1(long userAssetId, [FromQuery] string? expectedAssetType) =>
		Ok(await ItemOrErrorAsync(null, null, null, null, userAssetId, expectedAssetType, "v1"));

	[HttpGet("/v2/userAssetId/{userAssetId}")]
	public async Task<IActionResult> ByUserAssetV2(long userAssetId, [FromQuery] string? expectedAssetType) =>
		Ok(await ItemOrErrorAsync(null, null, null, null, userAssetId, expectedAssetType, "v2"));

	[HttpGet("/v1/marAssetHash/{marAssetHash}/marCheckSum/{marCheckSum}")]
	public IActionResult MarV1(string marAssetHash, string marCheckSum) =>
		Ok(ItemError(0, "Asset not found."));

	[HttpGet("/v2/marAssetHash/{marAssetHash}/marCheckSum/{marCheckSum}")]
	public IActionResult MarV2(string marAssetHash, string marCheckSum) =>
		Ok(ItemError(0, "Asset not found."));

	public class BatchItem
	{
		public string? assetName { get; set; }
		public string? assetType { get; set; }
		public string? hash { get; set; }
		public long? userAssetId { get; set; }
		public long? assetId { get; set; }
		public int? version { get; set; }
		public long? assetVersionId { get; set; }
		public string? expectedAssetType { get; set; }
		public string? requestId { get; set; }
	}

	[HttpPost("/v1/assets/batch")]
	public async Task<IActionResult> BatchV1([FromBody] BatchItem[] assetRequestItems) =>
		Ok(await BatchAsync(assetRequestItems ?? Array.Empty<BatchItem>(), "v1"));

	[HttpPost("/v2/assets/batch")]
	public async Task<IActionResult> BatchV2([FromBody] BatchItem[] assetRequestItems) =>
		Ok(await BatchAsync(assetRequestItems ?? Array.Empty<BatchItem>(), "v2"));

	private async Task<List<object>> BatchAsync(BatchItem[] items, string api)
	{
		var list = new List<object>();
		items = items.Take(100).ToArray();
		// import the misses together first, one by one a place full of unknown ids outlasts the rcc's request
		var want = items.Where(i => i.assetId > 0 && i.version == null && i.assetVersionId == null && string.IsNullOrEmpty(i.hash) && i.userAssetId == null)
			.Select(i => i.assetId!.Value).Distinct().ToList();
		if (want.Count > 0)
		{
			var have = await _db.Assets.Where(x => want.Contains(x.Id)).Select(x => x.Id).ToListAsync();
			var missing = want.Except(have).ToList();
			if (missing.Count > 0)
			{
				using var gate = new SemaphoreSlim(8);
				await Task.WhenAll(missing.Select(async id =>
				{
					await gate.WaitAsync();
					try { await ImportAsync(id); }
					finally { gate.Release(); }
				}));
			}
		}
		foreach (var item in items)
		{
			// rcc matches answers by requestId, null leaves it reading an empty asset
			var node = System.Text.Json.JsonSerializer.SerializeToNode(
				await ItemOrErrorAsync(item.assetId, item.version, item.assetVersionId, item.hash, item.userAssetId, item.expectedAssetType, api),
				new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!.AsObject();
			node["requestId"] = item.requestId;
			// roblox only sends errors on failures, the 2022 client treats an empty list as one and never fetches
			if (node["errors"] is System.Text.Json.Nodes.JsonArray errs && errs.Count == 0) node.Remove("errors");
			list.Add(node);
		}
		return list;
	}

	public class SeedRequest
	{
		public long? assetId { get; set; }
		public string? name { get; set; }
		public string? alias { get; set; }
		public int assetTypeId { get; set; }
		public long creatorId { get; set; }
		public int creatorType { get; set; } = 1; // 1 user 2 group
		public string? contentBase64 { get; set; }
		public bool? isUnlisted { get; set; } // null keeps what the asset had
		public bool? local { get; set; } // new versions of a local asset (place re-upload) pass true
		public bool? approved { get; set; } // admin uploads skip review
		public bool? prerender { get; set; } // false: caller queues the thumbnails itself (importer, once the referenced images are in)
		// imports only: this becomes the asset's one and only version, numbered like roblox's (version), every other version
		// and blob nothing else uses goes. a 2021 client asking for roblox's version N then gets roblox's N, not our counter's
		public bool? replace { get; set; }
		public int? version { get; set; }
	}

	// new content: old renders go, every thumbnail (2d, 3d) is queued now instead of on first view.
	// fire and forget, thumbnails skips assets still in review (approval queues those)
	private void Prerender(long assetId)
	{
		_ = Task.Run(async () =>
		{
			try
			{
				var svc = await _resolver.GetServiceAsync("thumbnails");
				if (svc == null || !svc.Endpoints.Any()) return;
				var ep = svc.PickEndpoint();
				using var client = _http.CreateClient();
				client.Timeout = TimeSpan.FromSeconds(30);
				using var req = new HttpRequestMessage(HttpMethod.Post, "http://" + ep.Host + ":" + ep.Port + "/i1/cache/prerender")
				{ Content = System.Net.Http.Json.JsonContent.Create(new { kind = "Asset", id = assetId, drop = true }) };
				req.Headers.Add("X-Internal-Key", _key);
				using var res = await client.SendAsync(req);
			}
			catch { }
		});
	}

	// jan 2021 roblox's asset counter was around here
	public const long LocalBase = 6_200_000_000;

	/// <summary>
	/// Stores asset bytes.
	/// </summary>
	/// <response code="403">
	/// 0: Invalid access key
	/// </response>
	[HttpPost("/i1/assets")]
	public async Task<IActionResult> Seed([FromBody] SeedRequest request)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 }; // check key

		if (string.IsNullOrEmpty(request.contentBase64))
			return BadRequest(new { errors = new[] { new { code = 0, message = "Content is required." } } });

		byte[] content;
		try { content = Convert.FromBase64String(request.contentBase64); }
		catch { return BadRequest(new { errors = new[] { new { code = 0, message = "Content is required." } } }); }

		if (!AssetTypes.ContainsValue(request.assetTypeId))
			return BadRequest(new { errors = new[] { new { code = 0, message = "Unknown asset type." } } }); // gate type id

		var hash = Convert.ToHexString(MD5.HashData(content)).ToLowerInvariant(); // content hash
		var key = hash.Substring(0, 2) + "/" + hash.Substring(2);
		await _storage.PutAsync(key, content); // store bytes

		Asset asset;
		if (request.assetId != null)
		{
			asset = await _db.Assets.FindAsync(request.assetId.Value) ?? new Asset { Id = request.assetId.Value };
			// an import landing on an id our counter already gave out would overwrite someone's upload
			if (asset.IsLocal && request.local != true)
				return Conflict(new { errors = new[] { new { code = 1, message = "Asset id " + asset.Id + " is used by a local asset." } } });
			if (asset.Created == default) { asset.Created = DateTime.UtcNow; asset.IsLocal = request.local == true; _db.Assets.Add(asset); }
		}
		else
		{
			// local assets count up by one like 2021 roblox, imports keep their roblox ids so taken ids get skipped
			var next = Math.Max(LocalBase, await _db.Assets.Where(x => x.IsLocal).MaxAsync(x => (long?)x.Id) ?? LocalBase) + 1;
			while (await _db.Assets.AnyAsync(x => x.Id == next)) next++;
			asset = new Asset { Id = next, Created = DateTime.UtcNow, IsLocal = true };
			_db.Assets.Add(asset);
		}

		asset.Name = request.name ?? asset.Name;
		if (!string.IsNullOrEmpty(request.alias)) asset.Alias = request.alias;
		asset.AssetTypeId = request.assetTypeId;
		asset.CreatorId = request.creatorId;
		asset.CreatorType = request.creatorType == 2 ? 2 : 1;
		if (request.isUnlisted != null) asset.IsUnlisted = request.isUnlisted.Value;
		// local uploads (and new versions of them) go through review when it is on, imports keep their state
		if (asset.IsLocal && request.approved != true)
		{
			var status = _mod.StatusForUpload(asset.AssetTypeId);
			if (status == AssetModeration.Pending && asset.ModerationStatus != AssetModeration.Rejected)
			{
				asset.ModerationStatus = AssetModeration.Pending;
				asset.ModeratedAt = null;
				asset.ModeratedBy = null;
			}
		}
		else if (request.approved == true && asset.ModerationStatus == AssetModeration.Pending) asset.ModerationStatus = AssetModeration.Approved;

		var dropped = new List<AssetVersion>();
		if (request.replace == true && request.assetId != null && !asset.IsLocal)
		{
			var want = Math.Max(1, request.version ?? 1);
			var olds = await _db.AssetVersions.Where(x => x.AssetId == asset.Id).ToListAsync();
			if (olds.Count == 1 && olds[0].ContentHash == hash && olds[0].Version == want)
			{
				// already exactly this: keep the row (and its id, a client may hold its location), only the metadata moves
				asset.CurrentVersion = want;
				await _db.SaveChangesAsync();
				return Ok(new { assetId = asset.Id, versionId = olds[0].Id, version = want, hash, unchanged = true });
			}
			_db.AssetVersions.RemoveRange(olds);
			dropped = olds;
			asset.CurrentVersion = want - 1; // the ++ below lands on roblox's number
		}
		asset.CurrentVersion++;

		var version = new AssetVersion
		{
			AssetId = asset.Id,
			Version = asset.CurrentVersion,
			ContentHash = hash,
			StorageKey = key,
			Size = content.Length,
			Created = DateTime.UtcNow
		};
		_db.AssetVersions.Add(version);
		await _db.SaveChangesAsync();
		// blobs are keyed by content hash and shared, only the ones no version points at anymore go
		foreach (var h in dropped.Select(x => x.ContentHash).Distinct().Where(h => h != hash))
		{
			if (await _db.AssetVersions.AnyAsync(x => x.ContentHash == h)) continue;
			var old = dropped.First(x => x.ContentHash == h).StorageKey;
			try { await _storage.DeleteAsync(old); } catch { } // a leftover blob only costs disk
		}
		if (request.prerender != false) Prerender(asset.Id);

		return Ok(new { assetId = asset.Id, versionId = version.Id, version = version.Version, hash });
	}
}
