using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Avatar.Database;
using Roblox.ServiceDiscovery;
using System.Text;
using System.Text.Json;

namespace Roblox.Avatar.Controllers;

[ApiController]
public class AvatarController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public AvatarController(AppDbContext db, AuthClient auth, IServiceResolver resolver,
		IHttpClientFactory http, IConfiguration config, Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_filter = filter;
		_db = db;
		_auth = auth;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private async Task InvalidateAsync(long userId, long? outfitId = null, bool fresh = false)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync("thumbnails"); // drop cached thumbs
			if (svc == null || !svc.Endpoints.Any()) return;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
			client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
			using var res = await client.PostAsync("/i1/cache/invalidate",
				new StringContent(JsonSerializer.Serialize(new { userId, outfitId, fresh }), Encoding.UTF8, "application/json"));
		}
		catch { }
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	private static IActionResult Fail(int status, int code, string message) => new ObjectResult(
		new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private static IActionResult Missing() => new ObjectResult(
		new { errors = new[] { new { code = 0, message = "The avatar is invalid." } } }) { StatusCode = 404 };

	private async Task<long?> MeAsync()
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]); // check session
		return check?.UserId;
	}

	// talks to owning services, never their databases
	private async Task<JsonDocument?> CallAsync(string service, string method, string path, object? body = null)
	{
		Service? svc;
		try { svc = await _resolver.GetServiceAsync(service); }
		catch { return null; }
		if (svc == null || !svc.Endpoints.Any()) return null;
		var ep = svc.PickEndpoint();
		using var client = _http.CreateClient();
		client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
		client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
		using var req = new HttpRequestMessage(new HttpMethod(method), path);
		if (body != null)
			req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
		using var res = await client.SendAsync(req);
		if (!res.IsSuccessStatusCode) return null;
		return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
	}

	private async Task<Database.Models.UserAvatar> EnsureAsync(long userId)
	{
		var a = await _db.Avatars.FindAsync(userId);
		if (a == null)
		{
			a = new Database.Models.UserAvatar { UserId = userId };
			_db.Avatars.Add(a);
			try
			{
				await _db.SaveChangesAsync();
				// we made it, so it's a new account: dress it like roblox did at sign up
				try { await StarterAsync(a); }
				catch (Exception) { } // a plain default avatar beats a broken avatar page
				// the bare row was visible while the starter look went on, a thumb drawn from it in that window
				// (profile + thumbnails load together on a new account) would stick: drop it and any render in flight
				await InvalidateAsync(userId);
			}
			catch (Microsoft.EntityFrameworkCore.DbUpdateException)
			{
				// two requests made it at once (PK_Avatars), take the one that won
				_db.Entry(a).State = Microsoft.EntityFrameworkCore.EntityState.Detached;
				a = await _db.Avatars.FindAsync(userId) ?? throw new InvalidOperationException("avatar row vanished");
			}
		}
		return a;
	}

	private record StarterItem(long Id, int TypeId, string Name);
	private record Starter(StarterItem[] Items, int Head, int Torso, int Arms, int Legs);

	private static readonly StarterItem Smile = new(144075659, 18, "Smile");

	// roblox's starter avatars by sign up gender: male "bacon hair", female "acorn hair", none picked Skyler.
	// colors are the bundles' own outfits (238 Man, 239 Woman, 687 Skyler)
	private static readonly Dictionary<int, Starter> Starters = new()
	{
		[2] = new(new StarterItem[]
		{
			new(63690008, 41, "Pal Hair"), Smile, new(144076358, 11, "Blue and Black Motorcycle Shirt"), new(144076760, 12, "Dark Green Jeans"),
			new(86500008, 27, "Man Torso"), new(86500036, 28, "Man Right Arm"), new(86500054, 29, "Man Left Arm"), new(86500064, 30, "Man Left Leg"), new(86500078, 31, "Man Right Leg")
		}, 1001, 359, 1001, 153),
		[3] = new(new StarterItem[]
		{
			new(62724852, 41, "Chestnut Bun"), Smile, new(144076436, 11, "Grey Striped Shirt with Denim Jacket"), new(144076512, 12, "Pink Jeans"),
			new(86499666, 27, "Woman Torso"), new(86499698, 28, "Woman Right Arm"), new(86499716, 29, "Woman Left Arm"), new(86499753, 30, "Woman Left Leg"), new(86499793, 31, "Woman Right Leg")
		}, 1001, 5, 1001, 359),
		[1] = new(new StarterItem[]
		{
			new(1772336109, 8, "Down to Earth Hair"), Smile, new(4047884939, 11, "My Favorite Pizza Shirt"), new(382537569, 12, "Black Jeans"),
			new(4637151279, 27, "NeoClassic C v2 - Torso"), new(4637120775, 28, "NeoClassic C v2 - Right Arm"), new(4637119437, 29, "NeoClassic C v2 - Left Arm"),
			new(4637120072, 30, "NeoClassic C v2 - Left Leg"), new(4637122096, 31, "NeoClassic C v2 - Right Leg")
		}, 1001, 334, 1001, 1),
	};

	private async Task StarterAsync(Database.Models.UserAvatar a)
	{
		using var demo = await CallAsync("accountinformation", "GET", "/i1/users/" + a.UserId + "/demographics");
		var gender = demo != null && demo.RootElement.TryGetProperty("gender", out var g) && g.ValueKind == JsonValueKind.Number ? g.GetInt32() : 1;
		if (!Starters.TryGetValue(gender, out var s)) s = Starters[1];
		foreach (var item in s.Items)
		{
			using var owns = await CallAsync("inventory", "GET", "/i1/ownerships/check?userId=" + a.UserId + "&assetId=" + item.Id);
			var has = owns != null && owns.RootElement.TryGetProperty("owns", out var o) && o.ValueKind == JsonValueKind.True;
			if (!has) (await CallAsync("inventory", "POST", "/i1/ownerships", new { userId = a.UserId, assetId = item.Id, assetTypeId = item.TypeId, name = item.Name, limited = false }))?.Dispose();
			_db.WornAssets.Add(new Database.Models.WornAsset { UserId = a.UserId, AssetId = item.Id, Name = item.Name, AssetTypeId = item.TypeId });
		}
		a.HeadColorId = s.Head;
		a.TorsoColorId = s.Torso;
		a.LeftArmColorId = a.RightArmColorId = s.Arms;
		a.LeftLegColorId = a.RightLegColorId = s.Legs;
		await _db.SaveChangesAsync();
	}

	// 2021 avatar-rules defaultClothingAssetLists, same index for shirt and pants
	private static readonly long[] DefaultShirts = { 855776103, 855760101, 855766176, 855777286, 855768342, 855779323, 855773575, 855778084 };
	private static readonly long[] DefaultPants = { 855783877, 855780360, 855781078, 855782781, 855781508, 855785499, 855782253, 855784936 };

	// near naked avatars get placeholder clothing: no pants -> default pants, no shirt or t-shirt -> default shirt
	private static (long? shirt, long? pants) DefaultClothing(IEnumerable<Database.Models.WornAsset> worn, long userId)
	{
		var types = worn.Select(x => x.AssetTypeId).ToHashSet();
		var i = (int)(Math.Abs(userId) % DefaultShirts.Length); // stable per user
		return (types.Contains(11) || types.Contains(2) ? null : DefaultShirts[i], types.Contains(12) ? null : DefaultPants[i]);
	}

	private async Task<object> AvatarRowAsync(Database.Models.UserAvatar a, bool withDefaults = false)
	{
		var worn = await _db.WornAssets.Where(x => x.UserId == a.UserId).ToListAsync();
		var (dShirt, dPants) = DefaultClothing(worn, a.UserId);
		var assets = worn.Select(x => new { id = x.AssetId, name = x.Name, assetType = new { id = x.AssetTypeId, name = "" } }).ToList();
		// renders (arbiter) ask for the placeholders in the list, the editor keeps only what you wear
		if (withDefaults && dShirt != null) assets.Add(new { id = dShirt.Value, name = "Default Shirt", assetType = new { id = 11, name = "" } });
		if (withDefaults && dPants != null) assets.Add(new { id = dPants.Value, name = "Default Pants", assetType = new { id = 12, name = "" } });
		var emotes = await _db.Emotes.Where(x => x.UserId == a.UserId).OrderBy(x => x.Position).ToListAsync();
		return new
		{
			scales = new
			{
				height = a.Height,
				width = a.Width,
				head = a.Head,
				depth = a.Depth,
				proportion = a.Proportion,
				bodyType = a.BodyType
			},
			playerAvatarType = a.PlayerAvatarType,
			bodyColors = new
			{
				headColorId = a.HeadColorId,
				torsoColorId = a.TorsoColorId,
				rightArmColorId = a.RightArmColorId,
				leftArmColorId = a.LeftArmColorId,
				rightLegColorId = a.RightLegColorId,
				leftLegColorId = a.LeftLegColorId
			},
			assets,
			defaultShirtApplied = dShirt != null,
			defaultPantsApplied = dPants != null,
			emotes = emotes.Select(e => new { assetId = e.AssetId, assetName = e.Name, position = e.Position }).ToList()
		};
	}

	private async Task<(bool ok, string name, int typeId)> OwnsAsync(long userId, long assetId)
	{
		if (await HttpContext.RequestServices.GetRequiredService<HiddenAssets>().IsHiddenAsync(assetId)) return (false, "", 0); // next version of an unopened gift
		using var own = await CallAsync("inventory", "GET",
			"/i1/ownerships/check?userId=" + userId + "&assetId=" + assetId);
		if (own == null || !own.RootElement.TryGetProperty("owns", out var o) || o.ValueKind != JsonValueKind.True)
			return (false, "", 0);
		using var info = await CallAsync("assetdelivery", "GET", "/i1/assets/" + assetId);
		if (info == null) return (false, "", 0);
		var root = info.RootElement;
		return (true,
			root.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
			root.TryGetProperty("assetTypeId", out var t) ? t.GetInt32() : 0);
	}

	// recent list group, matches the editor's recent tab menus
	internal static string ListTypeOf(int typeId) => typeId switch
	{
		8 or (>= 41 and <= 47) => "Accessories",
		2 or 11 or 12 or 19 => "Clothing",
		17 or 18 or (>= 27 and <= 32) => "BodyParts",
		>= 48 and <= 56 => "AvatarAnimations",
		_ => "Other"
	};

	// newest wear goes on top, one row per asset
	private async Task TrackRecentAsync(long userId, IEnumerable<(long id, string name, int typeId)> items)
	{
		foreach (var (id, name, typeId) in items)
		{
			var old = await _db.RecentItems.Where(x => x.UserId == userId && x.AssetId == id).ToListAsync();
			_db.RecentItems.RemoveRange(old);
			_db.RecentItems.Add(new Database.Models.RecentItem
			{ UserId = userId, AssetId = id, Name = name, AssetTypeId = typeId, ListType = ListTypeOf(typeId), Created = DateTime.UtcNow });
		}
		await _db.SaveChangesAsync();
	}

	private const int EmoteAssetType = 61;

	/// <summary>
	/// Gets the authenticated user's equipped emotes.
	/// </summary>
	[HttpGet("/v1/emotes")]
	public async Task<IActionResult> Emotes()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var rows = await _db.Emotes.Where(x => x.UserId == me.Value).OrderBy(x => x.Position).ToListAsync();
		return Ok(rows.Select(e => new { assetId = e.AssetId, assetName = e.Name, position = e.Position }));
	}

	/// <summary>
	/// Puts an owned emote in a wheel slot (1-8), replacing what was there.
	/// </summary>
	/// <response code="400">1: Invalid position. 2: Asset is not an emote.</response>
	/// <response code="403">3: You don't own that emote.</response>
	[HttpPost("/v1/emotes/{assetId}/{position}")]
	public async Task<IActionResult> EquipEmote(long assetId, int position)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (position < 1 || position > 8) return Fail(400, 1, "Invalid position.");
		var (ok, name, typeId) = await OwnsAsync(me.Value, assetId);
		if (!ok) return Fail(403, 3, "You don't own that emote.");
		if (typeId != EmoteAssetType) return Fail(400, 2, "Asset is not an emote.");
		// one slot per emote and one emote per slot
		_db.Emotes.RemoveRange(await _db.Emotes.Where(x => x.UserId == me.Value && (x.Position == position || x.AssetId == assetId)).ToListAsync());
		_db.Emotes.Add(new Database.Models.UserEmote { UserId = me.Value, Position = position, AssetId = assetId, Name = name });
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Replaces the whole emote wheel (app avatar editor). Body is [{assetId, position}] or {emotes: [...]}, unowned ones are skipped.
	/// </summary>
	[HttpPost("/v1/emotes/set-all-emotes")]
	public async Task<IActionResult> SetAllEmotes([FromBody] JsonElement body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var list = body.ValueKind == JsonValueKind.Array ? body
			: body.ValueKind == JsonValueKind.Object && body.TryGetProperty("emotes", out var e) && e.ValueKind == JsonValueKind.Array ? e : default;
		if (list.ValueKind != JsonValueKind.Array) return Fail(400, 1, "Invalid request.");
		var rows = new List<Database.Models.UserEmote>();
		foreach (var x in list.EnumerateArray())
		{
			if (!x.TryGetProperty("assetId", out var a) || !a.TryGetInt64(out var assetId)) continue;
			if (!x.TryGetProperty("position", out var p) || !p.TryGetInt32(out var position) || position < 1 || position > 8) continue;
			if (rows.Any(r => r.Position == position || r.AssetId == assetId)) continue;
			var (ok, name, typeId) = await OwnsAsync(me.Value, assetId);
			if (!ok || typeId != EmoteAssetType) continue;
			rows.Add(new Database.Models.UserEmote { UserId = me.Value, Position = position, AssetId = assetId, Name = name });
		}
		_db.Emotes.RemoveRange(await _db.Emotes.Where(x => x.UserId == me.Value).ToListAsync());
		_db.Emotes.AddRange(rows);
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Clears a wheel slot.
	/// </summary>
	[HttpDelete("/v1/emotes/{position}")]
	public async Task<IActionResult> UnequipEmote(int position)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (position < 1 || position > 8) return Fail(400, 1, "Invalid position.");
		_db.Emotes.RemoveRange(await _db.Emotes.Where(x => x.UserId == me.Value && x.Position == position).ToListAsync());
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Gets own avatar.
	/// </summary>
	[HttpGet("/v1/avatar")]
	public async Task<IActionResult> Mine()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		return Ok(await AvatarRowAsync(await EnsureAsync(me.Value)));
	}

	/// <summary>
	/// Gets a user's avatar.
	/// </summary>
	[HttpGet("/v1/users/{userId}/avatar")]
	public async Task<IActionResult> Their(long userId, [FromQuery] bool includeDefaultClothing = false) =>
		Ok(await AvatarRowAsync(await EnsureAsync(userId), includeDefaultClothing));

	/// <summary>
	/// Gets worn asset ids.
	/// </summary>
	[HttpGet("/v1/users/{userId}/currently-wearing")]
	public async Task<IActionResult> Wearing(long userId)
	{
		await EnsureAsync(userId);
		var ids = await _db.WornAssets.Where(x => x.UserId == userId).Select(x => x.AssetId).ToListAsync();
		return Ok(new { assetIds = ids });
	}

	/// <summary>
	/// Wears an asset. Must own.
	/// </summary>
	[HttpPost("/v1/avatar/assets/{assetId}/wear")]
	public async Task<IActionResult> Wear(long assetId, [FromServices] IWebHostEnvironment env)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var (ok, name, typeId) = await OwnsAsync(me.Value, assetId);
		if (!ok) return Missing();
		if (!await _db.WornAssets.AnyAsync(x => x.UserId == me.Value && x.AssetId == assetId))
		{
			// slot full (1 t-shirt, 3 hats...), the oldest of that type comes off
			if (MaxPerType(env).TryGetValue(typeId, out var max))
			{
				var same = await _db.WornAssets.Where(x => x.UserId == me.Value && x.AssetTypeId == typeId).OrderBy(x => x.Id).ToListAsync();
				if (max == 0) return Missing();
				if (same.Count >= max) _db.WornAssets.RemoveRange(same.Take(same.Count - max + 1));
			}
			_db.WornAssets.Add(new Database.Models.WornAsset
			{ UserId = me.Value, AssetId = assetId, Name = name, AssetTypeId = typeId });
			await _db.SaveChangesAsync();
			await TrackRecentAsync(me.Value, new[] { (assetId, name, typeId) });
			await InvalidateAsync(me.Value);
		}
		return Ok(new { success = true });
	}

	/// <summary>
	/// Removes a worn asset.
	/// </summary>
	[HttpPost("/v1/avatar/assets/{assetId}/remove")]
	public async Task<IActionResult> Remove(long assetId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var w = await _db.WornAssets.FirstOrDefaultAsync(x => x.UserId == me.Value && x.AssetId == assetId);
		if (w != null)
		{
			_db.WornAssets.Remove(w);
			await _db.SaveChangesAsync();
			await InvalidateAsync(me.Value);
		}
		return Ok(new { success = true });
	}

	public class AssetIdsBody
	{
		public List<long>? assetIds { get; set; }
	}

	/// <summary>
	/// Sets all worn assets. Must own each.
	/// </summary>
	[HttpPost("/v1/avatar/set-wearing-assets")]
	public async Task<IActionResult> SetWearing([FromBody] AssetIdsBody body, [FromServices] IWebHostEnvironment env)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var bad = new List<long>();
		var good = new List<(long id, string name, int typeId)>();
		foreach (var id in body.assetIds ?? new())
		{
			var (ok, name, typeId) = await OwnsAsync(me.Value, id);
			if (ok) good.Add((id, name, typeId));
			else bad.Add(id);
		}
		// 2021 rules: maxNumber per asset type (1 t-shirt, 3 hats...), newest wins since the editor appends
		var max = MaxPerType(env);
		var kept = new List<(long id, string name, int typeId)>();
		var count = new Dictionary<int, int>();
		foreach (var g in Enumerable.Reverse(good).DistinctBy(g => g.id))
		{
			var n = count.GetValueOrDefault(g.typeId);
			if (max.TryGetValue(g.typeId, out var m) && n >= m) continue;
			count[g.typeId] = n + 1;
			kept.Add(g);
		}
		kept.Reverse();
		good = kept;
		var old = await _db.WornAssets.Where(x => x.UserId == me.Value).ToListAsync();
		var wasWorn = old.Select(x => x.AssetId).ToHashSet();
		_db.WornAssets.RemoveRange(old);
		foreach (var g in good)
			_db.WornAssets.Add(new Database.Models.WornAsset
			{ UserId = me.Value, AssetId = g.id, Name = g.name, AssetTypeId = g.typeId });
		await _db.SaveChangesAsync();
		await TrackRecentAsync(me.Value, good.Where(g => !wasWorn.Contains(g.id)));
		await InvalidateAsync(me.Value);
		return Ok(new
		{
			invalidAssets = bad.Select(x => new { id = x }).ToList(),
			invalidAssetIds = bad,
			success = bad.Count == 0
		});
	}

	public class BodyColorsBody
	{
		public int headColorId { get; set; }
		public int torsoColorId { get; set; }
		public int rightArmColorId { get; set; }
		public int leftArmColorId { get; set; }
		public int rightLegColorId { get; set; }
		public int leftLegColorId { get; set; }
	}

	/// <summary>
	/// Sets body colors.
	/// </summary>
	[HttpPost("/v1/avatar/set-body-colors")]
	public async Task<IActionResult> SetColors([FromBody] BodyColorsBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var a = await EnsureAsync(me.Value);
		a.HeadColorId = body.headColorId;
		a.TorsoColorId = body.torsoColorId;
		a.RightArmColorId = body.rightArmColorId;
		a.LeftArmColorId = body.leftArmColorId;
		a.RightLegColorId = body.rightLegColorId;
		a.LeftLegColorId = body.leftLegColorId;
		await _db.SaveChangesAsync();
		await InvalidateAsync(me.Value);
		return Ok(new { success = true });
	}

	public class ScalesBody
	{
		public double height { get; set; } = 1;
		public double width { get; set; } = 1;
		public double head { get; set; } = 1;
		public double depth { get; set; } = 1;
		public double proportion { get; set; } = 0;
		public double bodyType { get; set; } = 0;
	}

	// clamped and snapped to the editor's 0.01 step; NaN/inf fall back to the low end
	private static double Clamp(double v, double lo, double hi) =>
		double.IsFinite(v) ? Math.Round(Math.Max(lo, Math.Min(hi, v)), 2) : lo;

	/// <summary>
	/// Sets scales.
	/// </summary>
	[HttpPost("/v1/avatar/set-scales")]
	public async Task<IActionResult> SetScales([FromBody] ScalesBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var a = await EnsureAsync(me.Value);
		var height = Clamp(body.height, 0.9, 1.05);
		var width = Clamp(body.width, 0.7, 1);
		var head = Clamp(body.head, 0.95, 1);
		var depth = Clamp(body.depth, 0.9, 1);
		var proportion = Clamp(body.proportion, 0, 1);
		var bodyType = Clamp(body.bodyType, 0, 1);
		// same look as now (out of range spam clamps to the same edges): no write, no thumbnail invalidation, no render
		if (a.Height == height && a.Width == width && a.Head == head && a.Depth == depth && a.Proportion == proportion && a.BodyType == bodyType)
			return Ok(new { success = true });
		a.Height = height;
		a.Width = width;
		a.Head = head;
		a.Depth = depth;
		a.Proportion = proportion;
		a.BodyType = bodyType;
		await _db.SaveChangesAsync();
		await InvalidateAsync(me.Value);
		return Ok(new { success = true });
	}

	public class AvatarTypeBody
	{
		public string? playerAvatarType { get; set; }
	}

	/// <summary>
	/// Sets avatar type.
	/// </summary>
	[HttpPost("/v1/avatar/set-player-avatar-type")]
	public async Task<IActionResult> SetType([FromBody] AvatarTypeBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (body.playerAvatarType != "R6" && body.playerAvatarType != "R15")
			return BadRequest(new { errors = new[] { new { code = 0, message = "Invalid avatar type." } } });
		var a = await EnsureAsync(me.Value);
		a.PlayerAvatarType = body.playerAvatarType;
		await _db.SaveChangesAsync();
		await InvalidateAsync(me.Value);
		return Ok(new { success = true });
	}

	/// <summary>
	/// Queues a thumbnail redraw. Accepted until thumbnails renders.
	/// </summary>
	[HttpPost("/v1/avatar/redraw-thumbnail")]
	public async Task<IActionResult> Redraw()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		// floodcheck like 2021, one redraw per 30s
		var now = DateTime.UtcNow;
		if (_redraws.TryGetValue(me.Value, out var last) && now - last < TimeSpan.FromSeconds(30))
			return StatusCode(429, new { errors = new[] { new { code = 1, message = "Too many redraws." } } });
		_redraws[me.Value] = now;
		await InvalidateAsync(me.Value, fresh: true); // next thumb poll rerenders, not from the shared look cache
		return Ok(new { success = true });
	}

	private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, DateTime> _redraws = new();

	private static readonly Dictionary<int, string> AnimProps = new()
	{
		{ 48, "climb" }, { 50, "fall" }, { 51, "idle" }, { 52, "jump" },
		{ 53, "run" }, { 54, "swim" }, { 55, "walk" }, { 56, "pose" }
	};

	private const int GearAssetType = 19;

	// 2021 avatar-fetch body: worn items in assetAndAssetTypeIds, animations by slot, emotes apart
	private static object FetchBody(string rig, int[] colors, double[] scales, List<(long id, int type)> worn,
		bool dShirt, bool dPants, object emotes, List<long>? gearVersionIds = null)
	{
		var anims = worn.Where(x => AnimProps.ContainsKey(x.type)).GroupBy(x => AnimProps[x.type]).ToDictionary(g => g.Key, g => g.First().id);
		var items = worn.Where(x => x.type != EmoteAssetType && !AnimProps.ContainsKey(x.type)).ToList();
		return new
		{
			resolvedAvatarType = rig,
			equippedGearVersionIds = Array.Empty<long>(),
			// game servers clone these into StarterGear + Backpack (PlayerCharacterLoader / setGearBackpack)
			backpackGearVersionIds = (IEnumerable<long>?)gearVersionIds ?? Array.Empty<long>(),
			assetAndAssetTypeIds = items.Select(x => new { assetId = x.id, assetTypeId = x.type }).ToList(),
			defaultShirtApplied = dShirt,
			defaultPantsApplied = dPants,
			animationAssetIds = anims,
			bodyColors = new
			{
				headColorId = colors[0],
				torsoColorId = colors[1],
				leftArmColorId = colors[2],
				rightArmColorId = colors[3],
				leftLegColorId = colors[4],
				rightLegColorId = colors[5]
			},
			scales = new
			{
				Height = scales[0],
				Width = scales[1],
				Head = scales[2],
				Depth = scales[3],
				Proportion = scales[4],
				BodyType = scales[5]
			},
			emotes
		};
	}

	/// <summary>
	/// Avatar for game servers and renders, what CharacterAppearance loads characters from.
	/// </summary>
	[HttpGet("/v1/avatar-fetch")]
	[HttpGet("/v1.1/avatar-fetch")]
	public async Task<IActionResult> Fetch([FromQuery] long userId, [FromQuery] long? placeId)
	{
		var a = await EnsureAsync(userId);
		var worn = await _db.WornAssets.Where(x => x.UserId == userId).ToListAsync();
		var list = worn.Select(x => (id: x.AssetId, type: x.AssetTypeId)).ToList();
		// naked avatars get the placeholder shirt/pants in game too, like 2021
		var (dShirt, dPants) = DefaultClothing(worn, userId);
		if (dShirt != null) list.Add((dShirt.Value, 11));
		if (dPants != null) list.Add((dPants.Value, 12));
		var emotes = (await _db.Emotes.Where(x => x.UserId == userId).OrderBy(x => x.Position).ToListAsync())
			.Select(e => new { assetId = e.AssetId, assetName = e.Name, position = e.Position }).ToList();
		var rig = a.PlayerAvatarType;
		List<long>? gearVersions = null;
		var scales = new[] { a.Height, a.Width, a.Head, a.Depth, a.Proportion, a.BodyType };
		if (placeId is > 0)
		{
			// the game's studio avatar settings: forced rig, scale ranges, standard animations, forced parts/clothing
			using var game = await CallAsync("games", "GET", "/i1/places/" + placeId + "/avatar-settings");
			if (game != null)
			{
				var g = game.RootElement;
				var type = g.TryGetProperty("avatarType", out var at) ? at.GetString() : null;
				if (type == "MorphToR6") rig = "R6";
				else if (type == "MorphToR15") rig = "R15";
				string[] keys = { "height", "width", "head", "", "proportion", "bodyType" };
				for (var i = 0; i < keys.Length; i++)
				{
					if (keys[i] == "") continue; // depth follows width in game
					if (g.TryGetProperty("minScales", out var mn) && mn.TryGetProperty(keys[i], out var lo) && lo.ValueKind == JsonValueKind.Number) scales[i] = Math.Max(scales[i], lo.GetDouble());
					if (g.TryGetProperty("maxScales", out var mx) && mx.TryGetProperty(keys[i], out var hi) && hi.ValueKind == JsonValueKind.Number) scales[i] = Math.Min(scales[i], hi.GetDouble());
				}
				if (g.TryGetProperty("animationType", out var an) && an.GetString() == "Standard")
					list.RemoveAll(x => AnimProps.ContainsKey(x.type));
				// worn gear (type 19): in game it goes to the backpack as asset versions, never onto the character
				var gear = list.Where(x => x.type == GearAssetType).Select(x => x.id).ToList();
				list.RemoveAll(x => x.type == GearAssetType);
				if (gear.Count > 0 && g.TryGetProperty("allowGear", out var ag) && ag.ValueKind == JsonValueKind.True)
				{
					gearVersions = new List<long>();
					foreach (var gid in gear)
					{
						using var vers = await CallAsync("assetdelivery", "GET", "/i1/assets/" + gid + "/versions");
						var last = vers?.RootElement.GetProperty("data").EnumerateArray().LastOrDefault();
						if (last is { ValueKind: JsonValueKind.Object } v) gearVersions.Add(v.GetProperty("id").GetInt64());
					}
				}
				if (g.TryGetProperty("overrides", out var ov) && ov.ValueKind == JsonValueKind.Array)
					foreach (var o in ov.EnumerateArray())
					{
						var t = o.GetProperty("assetTypeID").GetInt32();
						var id = o.GetProperty("assetID").GetInt64();
						list.RemoveAll(x => x.type == t);
						list.Add((id, t));
						if (t == 11) dShirt = null;
						if (t == 12) dPants = null;
					}
			}
		}
		return Ok(FetchBody(rig,
			new[] { a.HeadColorId, a.TorsoColorId, a.LeftArmColorId, a.RightArmColorId, a.LeftLegColorId, a.RightLegColorId },
			scales, list, dShirt != null, dPants != null, emotes, gearVersions));
	}

	/// <summary>
	/// Gets outfits page.
	/// </summary>
	[HttpGet("/v1/users/{userId}/outfits")]
	public async Task<IActionResult> Outfits(long userId, [FromQuery] int? page,
		[FromQuery] int? itemsPerPage, [FromQuery] bool? isEditable)
	{
		var p = Math.Max(1, page ?? 1);
		var per = itemsPerPage switch { 25 or 50 or 100 => itemsPerPage.Value, _ => 25 };
		var q = _db.Outfits.Where(x => x.UserId == userId);
		if (isEditable != null) q = q.Where(x => x.IsEditable == isEditable.Value);
		var total = await q.CountAsync();
		var rows = await q.OrderByDescending(x => x.Id).Skip((p - 1) * per).Take(per).ToListAsync();
		return Ok(new
		{
			data = rows.Select(x => new { id = x.Id, name = x.Name, isEditable = x.IsEditable }).ToList(),
			total
		});
	}

	private async Task<object> OutfitDetailsAsync(Database.Models.Outfit o)
	{
		var items = await _db.OutfitAssets.Where(x => x.OutfitId == o.Id).ToListAsync();
		var colors = JsonSerializer.Deserialize<Dictionary<string, int>>(o.BodyColorsJson)
			?? new Dictionary<string, int>();
		var scale = JsonSerializer.Deserialize<Dictionary<string, double>>(o.ScaleJson)
			?? new Dictionary<string, double>();
		return new
		{
			id = o.Id,
			name = o.Name,
			assets = items.Select(x => new
			{
				id = x.AssetId,
				name = x.Name,
				assetType = new { id = x.AssetTypeId, name = "" }
			}).ToList(),
			bodyColors = colors,
			scale = scale,
			playerAvatarType = o.PlayerAvatarType,
			isEditable = o.IsEditable
		};
	}

	/// <summary>
	/// Gets outfit details.
	/// </summary>
	[HttpGet("/v1/outfits/{userOutfitId}/details")]
	public async Task<IActionResult> OutfitDetails(long userOutfitId)
	{
		var o = await _db.Outfits.FindAsync(userOutfitId);
		if (o == null) return Missing();
		return Ok(await OutfitDetailsAsync(o));
	}

	public class OutfitBody
	{
		public string? name { get; set; }
		public Dictionary<string, int>? bodyColors { get; set; }
		public List<long>? assetIds { get; set; }
		public Dictionary<string, double>? scale { get; set; }
		public string? playerAvatarType { get; set; }
	}

	private async Task<(Database.Models.Outfit o, List<long> bad)> SaveOutfitAsync(
		Database.Models.Outfit o, OutfitBody body, long userId)
	{
		if (body.name != null) o.Name = body.name;
		if (body.bodyColors != null) o.BodyColorsJson = JsonSerializer.Serialize(body.bodyColors);
		if (body.scale != null) o.ScaleJson = JsonSerializer.Serialize(body.scale);
		if (body.playerAvatarType == "R6" || body.playerAvatarType == "R15")
			o.PlayerAvatarType = body.playerAvatarType;
		o.Updated = DateTime.UtcNow;
		var bad = new List<long>();
		if (body.assetIds != null)
		{
			var old = await _db.OutfitAssets.Where(x => x.OutfitId == o.Id).ToListAsync();
			_db.OutfitAssets.RemoveRange(old);
			foreach (var id in body.assetIds)
			{
				var (ok, name, typeId) = await OwnsAsync(userId, id);
				if (!ok) { bad.Add(id); continue; }
				_db.OutfitAssets.Add(new Database.Models.OutfitAsset
				{ OutfitId = o.Id, AssetId = id, Name = name, AssetTypeId = typeId });
			}
		}
		await _db.SaveChangesAsync();
		return (o, bad);
	}

	/// <summary>
	/// Creates an outfit.
	/// </summary>
	[HttpPost("/v1/outfits/create")]
	public async Task<IActionResult> CreateOutfit([FromBody] OutfitBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var count = await _db.Outfits.CountAsync(x => x.UserId == me.Value);
		if (count >= 200) return BadRequest(new { errors = new[] { new { code = 0, message = "Outfit limit reached." } } });
		var o = new Database.Models.Outfit
		{
			UserId = me.Value,
			Name = body.name ?? "Outfit",
			IsEditable = true,
			BodyColorsJson = "{}",
			ScaleJson = "{}",
			PlayerAvatarType = "R15",
			Created = DateTime.UtcNow,
			Updated = DateTime.UtcNow
		};
		if (body.name != null && await _filter.CheckNameAsync(body.name, me.Value) is { } badName) return badName;
		_db.Outfits.Add(o);
		await _db.SaveChangesAsync();
		await SaveOutfitAsync(o, body, me.Value);
		await InvalidateAsync(0, o.Id); // outfit thumb redraws
		return Ok(await OutfitDetailsAsync(o));
	}

	/// <summary>
	/// Updates an outfit.
	/// </summary>
	[HttpPost("/v1/outfits/{userOutfitId}/update")]
	public async Task<IActionResult> UpdateOutfit(long userOutfitId, [FromBody] OutfitBody body) =>
		await PatchOutfit(userOutfitId, body);

	/// <summary>
	/// Patches an outfit.
	/// </summary>
	[HttpPatch("/v1/outfits/{userOutfitId}")]
	public async Task<IActionResult> PatchOutfit(long userOutfitId, [FromBody] OutfitBody body)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var o = await _db.Outfits.FindAsync(userOutfitId);
		if (o == null || o.UserId != me.Value || !o.IsEditable) return Missing();
		if (body.name != null && body.name != o.Name && await _filter.CheckNameAsync(body.name, me.Value) is { } badName) return badName;
		await SaveOutfitAsync(o, body, me.Value);
		await InvalidateAsync(0, o.Id); // outfit thumb redraws
		return Ok(await OutfitDetailsAsync(o));
	}

	/// <summary>
	/// Deletes an outfit.
	/// </summary>
	[HttpPost("/v1/outfits/{userOutfitId}/delete")]
	public async Task<IActionResult> DeleteOutfit(long userOutfitId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var o = await _db.Outfits.FindAsync(userOutfitId);
		if (o == null || o.UserId != me.Value || !o.IsEditable) return Missing();
		var items = await _db.OutfitAssets.Where(x => x.OutfitId == o.Id).ToListAsync();
		_db.OutfitAssets.RemoveRange(items);
		_db.Outfits.Remove(o);
		await _db.SaveChangesAsync();
		return Ok(new { success = true });
	}

	/// <summary>
	/// Wears an outfit.
	/// </summary>
	[HttpPost("/v1/outfits/{userOutfitId}/wear")]
	public async Task<IActionResult> WearOutfit(long userOutfitId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var o = await _db.Outfits.FindAsync(userOutfitId);
		if (o == null || o.UserId != me.Value) return Missing();
		var old = await _db.WornAssets.Where(x => x.UserId == me.Value).ToListAsync();
		_db.WornAssets.RemoveRange(old);
		var items = await _db.OutfitAssets.Where(x => x.OutfitId == o.Id).ToListAsync();
		foreach (var i in items)
			_db.WornAssets.Add(new Database.Models.WornAsset
			{ UserId = me.Value, AssetId = i.AssetId, Name = i.Name, AssetTypeId = i.AssetTypeId });
		// outfit carries rig, colors and scales too
		var a = await EnsureAsync(me.Value);
		if (o.PlayerAvatarType == "R6" || o.PlayerAvatarType == "R15") a.PlayerAvatarType = o.PlayerAvatarType;
		Dictionary<string, int>? colors = null;
		Dictionary<string, double>? scale = null;
		try { colors = JsonSerializer.Deserialize<Dictionary<string, int>>(o.BodyColorsJson); } catch { }
		try { scale = JsonSerializer.Deserialize<Dictionary<string, double>>(o.ScaleJson); } catch { }
		if (colors != null)
		{
			if (colors.TryGetValue("headColorId", out var c)) a.HeadColorId = c;
			if (colors.TryGetValue("torsoColorId", out c)) a.TorsoColorId = c;
			if (colors.TryGetValue("rightArmColorId", out c)) a.RightArmColorId = c;
			if (colors.TryGetValue("leftArmColorId", out c)) a.LeftArmColorId = c;
			if (colors.TryGetValue("rightLegColorId", out c)) a.RightLegColorId = c;
			if (colors.TryGetValue("leftLegColorId", out c)) a.LeftLegColorId = c;
		}
		if (scale != null)
		{
			if (scale.TryGetValue("height", out var s)) a.Height = Clamp(s, 0.9, 1.05);
			if (scale.TryGetValue("width", out s)) a.Width = Clamp(s, 0.7, 1);
			if (scale.TryGetValue("head", out s)) a.Head = Clamp(s, 0.95, 1);
			if (scale.TryGetValue("depth", out s)) a.Depth = Clamp(s, 0.9, 1);
			if (scale.TryGetValue("proportion", out s)) a.Proportion = Clamp(s, 0, 1);
			if (scale.TryGetValue("bodyType", out s)) a.BodyType = Clamp(s, 0, 1);
		}
		await _db.SaveChangesAsync();
		await InvalidateAsync(me.Value);
		return Ok(new { success = true });
	}

	/// <summary>
	/// Gets recent items.
	/// </summary>
	[HttpGet("/v1/recent-items/{recentItemListType}/list")]
	public async Task<IActionResult> Recent(string recentItemListType)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var q = _db.RecentItems.Where(x => x.UserId == me.Value);
		if (!string.Equals(recentItemListType, "All", StringComparison.OrdinalIgnoreCase))
			q = q.Where(x => x.ListType == recentItemListType); // rows store their group, all = every group
		var rows = await q.OrderByDescending(x => x.Id).Take(50).ToListAsync();
		return Ok(new
		{
			data = rows.Select(x => new
			{
				id = x.AssetId,
				name = x.Name,
				assetType = new { id = x.AssetTypeId, name = "" }
			}).ToList(),
			total = rows.Count
		});
	}

	private static string? _rules;
	private static Dictionary<int, int>? _maxPerType;

	// wearableAssetTypes maxNumber from the rules file
	private static Dictionary<int, int> MaxPerType(IWebHostEnvironment env)
	{
		if (_maxPerType != null) return _maxPerType;
		_rules ??= System.IO.File.ReadAllText(Path.Combine(env.ContentRootPath, "Data", "avatar-rules.json"));
		using var doc = System.Text.Json.JsonDocument.Parse(_rules);
		return _maxPerType = doc.RootElement.GetProperty("wearableAssetTypes").EnumerateArray()
			.ToDictionary(w => w.GetProperty("id").GetInt32(), w => w.GetProperty("maxNumber").GetInt32());
	}

	/// <summary>
	/// Gets avatar rules. The 2021 response (Data/avatar-rules.json), its palette ids are what RCC paints.
	/// </summary>
	[HttpGet("/v1/avatar-rules")]
	public IActionResult Rules([FromServices] IWebHostEnvironment env)
	{
		_rules ??= System.IO.File.ReadAllText(Path.Combine(env.ContentRootPath, "Data", "avatar-rules.json"));
		return Content(_rules, "application/json");
	}

	/// <summary>
	/// Gets avatar metadata.
	/// </summary>
	[HttpGet("/v1/avatar/metadata")]
	public IActionResult Metadata() => Ok(new
	{
		enableDefaultClothingMessage = false,
		isAvatarScaleEmbeddedInTab = false,
		isBodyTypeScaleOutOfTab = false,
		scaleHeightIncrement = 0.01,
		scaleWidthIncrement = 0.01,
		scaleHeadIncrement = 0.01,
		scaleProportionIncrement = 0.01,
		scaleBodyTypeIncrement = 0.01,
		supportProportionAndBodyType = true,
		showDefaultClothingMessageOnPageLoad = false,
		areThreeDeeThumbsEnabled = true
	});
}
