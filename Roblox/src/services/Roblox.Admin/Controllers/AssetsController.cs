using Dapper;
using Microsoft.AspNetCore.Mvc;
using Roblox.Admin.Services;
using Roblox.ServiceDiscovery;
using System.Text.Json;

namespace Roblox.Admin.Controllers;

/// <summary>
/// Stored assets: search, detail, versions, content preview (texture / 3d), uploads and the review queue.
/// </summary>
public class AssetsController : AdminBase
{
	private readonly Internal _i;
	private readonly Sql _sql;
	private readonly IConfiguration _config;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;

	public AssetsController(Internal i, Sql sql, IConfiguration config, IServiceResolver resolver, IHttpClientFactory http)
	{
		_i = i;
		_sql = sql;
		_config = config;
		_resolver = resolver;
		_http = http;
	}

	[HttpGet("assets")]
	[Perm("assets.view", "moderation.assets")]
	public async Task<IActionResult> Search([FromQuery] string? keyword, [FromQuery] int? assetTypeId, [FromQuery] long? after,
		[FromQuery] int? moderationStatus, [FromQuery] bool? localOnly, [FromQuery] long? creatorId, [FromQuery] int take = 60)
	{
		var r = await _i.GetAsync("assetdelivery", "/i1/assets/search?take=" + Math.Clamp(take, 1, 120) + "&keyword=" + Uri.EscapeDataString(keyword ?? "")
			+ (assetTypeId != null ? "&assetTypeId=" + assetTypeId : "") + (after != null ? "&after=" + after : "")
			+ (moderationStatus != null ? "&moderationStatus=" + moderationStatus : "") + (localOnly == true ? "&localOnly=true" : "")
			+ (creatorId != null ? "&creatorId=" + creatorId : ""));
		if (!r.Ok || r.Body is not { } body) return Pass(r);
		// creator names for the list
		var rows = body.GetProperty("data").EnumerateArray().ToList();
		var userIds = rows.Where(x => x.GetProperty("creatorType").GetInt32() != 2).Select(x => x.GetProperty("creatorId").GetInt64()).Distinct().ToList();
		var groupIds = rows.Where(x => x.GetProperty("creatorType").GetInt32() == 2).Select(x => x.GetProperty("creatorId").GetInt64()).Distinct().ToList();
		var users = (await _sql.TryQueryAsync("users", "SELECT Id, Username FROM Users WHERE Id IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(userIds) }))
			.ToDictionary(x => (long)x.Id, x => (string)x.Username);
		var groups = (await _sql.TryQueryAsync("groups", "SELECT Id, Name FROM Groups WHERE Id IN (SELECT value FROM OPENJSON(@j))", new { j = JsonSerializer.Serialize(groupIds) }))
			.ToDictionary(x => (long)x.Id, x => (string)x.Name);
		return Ok(new
		{
			more = body.GetProperty("more").GetBoolean(),
			data = rows.Select(x =>
			{
				var cid = x.GetProperty("creatorId").GetInt64();
				var group = x.GetProperty("creatorType").GetInt32() == 2;
				return new
				{
					id = x.GetProperty("id").GetInt64(), name = x.GetProperty("name").GetString(), assetTypeId = x.GetProperty("assetTypeId").GetInt32(),
					creatorId = cid, creatorType = group ? "Group" : "User", creatorName = group ? groups.GetValueOrDefault(cid) : users.GetValueOrDefault(cid),
					isUnlisted = x.GetProperty("isUnlisted").GetBoolean(), isLocal = x.GetProperty("isLocal").GetBoolean(),
					moderationStatus = x.GetProperty("moderationStatus").GetInt32(), currentVersion = x.GetProperty("currentVersion").GetInt32(),
					created = x.GetProperty("created").GetDateTime()
				};
			})
		});
	}

	[HttpGet("assets/{assetId:long}")]
	[Perm("assets.view", "moderation.assets")]
	public async Task<IActionResult> Detail(long assetId)
	{
		var info = await _i.GetAsync("assetdelivery", "/i1/assets/" + assetId);
		if (!info.Ok || info.Body is not { } a) return Pass(info);
		var versions = await _i.GetAsync("assetdelivery", "/i1/assets/" + assetId + "/versions");
		var listing = await _i.GetAsync("catalog", "/i1/items/" + assetId);
		var copies = await _sql.TryScalarAsync<int>("inventory", "SELECT COUNT(*) FROM UserAssets WHERE AssetId = @assetId", new { assetId });
		var wearing = await _sql.TryScalarAsync<int>("avatar", "SELECT COUNT(*) FROM WornAssets WHERE AssetId = @assetId", new { assetId });
		var creatorType = a.GetProperty("creatorType").GetInt32();
		var creatorId = a.GetProperty("creatorId").GetInt64();
		var creatorName = creatorType == 2
			? await _sql.ScalarAsync<string>("groups", "SELECT Name FROM Groups WHERE Id = @creatorId", new { creatorId })
			: await _sql.ScalarAsync<string>("users", "SELECT Username FROM Users WHERE Id = @creatorId", new { creatorId });
		long? moderatedBy = a.TryGetProperty("moderatedBy", out var mb) && mb.ValueKind == JsonValueKind.Number ? mb.GetInt64() : null;
		var moderatorName = moderatedBy == null ? null : await _sql.ScalarAsync<string>("users", "SELECT Username FROM Users WHERE Id = @moderatedBy", new { moderatedBy });
		var preview = await PreviewInfoAsync(assetId, null);
		return Ok(new
		{
			asset = a,
			creatorName,
			moderatorName,
			versions = versions.Body is { } vb && vb.TryGetProperty("data", out var vd) ? vd : (JsonElement?)null,
			listing = listing.Ok ? listing.Body : null,
			copies,
			wearing,
			preview
		});
	}

	// what the preview pane can show: "image" (raw bytes are an image), "texture" (clothing/decal -> its image id), 3d for everything the arbiter renders
	private async Task<object?> PreviewInfoAsync(long assetId, int? version)
	{
		var raw = await ContentBytesAsync(assetId, version);
		if (raw == null) return null;
		var kind = AssetPatcher.Detect(raw);
		var refs = new HashSet<long>();
		if (kind is AssetPatcher.Kind.BinaryModel or AssetPatcher.Kind.XmlModel)
		{
			try { AssetPatcher.Patch((byte[])raw.Clone(), refs); } catch { }
		}
		var mime = kind == AssetPatcher.Kind.Image ? ImageMime(raw) : null;
		return new { kind = kind.ToString(), size = raw.Length, mime, references = refs.OrderBy(x => x).ToList() };
	}

	private static string ImageMime(byte[] b) =>
		b.Length > 3 && b[0] == 0x89 && b[1] == 0x50 ? "image/png"
		: b.Length > 2 && b[0] == 0xFF && b[1] == 0xD8 ? "image/jpeg"
		: b.Length > 3 && b[0] == (byte)'G' && b[1] == (byte)'I' ? "image/gif"
		: b.Length > 2 && b[0] == (byte)'B' && b[1] == (byte)'M' ? "image/bmp"
		: "application/octet-stream";

	private async Task<byte[]?> ContentBytesAsync(long assetId, int? version)
	{
		var svc = await _resolver.GetServiceAsync("assetdelivery");
		if (svc == null || !svc.Endpoints.Any()) return null;
		var ep = svc.PickEndpoint();
		using var c = _http.CreateClient();
		c.Timeout = TimeSpan.FromSeconds(60);
		using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + "/i1/assets/" + assetId + "/content" + (version != null ? "?version=" + version : ""));
		req.Headers.Add("X-Internal-Key", _config["Internal:AccessKey"] ?? "");
		try
		{
			using var res = await c.SendAsync(req);
			return res.IsSuccessStatusCode ? await res.Content.ReadAsByteArrayAsync() : null;
		}
		catch { return null; }
	}

	/// <summary>
	/// Raw content of an asset version, any review state. Images come back with their image type so the panel can show them.
	/// </summary>
	[HttpGet("assets/{assetId:long}/content")]
	[Perm("assets.view", "moderation.assets")]
	public async Task<IActionResult> Content(long assetId, [FromQuery] int? version, [FromQuery] bool download = false)
	{
		var raw = await ContentBytesAsync(assetId, version);
		if (raw == null) return Missing("No content.");
		var kind = AssetPatcher.Detect(raw);
		var mime = kind == AssetPatcher.Kind.Image ? ImageMime(raw) : kind == AssetPatcher.Kind.XmlModel ? "text/xml" : "application/octet-stream";
		Response.Headers.CacheControl = "private, max-age=60";
		if (download)
		{
			var ext = kind switch { AssetPatcher.Kind.BinaryModel => ".rbxm", AssetPatcher.Kind.XmlModel => ".rbxmx", AssetPatcher.Kind.Mesh => ".mesh", AssetPatcher.Kind.Image => mime == "image/png" ? ".png" : ".jpg", _ => ".bin" };
			return File(raw, mime, assetId + (version != null ? "-v" + version : "") + ext);
		}
		return File(raw, mime);
	}

	public class EditBody { public string? name { get; set; } public bool? isUnlisted { get; set; } }

	[HttpPatch("assets/{assetId:long}")]
	[Perm("assets.edit")]
	public async Task<IActionResult> Edit(long assetId, [FromBody] EditBody b)
	{
		var before = await _i.GetAsync("assetdelivery", "/i1/assets/" + assetId);
		if (before.Body is { } bb) Audit(new { before = new { name = bb.GetProperty("name").GetString(), isUnlisted = bb.GetProperty("isUnlisted").GetBoolean() } });
		return Pass(await _i.CallAsync("assetdelivery", "PATCH", "/i1/assets/" + assetId, new { name = b.name, isUnlisted = b.isUnlisted }));
	}

	public class RevertBody { public int version { get; set; } }

	[HttpPost("assets/{assetId:long}/revert")]
	[Perm("assets.edit")]
	public async Task<IActionResult> Revert(long assetId, [FromBody] RevertBody b) =>
		Pass(await _i.PostAsync("assetdelivery", "/i1/assets/" + assetId + "/revert", new { version = b.version }));

	/// <summary>
	/// Uploads a new version of an existing asset, swapped in atomically (assetdelivery commits the version row and the
	/// current-version bump together). expectedVersion is the version the panel showed: if someone changed the asset in
	/// between this answers 409 instead of silently stacking on top. Name, type, creator and listing are kept.
	/// </summary>
	[HttpPost("assets/{assetId:long}/versions")]
	[Perm("assets.edit")]
	[RequestSizeLimit(100_000_000)]
	public async Task<IActionResult> NewVersion(long assetId, [FromForm] IFormFile file, [FromForm] int? expectedVersion, [FromForm] bool patch = true)
	{
		if (file == null || file.Length == 0) return Bad("File is required.");
		using var ms = new MemoryStream();
		await file.CopyToAsync(ms);
		var bytes = ms.ToArray();
		var refs = new HashSet<long>();
		if (patch)
			try { bytes = AssetPatcher.Patch(bytes, refs); } catch (Exception e) { return Bad("Could not read file: " + e.Message); }
		var r = await _i.CallAsync("assetdelivery", "POST", "/i1/assets/" + assetId + "/versions", new
		{
			contentBase64 = Convert.ToBase64String(bytes),
			expectedVersion,
			approved = true
		}, TimeSpan.FromMinutes(2));
		if (!r.Ok || r.Body is not { } rb) return Pass(r);
		AuditTarget("asset", assetId);
		Audit(new { previousVersion = rb.GetProperty("previousVersion").GetInt32(), version = rb.GetProperty("version").GetInt32(), hash = rb.GetProperty("hash").GetString(), file = file.FileName });
		// old renders were of the old file
		try { await _i.PostAsync("thumbnails", "/i1/cache/prerender", new { kind = "Asset", id = assetId, drop = true }); } catch { }
		return Ok(new
		{
			assetId,
			version = rb.GetProperty("version").GetInt32(),
			previousVersion = rb.GetProperty("previousVersion").GetInt32(),
			size = rb.GetProperty("size").GetInt64(),
			references = refs.OrderBy(x => x).ToList()
		});
	}

	// --- review

	public class ModerateBody { public int status { get; set; } public string? note { get; set; } public bool includeReferences { get; set; } }

	/// <summary>
	/// Approve (0), send back to review (1) or reject (2). Rejecting also takes a listing off sale.
	/// With includeReferences the images a shirt/decal points at get the same decision.
	/// </summary>
	[HttpPost("assets/{assetId:long}/moderate")]
	[Perm("moderation.assets")]
	public async Task<IActionResult> Moderate(long assetId, [FromBody] ModerateBody b)
	{
		var ids = new List<long> { assetId };
		if (b.includeReferences)
		{
			var raw = await ContentBytesAsync(assetId, null);
			if (raw != null && AssetPatcher.Detect(raw) is AssetPatcher.Kind.BinaryModel or AssetPatcher.Kind.XmlModel)
			{
				var refs = new HashSet<long>();
				try { AssetPatcher.Patch(raw, refs); } catch { }
				// images only: meshes are shared by every recolor of a hat (rejecting Poisoned Horns took the mesh of
				// Fiery Horns with it and that one rendered blank)
				foreach (var r in refs.Where(r => r != assetId).Take(20))
				{
					var info = await _i.GetAsync("assetdelivery", "/i1/assets/" + r);
					if (info.Ok && info.Body is { } ib && ib.TryGetProperty("assetTypeId", out var tv) && tv.ValueKind == JsonValueKind.Number && tv.GetInt32() == 1)
						ids.Add(r);
				}
			}
		}
		var results = new List<object>();
		var moderated = new List<long>();
		foreach (var id in ids)
		{
			var r = await _i.PostAsync("assetdelivery", "/i1/assets/" + id + "/moderate", new { status = b.status, moderatorId = AdminId, note = b.note });
			if (!r.Ok)
			{
				if (id == assetId) return Pass(r);
				continue; // a reference that isn't stored here
			}
			moderated.Add(id);
			results.Add(new { id, previous = r.Body?.GetProperty("previousStatus").GetInt32() });
			if (b.status == 2)
			{
				var listing = await _i.GetAsync("catalog", "/i1/items/" + id);
				if (listing.Ok && listing.Body is { } lb && lb.TryGetProperty("isForSale", out var fs) && fs.ValueKind == JsonValueKind.True)
					await _i.CallAsync("catalog", "PUT", "/i1/items/" + id, new { isForSale = false });
			}
		}
		// renders made while in review (reviewers see them) were drawn without the content: assetdelivery won't serve
		// a pending t-shirt graphic or shirt template, so the picture came out empty and stayed cached after approval.
		// dropped after the whole batch so a shirt isn't redrawn while its image is still pending
		// approved ones get every render queued right away
		foreach (var id in moderated)
			try
			{
				if (b.status == 0) await _i.PostAsync("thumbnails", "/i1/cache/prerender", new { kind = "Asset", id, drop = true });
				else await _i.PostAsync("thumbnails", "/i1/cache/rerender", new { kind = "Asset", id });
			}
			catch { }
		Audit(new { assets = results });
		return Ok(new { data = results });
	}

	[HttpGet("moderation/assets/counts")]
	[Perm("moderation.assets")]
	public async Task<IActionResult> Counts() => Pass(await _i.GetAsync("assetdelivery", "/i1/moderation/counts"));

	[HttpGet("moderation/assets/settings")]
	[Perm("moderation.assets", "moderation.settings")]
	public async Task<IActionResult> ReviewSettings() => Pass(await _i.GetAsync("assetdelivery", "/i1/moderation/settings"));

	public class ReviewSettingsBody { public bool reviewUploads { get; set; } public int[]? reviewTypes { get; set; } }

	[HttpPut("moderation/assets/settings")]
	[Perm("moderation.settings")]
	public async Task<IActionResult> SaveReviewSettings([FromBody] ReviewSettingsBody b)
	{
		var before = await _i.GetAsync("assetdelivery", "/i1/moderation/settings");
		Audit(new { before = before.Body });
		return Pass(await _i.CallAsync("assetdelivery", "PUT", "/i1/moderation/settings", new { reviewUploads = b.reviewUploads, reviewTypes = b.reviewTypes ?? Array.Empty<int>() }));
	}

	// --- thumbnails and 3d, through the internal key so pending/rejected assets still render for reviewers

	private async Task<HttpResponseMessage?> ThumbsAsync(string pathAndQuery)
	{
		var svc = await _resolver.GetServiceAsync("thumbnails");
		if (svc == null || !svc.Endpoints.Any()) return null;
		var ep = svc.PickEndpoint();
		var c = _http.CreateClient("thumbs");
		var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + pathAndQuery);
		req.Headers.Add("X-Internal-Key", _config["Internal:AccessKey"] ?? "");
		try { return await c.SendAsync(req); } catch { return null; }
	}

