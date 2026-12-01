using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Thumbnails.Database;

namespace Roblox.Thumbnails.Controllers;

[ApiController]
public class InternalController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly string _key;
	private readonly Roblox.ServiceDiscovery.IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;

	public InternalController(AppDbContext db, IConfiguration config, Roblox.ServiceDiscovery.IServiceResolver resolver, IHttpClientFactory http)
	{
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
		_resolver = resolver;
		_http = http;
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) &&
		string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);

	private async Task<long> NumberFromAsync(string service, string path, string field)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			if (svc == null || !svc.Endpoints.Any()) return 0;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
			using var res = await client.GetAsync("http://" + ep.Host + ":" + ep.Port + path);
			if (!res.IsSuccessStatusCode) return 0;
			using var doc = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			return doc.RootElement.TryGetProperty(field, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number ? v.GetInt64() : 0;
		}
		catch { return 0; }
	}

	// explicit redraws: renders are reused across users by look, so drop the user's current look too or the
	// same (possibly broken) render comes straight back without rcc ever running
	private async Task<int> DropLookAsync(long userId)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync("avatar");
			if (svc == null || !svc.Endpoints.Any()) return 0;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
			using var res = await client.GetAsync("http://" + ep.Host + ":" + ep.Port + ThumbnailsController.AvatarPath(userId));
			if (!res.IsSuccessStatusCode) return 0;
			using var doc = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			var look = ThumbnailsController.LookHash(doc.RootElement);
			return await _db.AppearanceRenders.Where(x => x.Hash == look).ExecuteDeleteAsync();
		}
		catch { return 0; }
	}

	// renders keyed by a user, outfit, bundle or place id; every other kind is an asset render (Hat, Image, Mesh, Asset3d ...)
	public static readonly HashSet<string> NotAssetKinds = new() { "Avatar", "Closeup", "Avatar3d", "TryOn", "AnimatedManifest", "TryOnBundle", "Outfit", "Bundle", "Place" };

	private Task<int> DropAsync(long id, Func<string, bool> kind) => DropRendersAsync(_db, id, kind);

	// drops the cached renders (and queued work, and the 3-strikes failure count) for some kinds of one target id.
	// renders of it still running get thrown away when they finish (BumpTarget), they may be of the old content
	public static async Task<int> DropRendersAsync(AppDbContext db, long id, Func<string, bool> kind)
	{
		ThumbnailsController.BumpTarget(id);
		var rows = (await db.Renders.Where(x => x.TargetId == id).ToListAsync()).Where(x => kind(x.Kind)).ToList();
		db.Renders.RemoveRange(rows);
		var pend = (await db.Pending.ToListAsync()).Where(x =>
		{
			var parts = x.Key.Split(':');
			return parts.Length > 1 && parts[1] == id.ToString() && kind(parts[0]);
		}).ToList();
		db.Pending.RemoveRange(pend);
		await db.SaveChangesAsync();
		foreach (var k in rows.Select(r => r.Kind).Concat(pend.Select(p => p.Key.Split(':')[0])).Distinct())
			ThumbnailsController.ClearFails(k + ":" + id + ":");
		return rows.Count;
	}

	public class RerenderBody
	{
		public string? kind { get; set; } // Asset, Bundle, Outfit, Place, Game, User, Group, Badge, GamePass
		public long id { get; set; }
	}

	/// <summary>
	/// Admin re-render: forget one item's renders so the next request draws it again.
	/// </summary>
	/// <response code="400">1: Unknown kind or id.</response>
	[HttpPost("/i1/cache/rerender")]
	public async Task<IActionResult> Rerender([FromBody] RerenderBody b)
	{
		if (!KeyOk()) return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };
		if (b.id <= 0) return BadRequest(new { errors = new[] { new { code = 1, message = "Unknown kind or id." } } });
		bool IsAsset(string k) => !NotAssetKinds.Contains(k);
		var removed = 0;
		switch (b.kind)
		{
			case "Asset":
				// a place is an asset too: its game art is the Place render
				removed = await DropAsync(b.id, k => IsAsset(k) || k == "Place");
				break;
			case "Bundle":
				removed = await DropAsync(b.id, k => k is "Bundle" or "TryOnBundle");
				break;
			case "Outfit":
				removed = await DropAsync(b.id, k => k == "Outfit");
				break;
			case "Place":
				removed = await DropAsync(b.id, k => k == "Place");
				break;
			case "Game":
			{
				// root place render, plus the uploaded icon when there is one
				var root = await NumberFromAsync("games", "/i1/universes/" + b.id, "rootPlaceId");
				var icon = await NumberFromAsync("games", "/i1/universes/" + b.id, "iconImageId");
				if (root > 0) removed += await DropAsync(root, k => k == "Place");
				if (icon > 0) removed += await DropAsync(icon, IsAsset);
				break;
			}
			case "User":
				ThumbnailsController.Bump(b.id);
				await DropLookAsync(b.id);
				removed = await DropAsync(b.id, k => k is "Avatar" or "Closeup" or "Avatar3d" or "TryOn" or "AnimatedManifest" or "TryOnBundle");
				break;
			case "Group":
			case "Badge":
			case "GamePass":
			{
				// emblems and icons are image assets
				var image = b.kind == "Group" ? await NumberFromAsync("groups", "/i1/groups/" + b.id, "emblemId")
					: b.kind == "Badge" ? await NumberFromAsync("badges", "/v1/badges/" + b.id, "iconImageId")
					: await NumberFromAsync("games", "/i1/game-passes/" + b.id, "iconImageAssetId");
				if (image > 0) removed = await DropAsync(image, IsAsset);
				break;
			}
			default:
				return BadRequest(new { errors = new[] { new { code = 1, message = "Unknown kind or id." } } });
		}
		return Ok(new { kind = b.kind, id = b.id, removed });
	}

	public class InvalidateBody
	{
		public long userId { get; set; }
		public long? outfitId { get; set; }
		public long? placeId { get; set; }
		public bool fresh { get; set; } // a redraw the user asked for: don't hand back the shared render of this look
	}

	// render kinds that can be flushed wholesale (render settings changed, every thumb of that kind redraws)
	private static readonly HashSet<string> FlushKinds = new() { "AnimationSilhouette" };

	/// <summary>
	/// Drops every cached render of one kind.
	/// </summary>
	[HttpPost("/i1/cache/flush-kind")]
	public async Task<IActionResult> FlushKind([FromQuery] string? kind)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 };
		if (kind == null || !FlushKinds.Contains(kind)) return BadRequest(new { errors = new[] { new { code = 1, message = "Kind can't be flushed." } } });
		var n = await _db.Renders.Where(x => x.Kind == kind).ExecuteDeleteAsync();
		await _db.Pending.Where(x => x.Key.StartsWith(kind + ":")).ExecuteDeleteAsync();
		ThumbnailsController.ClearFails(kind + ":");
		return Ok(new { kind, rows = n });
	}

	/// <summary>
	/// Drops cached thumbs for a user.
	/// </summary>
	/// <response code="403">
	/// 0: Invalid access key
	/// </response>
	[HttpPost("/i1/cache/invalidate")]
	public async Task<IActionResult> Invalidate([FromBody] InvalidateBody body)
	{
		if (string.IsNullOrEmpty(_key) ||
			!string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal))
			return new ObjectResult(new { errors = new[] { new { code = 0, message = "Invalid access key" } } }) { StatusCode = 403 }; // check key

		if (body.placeId != null)
		{
			// new place version, game icons and thumbnails redraw
			var prows = await _db.Renders.Where(x => x.Kind == "Place" && x.TargetId == body.placeId).ToListAsync();
			_db.Renders.RemoveRange(prows);
			_db.Pending.RemoveRange((await _db.Pending.ToListAsync()).Where(x => x.Key.StartsWith("Place:" + body.placeId + ":")));
			ThumbnailsController.ClearFails("Place:" + body.placeId + ":");
			await _db.SaveChangesAsync();
			return Ok(new { removed = prows.Count });
		}

		if (body.outfitId != null)
		{
			// outfit changed, drop its renders so the next poll redraws it
			var orows = await _db.Renders.Where(x => x.Kind == "Outfit" && x.TargetId == body.outfitId).ToListAsync();
			_db.Renders.RemoveRange(orows);
			var opend = (await _db.Pending.ToListAsync()).Where(x => x.Key.StartsWith("Outfit:" + body.outfitId + ":"));
			_db.Pending.RemoveRange(opend);
			ThumbnailsController.ClearFails("Outfit:" + body.outfitId + ":");
			await _db.SaveChangesAsync();
			if (body.userId == 0) return Ok(new { removed = orows.Count });
		}

		ThumbnailsController.Bump(body.userId);
		if (body.fresh && body.userId > 0) await DropLookAsync(body.userId);
		var kinds = new[] { "Avatar", "Closeup", "Avatar3d", "TryOn", "AnimatedManifest", "TryOnBundle" };
		foreach (var k in kinds) ThumbnailsController.ClearFails(k + ":" + body.userId + ":");
		var rows = await _db.Renders
			.Where(x => x.TargetId == body.userId && kinds.Contains(x.Kind))
			.ToListAsync();
		_db.Renders.RemoveRange(rows);
		var mid = ":" + body.userId + ":"; // LIKE in sql, exact kind prefix checked here, not the whole table every avatar change
		var pend = await _db.Pending.Where(x => x.Key.Contains(mid)).ToListAsync();
		_db.Pending.RemoveRange(pend.Where(x => kinds.Any(k => x.Key.StartsWith(k + mid))));
		await _db.SaveChangesAsync();
		return Ok(new { removed = rows.Count });
	}
}
