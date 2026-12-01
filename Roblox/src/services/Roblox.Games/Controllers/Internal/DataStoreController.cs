using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Games.Database;

namespace Roblox.Games.Controllers.Internal;

/// <summary>
/// DataStoreService + old Data Persistence for game servers. RCC 0.461 speaks the legacy persistence api
/// (getV2/set/increment/remove/getSortedValues), only ListDataStoresAsync uses /v2/persistence.
/// apiproxy checks the rcc access key and forwards here, stores are per universe (any place of the game).
/// </summary>
[ApiController]
public class DataStoreController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly string _key;

	public DataStoreController(AppDbContext db, IConfiguration config)
	{
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool KeyOk() => !string.IsNullOrEmpty(_key) && string.Equals(Request.Headers["X-Internal-Key"].ToString(), _key, StringComparison.Ordinal);
	private static IActionResult Denied() => new ObjectResult(new { error = "Unauthorized" }) { StatusCode = 403 };
	private static IActionResult Bad(string why) => new BadRequestObjectResult(new { error = why });

	private const int MaxValue = 4 * 1024 * 1024; // 2021 limit was 4MB of json per key

	private async Task<long> UniverseOfAsync(long placeId) =>
		await _db.Places.AsNoTracking().Where(p => p.Id == placeId).Select(p => p.UniverseId).FirstOrDefaultAsync();

	private string? Form(string name) => Request.HasFormContentType && Request.Form.TryGetValue(name, out var v) ? v.ToString() : null;

	private static string Norm(string? type) => type == "sorted" ? "sorted" : "standard";

	private Task<Database.Models.DataStoreEntry?> FindAsync(long u, string type, string name, string scope, string target) =>
		_db.DataStore.FirstOrDefaultAsync(x => x.UniverseId == u && x.Type == type && x.Name == name && x.Scope == scope && x.Target == target);

	// standard stores hand back rcc's own json text, sorted stores the number
	private static object Out(Database.Models.DataStoreEntry e) => e.Type == "sorted" ? e.Number ?? 0 : e.Value;

	/// <summary>
	/// Whether a user may use a game's data stores from studio (play solo, command bar): they can edit the game and
	/// its "Enable Studio Access to API Services" switch is on.
	/// </summary>
	[HttpGet("/i1/studio-api-access")]
	public async Task<IActionResult> StudioApiAccess([FromQuery] long placeId, [FromQuery] long universeId, [FromQuery] long userId)
	{
		if (!KeyOk()) return Denied();
		var uid = universeId > 0 ? universeId : await UniverseOfAsync(placeId);
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == uid);
		var allowed = u != null && u.StudioApiAccess && userId > 0
			&& await HttpContext.RequestServices.GetRequiredService<GameAccess>().CanEditAsync(userId, u);
		return Ok(new { allowed });
	}

	/// <summary>
	/// GetAsync, batched: form qkeys[i].scope / qkeys[i].target / qkeys[i].key. Missing keys are left out.
	/// </summary>
	[HttpPost("/i1/persistence/getV2")]
	public async Task<IActionResult> Get([FromQuery] long placeId, [FromQuery] string? type, [FromQuery] string? scope)
	{
		if (!KeyOk()) return Denied();
		var u = await UniverseOfAsync(placeId);
		if (u == 0) return Bad("Unknown place");
		var t = Norm(type);
		var data = new List<object>();
		for (var i = 0; i < 100; i++)
		{
			var key = Form($"qkeys[{i}].key");
			if (key == null) break;
			var sc = Form($"qkeys[{i}].scope") ?? scope ?? "global";
			var target = Form($"qkeys[{i}].target") ?? "";
			var e = await _db.DataStore.AsNoTracking().FirstOrDefaultAsync(x => x.UniverseId == u && x.Type == t && x.Name == key && x.Scope == sc && x.Target == target);
			if (e != null) data.Add(new { Value = Out(e), Scope = sc, Key = key, Target = target });
		}
		return new JsonResult(new { data }, new System.Text.Json.JsonSerializerOptions());
	}

	/// <summary>
	/// SetAsync (form value), and UpdateAsync's compare and set (expectedValueLength + form expectedValue):
	/// when the stored text isnt what rcc expected, answer with currentValue so it reruns the transform.
	/// </summary>
	[HttpPost("/i1/persistence/set")]
	public async Task<IActionResult> Set([FromQuery] long placeId, [FromQuery] string? key, [FromQuery] string? type, [FromQuery] string? scope,
		[FromQuery] string? target, [FromQuery] int? expectedValueLength)
	{
		if (!KeyOk()) return Denied();
		if (string.IsNullOrEmpty(key)) return Bad("Missing key");
		var u = await UniverseOfAsync(placeId);
		if (u == 0) return Bad("Unknown place");
		var value = Form("value") ?? "";
		if (value.Length > MaxValue) return Bad("Value is too large");
		var t = Norm(type);
		long? num = null;
		if (t == "sorted")
		{
			if (!long.TryParse(value, out var n)) return Bad("Sorted stores only take integers");
			num = n;
		}
		var sc = scope ?? "global";
		var tg = target ?? "";
		var e = await FindAsync(u, t, key, sc, tg);
		if (expectedValueLength != null)
		{
			// rcc sends "" for a key it thinks doesnt exist yet
			var current = e?.Value ?? "";
			if (current != (Form("expectedValue") ?? ""))
				return new JsonResult(new { error = "Value changed", currentValue = e == null ? null : Out(e) }, new System.Text.Json.JsonSerializerOptions());
		}
		var now = DateTime.UtcNow;
		if (e == null)
		{
			e = new Database.Models.DataStoreEntry { UniverseId = u, Type = t, Name = key, Scope = sc, Target = tg, Created = now };
			_db.DataStore.Add(e);
		}
		e.Value = value;
		e.Number = num;
		e.Updated = now;
		try { await _db.SaveChangesAsync(); }
		catch (DbUpdateException) { return Bad("Concurrent write, retry"); } // two servers created the key at once
		return new JsonResult(new { data = Out(e) }, new System.Text.Json.JsonSerializerOptions());
	}

	/// <summary>
	/// IncrementAsync. A missing key starts at 0 like roblox, a non number value is an error.
	/// </summary>
	[HttpPost("/i1/persistence/increment")]
	public async Task<IActionResult> Increment([FromQuery] long placeId, [FromQuery] string? key, [FromQuery] string? type, [FromQuery] string? scope,
		[FromQuery] string? target, [FromQuery] long? value)
	{
		if (!KeyOk()) return Denied();
		if (string.IsNullOrEmpty(key)) return Bad("Missing key");
		var u = await UniverseOfAsync(placeId);
		if (u == 0) return Bad("Unknown place");
		var delta = value ?? (long.TryParse(Form("value"), out var fv) ? fv : 0);
		var t = Norm(type);
		var sc = scope ?? "global";
		var tg = target ?? "";
		var now = DateTime.UtcNow;
		for (var attempt = 0; attempt < 3; attempt++)
		{
			var e = await FindAsync(u, t, key, sc, tg);
			long cur = 0;
			if (e != null && !long.TryParse(e.Value, out cur))
			{
				// json numbers can come back as 1.0, those still count
				if (!double.TryParse(e.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) || d != Math.Floor(d))
					return Bad("Value is not an integer");
				cur = (long)d;
			}
			var next = cur + delta;
			if (e == null)
			{
				e = new Database.Models.DataStoreEntry { UniverseId = u, Type = t, Name = key, Scope = sc, Target = tg, Created = now };
				_db.DataStore.Add(e);
			}
			e.Value = next.ToString(System.Globalization.CultureInfo.InvariantCulture);
			e.Number = t == "sorted" ? next : null;
			e.Updated = now;
			try
			{
				await _db.SaveChangesAsync();
				return new JsonResult(new { data = next }, new System.Text.Json.JsonSerializerOptions());
			}
			catch (DbUpdateException) { _db.ChangeTracker.Clear(); } // lost a create race, read again
		}
		return Bad("Concurrent write, retry");
	}

	/// <summary>
	/// RemoveAsync, answers with the value that was there (null when nothing was).
	/// </summary>
	[HttpPost("/i1/persistence/remove")]
	public async Task<IActionResult> Remove([FromQuery] long placeId, [FromQuery] string? key, [FromQuery] string? type, [FromQuery] string? scope, [FromQuery] string? target)
	{
		if (!KeyOk()) return Denied();
		if (string.IsNullOrEmpty(key)) return Bad("Missing key");
		var u = await UniverseOfAsync(placeId);
		if (u == 0) return Bad("Unknown place");
		var e = await FindAsync(u, Norm(type), key, scope ?? "global", target ?? "");
		if (e == null) return new JsonResult(new { data = (object?)null }, new System.Text.Json.JsonSerializerOptions());
		var old = Out(e);
		_db.DataStore.Remove(e);
		await _db.SaveChangesAsync();
		return new JsonResult(new { data = old }, new System.Text.Json.JsonSerializerOptions());
	}

	/// <summary>
	/// OrderedDataStore:GetSortedAsync. ExclusiveStartKey is just the offset of the next page.
	/// </summary>
	[HttpPost("/i1/persistence/getSortedValues")]
	public async Task<IActionResult> Sorted([FromQuery] long placeId, [FromQuery] string? scope, [FromQuery] string? key, [FromQuery] int pageSize = 50,
		[FromQuery] bool ascending = false, [FromQuery] long? inclusiveMinValue = null, [FromQuery] long? inclusiveMaxValue = null, [FromQuery] string? exclusiveStartKey = null)
	{
		if (!KeyOk()) return Denied();
		if (string.IsNullOrEmpty(key)) return Bad("Missing key");
		if (pageSize < 1 || pageSize > 100) return Bad("PageSize must be within 1 and 100");
		var u = await UniverseOfAsync(placeId);
		if (u == 0) return Bad("Unknown place");
		var sc = scope ?? "global";
		var q = _db.DataStore.AsNoTracking().Where(x => x.UniverseId == u && x.Type == "sorted" && x.Name == key && x.Scope == sc);
		if (inclusiveMinValue != null) q = q.Where(x => x.Number >= inclusiveMinValue);
		if (inclusiveMaxValue != null) q = q.Where(x => x.Number <= inclusiveMaxValue);
		q = ascending ? q.OrderBy(x => x.Number).ThenBy(x => x.Target) : q.OrderByDescending(x => x.Number).ThenBy(x => x.Target);
		var skip = int.TryParse(exclusiveStartKey, out var s) && s > 0 ? s : 0;
		var rows = await q.Skip(skip).Take(pageSize + 1).ToListAsync();
		var more = rows.Count > pageSize;
		return new JsonResult(new
		{
			data = new
			{
				Entries = rows.Take(pageSize).Select(x => new { Target = x.Target, Value = x.Number ?? 0 }),
				ExclusiveStartKey = more ? (skip + pageSize).ToString() : null
			}
		}, new System.Text.Json.JsonSerializerOptions());
	}

	/// <summary>
	/// DataStoreService:ListDataStoresAsync (the one /v2/persistence call 0.461 makes), shaped like the 2022 reference.
	/// </summary>
	[HttpGet("/i1/v2/persistence/{universeId:long}/datastores")]
	public async Task<IActionResult> List(long universeId, [FromQuery] string? prefix, [FromQuery] string? cursor, [FromQuery] int limit = 32)
	{
		if (!KeyOk()) return Denied();
		limit = Math.Clamp(limit, 1, 64);
		var q = _db.DataStore.AsNoTracking().Where(x => x.UniverseId == universeId && x.Type == "standard");
		if (!string.IsNullOrEmpty(prefix)) q = q.Where(x => x.Name.StartsWith(prefix));
		var names = await q.GroupBy(x => x.Name).Select(g => new { name = g.Key, created = g.Min(x => x.Created), updated = g.Max(x => x.Updated) })
			.OrderBy(x => x.name).ToListAsync();
		var skip = int.TryParse(cursor, out var c) && c > 0 ? c : 0;
		var page = names.Skip(skip).Take(limit).ToList();
		return new JsonResult(new
		{
			datastores = page.Select(x => new { name = x.name, createdTime = x.created.ToString("o"), updatedTime = x.updated.ToString("o") }),
			nextPageCursor = skip + limit < names.Count ? (skip + limit).ToString() : ""
		}, new System.Text.Json.JsonSerializerOptions());
	}

	// old Data Persistence: GetBlobUrl hands rcc a url to download the blob from, that download carries no access key, so the url is signed
	private string Sig(long placeId, long userId) =>
		Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(_key), Encoding.UTF8.GetBytes(placeId + ":" + userId)))[..32].ToLowerInvariant();

	/// <summary>
	/// Where to download a player's persisted data.
	/// </summary>
	[HttpGet("/i1/Persistence/GetBlobUrl.ashx")]
	public IActionResult BlobUrl([FromQuery] long placeid, [FromQuery] long userid)
	{
		if (!KeyOk()) return Denied();
		return Content("https://data.rophix.lol/Persistence/GetBlob.ashx?placeid=" + placeid + "&userid=" + userid + "&sig=" + Sig(placeid, userid), "text/plain");
	}

	/// <summary>
	/// The player's blob, empty for a first time player. Public, the signature is the check.
	/// </summary>
	[HttpGet("/i1/Persistence/GetBlob.ashx")]
	public async Task<IActionResult> Blob([FromQuery] long placeid, [FromQuery] long userid, [FromQuery] string? sig)
	{
		if (!KeyOk()) return Denied();
		if (string.IsNullOrEmpty(sig) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(sig), Encoding.UTF8.GetBytes(Sig(placeid, userid)))) return Denied();
		var u = await UniverseOfAsync(placeid);
		var b = await _db.PlayerBlobs.AsNoTracking().FirstOrDefaultAsync(x => x.UniverseId == u && x.UserId == userid);
		return File(b?.Data ?? Array.Empty<byte>(), "application/octet-stream");
	}

	/// <summary>
	/// Saves a player's blob (body is the raw blob).
	/// </summary>
	[HttpPost("/i1/Persistence/SetBlob.ashx")]
	public async Task<IActionResult> SetBlob([FromQuery] long placeid, [FromQuery] long userid)
	{
		if (!KeyOk()) return Denied();
		var u = await UniverseOfAsync(placeid);
		if (u == 0 || userid <= 0) return Bad("Unknown place");
		using var ms = new MemoryStream();
		await Request.Body.CopyToAsync(ms);
		if (ms.Length > MaxValue) return Bad("Blob is too large");
		var b = await _db.PlayerBlobs.FirstOrDefaultAsync(x => x.UniverseId == u && x.UserId == userid);
		if (b == null) _db.PlayerBlobs.Add(b = new Database.Models.PlayerBlob { UniverseId = u, UserId = userid });
		b.Data = ms.ToArray();
		b.Updated = DateTime.UtcNow;
		await _db.SaveChangesAsync();
		return Content("", "text/plain");
	}
}