	/// <summary>
	/// Asset thumbnail state for the review pane (Completed with imageUrl, or Pending).
	/// </summary>
	[HttpGet("assets/{assetId:long}/thumbnail")]
	[Perm("assets.view", "moderation.assets")]
	public async Task<IActionResult> Thumbnail(long assetId, [FromQuery] string? size)
	{
		using var res = await ThumbsAsync("/v1/assets?assetIds=" + assetId + "&size=" + Uri.EscapeDataString(size ?? "420x420") + "&format=Png&returnPolicy=PlaceHolder");
		if (res == null) return StatusCode(502);
		var json = await res.Content.ReadAsStringAsync();
		using var doc = JsonDocument.Parse(json);
		var row = doc.RootElement.TryGetProperty("data", out var d) && d.GetArrayLength() > 0 ? d[0] : default;
		if (row.ValueKind != JsonValueKind.Object) return Ok(new { state = "Error" });
		var state = row.GetProperty("state").GetString();
		var url = row.GetProperty("imageUrl").GetString() ?? "";
		// imageUrl points at the public image endpoint which would show "in review"; hand back our own proxy
		return Ok(new { state, imageUrl = state == "Completed" ? "/api/assets/" + assetId + "/thumbnail.png?size=" + Uri.EscapeDataString(size ?? "420x420") + "&v=" + url.GetHashCode() : "" });
	}

	private static readonly HashSet<string> ThumbKinds = new(StringComparer.Ordinal)
		{ "Avatar", "AvatarHeadshot", "AvatarBust", "GameIcon", "GameThumbnail", "PlaceIcon", "GroupIcon", "BundleThumbnail", "BadgeIcon" };

	/// <summary>
	/// Any other thumbnail (avatars, game icons, emblems ...). 404 while it is still rendering, the panel retries.
	/// </summary>
	[HttpGet("thumbs/{kind}/{id:long}.png")]
	public async Task<IActionResult> AnyThumb(string kind, long id, [FromQuery] string? size)
	{
		if (!ThumbKinds.Contains(kind)) return NotFound();
		using var res = await ThumbsAsync("/v1/image/" + kind + "/" + id + "?size=" + Uri.EscapeDataString(size ?? "150x150") + "&format=Png");
		if (res == null || res.StatusCode != System.Net.HttpStatusCode.OK || res.Content.Headers.ContentType?.MediaType != "image/png") return NotFound();
		Response.Headers.CacheControl = "private, max-age=120";
		return File(await res.Content.ReadAsByteArrayAsync(), "image/png");
	}

	[HttpGet("assets/{assetId:long}/thumbnail.png")]
	[Perm("assets.view", "moderation.assets")]
	public async Task<IActionResult> ThumbnailPng(long assetId, [FromQuery] string? size)
	{
		using var res = await ThumbsAsync("/v1/image/Asset/" + assetId + "?size=" + Uri.EscapeDataString(size ?? "420x420") + "&format=Png");
		if (res == null || res.StatusCode != System.Net.HttpStatusCode.OK || res.Content.Headers.ContentType?.MediaType != "image/png") return NotFound();
		Response.Headers.CacheControl = "private, max-age=120";
		return File(await res.Content.ReadAsByteArrayAsync(), "image/png");
	}

	/// <summary>
	/// 3d thumbnail row for an asset (same shape as thumbnails /v1/assets-thumbnail-3d), imageUrl rewritten to our file proxy.
	/// </summary>
	[HttpGet("assets/{assetId:long}/3d")]
	[Perm("assets.view", "moderation.assets")]
	public async Task<IActionResult> ThreeDee(long assetId)
	{
		using var res = await ThumbsAsync("/v1/assets-thumbnail-3d?assetId=" + assetId);
		if (res == null) return StatusCode(502);
		using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		var state = doc.RootElement.TryGetProperty("state", out var s) ? s.GetString() : "Error";
		var url = doc.RootElement.TryGetProperty("imageUrl", out var u) ? u.GetString() ?? "" : "";
		var hash = url.Contains("/3d/") ? url[(url.LastIndexOf('/') + 1)..] : "";
		return Ok(new { state, imageUrl = hash != "" ? "/api/3d/" + hash : "" });
	}

	/// <summary>
	/// 3d pieces by hash (manifest, obj, mtl, textures).
	/// </summary>
	[HttpGet("3d/{hash}")]
	[Perm("assets.view", "moderation.assets", "users.view")]
	public async Task<IActionResult> ThreeDeeFile(string hash)
	{
		if (hash.Length != 32 || hash.Any(ch => !Uri.IsHexDigit(ch))) return NotFound();
		using var res = await ThumbsAsync("/3d/" + hash);
		if (res == null || !res.IsSuccessStatusCode) return NotFound();
		Response.Headers.CacheControl = "private, max-age=31536000, immutable";
		return File(await res.Content.ReadAsByteArrayAsync(), res.Content.Headers.ContentType?.ToString() ?? "application/octet-stream");
	}

	/// <summary>
	/// 3d avatar of a user (user page viewer).
	/// </summary>
	[HttpGet("users/{userId:long}/avatar-3d")]
	[Perm("users.view")]
	public async Task<IActionResult> Avatar3d(long userId)
	{
		using var res = await ThumbsAsync("/v1/users/avatar-3d?userId=" + userId);
		if (res == null) return StatusCode(502);
		using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		var state = doc.RootElement.TryGetProperty("state", out var s) ? s.GetString() : "Error";
		var url = doc.RootElement.TryGetProperty("imageUrl", out var u) ? u.GetString() ?? "" : "";
		var hash = url.Contains("/3d/") ? url[(url.LastIndexOf('/') + 1)..] : "";
		return Ok(new { state, imageUrl = hash != "" ? "/api/3d/" + hash : "" });
	}

	/// <summary>
	/// Avatar worn items of a user.
	/// </summary>
	[HttpGet("users/{userId:long}/wearing")]
	[Perm("users.view")]
	public async Task<IActionResult> Wearing(long userId) =>
		Ok(new { data = await _sql.TryQueryAsync("avatar", "SELECT AssetId, Name, AssetTypeId FROM WornAssets WHERE UserId = @userId ORDER BY AssetTypeId", new { userId }) });

	// --- uploads

	[HttpPost("assets/upload")]
	[Perm("assets.upload")]
	[RequestSizeLimit(100_000_000)]
	public async Task<IActionResult> Upload([FromForm] IFormFile file, [FromForm] string name, [FromForm] int assetTypeId,
		[FromForm] long? assetId, [FromForm] bool list, [FromForm] int? price, [FromForm] bool forSale, [FromForm] string? description, [FromForm] bool unlisted = false)
	{
		if (file == null || file.Length == 0) return Bad("File is required.");
		if (list && !Can("catalog.edit")) return Forbidden("You don't have permission to do that.");
		using var ms = new MemoryStream();
		await file.CopyToAsync(ms);
		var bytes = ms.ToArray();
		// uploads go through the same rewrite as imports
		var refs = new HashSet<long>();
		try { bytes = AssetPatcher.Patch(bytes, refs); } catch (Exception e) { return Bad("Could not read file: " + e.Message); }
		var stored = await _i.CallAsync("assetdelivery", "POST", "/i1/assets", new
		{
			assetId,
			name = string.IsNullOrWhiteSpace(name) ? file.FileName : name.Trim(),
			assetTypeId,
			creatorId = _config.GetValue("Importer:CreatorId", 1L),
			contentBase64 = Convert.ToBase64String(bytes),
			isUnlisted = unlisted,
			approved = true
		}, TimeSpan.FromMinutes(2));
		if (!stored.Ok || stored.Body is not { } sb) return Pass(stored);
		var newId = sb.GetProperty("assetId").GetInt64();
		AuditTarget("asset", newId);
		object? listing = null;
		if (list)
		{
			var l = await _i.CallAsync("catalog", "PUT", "/i1/items/" + newId, new
			{
				name = string.IsNullOrWhiteSpace(name) ? file.FileName : name.Trim(),
				description = description ?? "",
				assetTypeId,
				creatorId = _config.GetValue("Importer:CreatorId", 1L),
				priceRobux = price ?? 0,
				isForSale = forSale
			});
			listing = l.Body;
		}
		return Ok(new { assetId = newId, version = sb.GetProperty("version").GetInt32(), references = refs, listing });
	}
}
