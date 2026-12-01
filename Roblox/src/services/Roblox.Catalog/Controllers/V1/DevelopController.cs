using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Catalog.Database;
using Roblox.ServiceDiscovery;
using System.Collections.Concurrent;
using System.Security;
using System.Text;
using System.Text.Json;

namespace Roblox.Catalog.Controllers;

/// <summary>
/// 2021 legacy build page (www /develop/creations, /build/upload, item configure). Served on catalog, itemconfiguration and publish hosts.
/// </summary>
[ApiController]
public class DevelopController : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	private readonly Roblox.TextFilter.Client.TextFilterClient _filter;

	public DevelopController(AppDbContext db, AuthClient auth, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, Roblox.TextFilter.Client.TextFilterClient filter)
	{
		_filter = filter;
		_db = db;
		_auth = auth;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	// develop menu types, View=x on the page
	private static readonly HashSet<int> ListTypes = new() { 9, 10, 13, 21, 34, 3, 24, 40, 11, 2, 12, 38 };
	// what /build/upload took in 2021
	private static readonly HashSet<int> UploadTypes = new() { 13, 3, 11, 2, 12 };
	private static readonly HashSet<int> ClothingTypes = new() { 2, 11, 12 };
	private const long MaxBytes = 20 * 1024 * 1024;
	private static readonly ConcurrentDictionary<long, DateTime> _lastUpload = new();

	private static IActionResult Err(int status, int code, string message) => new ObjectResult(
		new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private static IActionResult Denied() => Err(401, 0, "Authorization has been denied for this request.");

	private async Task<long?> MeAsync()
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		return check?.UserId;
	}

	private async Task<JsonDocument?> CallAsync(string service, string method, string path, object? body = null, int seconds = 10)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
			client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
			client.Timeout = TimeSpan.FromSeconds(seconds);
			using var req = new HttpRequestMessage(new HttpMethod(method), path);
			if (body != null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
			using var res = await client.SendAsync(req);
			if (!res.IsSuccessStatusCode) return null;
			return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		}
		catch { return null; }
	}

	// role permissions json is {"CreateItems":true} or ["CreateItems",...]
	private static bool CanCreate(JsonElement role)
	{
		if (!role.TryGetProperty("permissions", out var pj) || pj.ValueKind != JsonValueKind.String) return false;
		try
		{
			using var d = JsonDocument.Parse(pj.GetString() ?? "{}");
			var r = d.RootElement;
			bool On(string n) => r.ValueKind == JsonValueKind.Object
				? r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True
				: r.ValueKind == JsonValueKind.Array && r.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.String && x.GetString() == n);
			return On("CreateItems") || On("ManageItems");
		}
		catch { return false; }
	}

	// groups the user can make creations for: owner, top rank, or a role with CreateItems/ManageItems
	private async Task<List<(long id, string name)>> ManagedGroupsAsync(long me)
	{
		var list = new List<(long, string)>();
		using var doc = await CallAsync("groups", "GET", "/i1/users/" + me + "/groups");
		if (doc == null) return list;
		foreach (var r in doc.RootElement.GetProperty("data").EnumerateArray())
		{
			var g = r.GetProperty("group");
			var role = r.GetProperty("role");
			var rank = role.GetProperty("rank").GetInt32();
			if (g.GetProperty("ownerId").GetInt64() == me || rank == 255 || CanCreate(role))
				list.Add((g.GetProperty("id").GetInt64(), g.GetProperty("name").GetString() ?? ""));
		}
		return list;
	}

	// whose creations: me, or a group i manage
	private async Task<(long id, int type)?> CreatorAsync(long me, long? groupId)
	{
		if (groupId == null || groupId == 0) return (me, 1);
		var groups = await ManagedGroupsAsync(me);
		return groups.Any(g => g.id == groupId.Value) ? (groupId.Value, 2) : null;
	}

	private static string Stamp(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

	/// <summary>
	/// Groups the user can make creations for (develop.roblox.com /v1/user/groups/canmanage).
	/// </summary>
	[HttpGet("/v1/user/groups/canmanage")]
	public async Task<IActionResult> CanManage()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var groups = await ManagedGroupsAsync(me.Value);
		return Ok(new { data = groups.Select(g => new { id = g.id, name = g.name }) });
	}

	/// <summary>
	/// The user's (or a managed group's) creations of one asset type, newest first.
	/// </summary>
	[HttpGet("/v1/develop/creations")]
	public async Task<IActionResult> Creations([FromQuery] int assetTypeId, [FromQuery] long? groupId, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (!ListTypes.Contains(assetTypeId)) return Err(400, 1, "Invalid asset type.");
		var creator = await CreatorAsync(me.Value, groupId);
		if (creator == null) return Err(403, 2, "You do not have permission to manage this group's creations.");

		var take = Math.Clamp(limit ?? 50, 1, 100);
		long.TryParse(cursor, out var after);
		using var doc = await CallAsync("assetdelivery", "GET", "/i1/assets/search?assetTypeId=" + assetTypeId + "&take=" + take +
			"&creatorId=" + creator.Value.id + "&creatorType=" + creator.Value.type + (after > 0 ? "&after=" + after : ""));
		if (doc == null) return Err(503, 0, "Creations are unavailable right now.");

		var rows = doc.RootElement.GetProperty("data").EnumerateArray().Select(a => new
		{
			id = a.GetProperty("id").GetInt64(),
			name = a.GetProperty("name").GetString() ?? "",
			created = a.TryGetProperty("created", out var c) && c.ValueKind == JsonValueKind.String ? c.GetDateTime() : DateTime.UtcNow
		}).ToList();
		var hidden = await Services.GiftStore.HiddenAsync(_db);
		rows = rows.Where(r => !hidden.Contains(r.id)).ToList(); // next version of an unopened gift
		var ids = rows.Select(r => r.id).ToList();
		var items = await _db.Items.Where(x => ids.Contains(x.AssetId)).ToDictionaryAsync(x => x.AssetId);
		var more = doc.RootElement.GetProperty("more").GetBoolean();

		return Ok(new
		{
			previousPageCursor = (string?)null,
			nextPageCursor = more && rows.Count > 0 ? rows.Last().id.ToString() : null,
			data = rows.Select(r =>
			{
				items.TryGetValue(r.id, out var it);
				return new
				{
					assetId = r.id,
					name = it?.Name is { Length: > 0 } n ? n : r.name,
					assetTypeId,
					created = Stamp(r.created),
					updated = Stamp(it != null && it.Updated > r.created ? it.Updated : r.created),
					isForSale = it?.IsForSale ?? false,
					priceInRobux = it?.PriceRobux ?? 0,
					sales = it?.Sales ?? 0
				};
			})
		});
	}

	// itemconfiguration.roblox.com shape, assetType is the enum name
	private static readonly Dictionary<string, int> TypeNames = new(StringComparer.OrdinalIgnoreCase)
	{
		{ "Place", 9 }, { "Model", 10 }, { "Decal", 13 }, { "Badge", 21 }, { "Audio", 3 }, { "Animation", 24 },
		{ "MeshPart", 40 }, { "Shirt", 11 }, { "TShirt", 2 }, { "Pants", 12 }, { "Plugin", 38 },
	};

	/// <summary>
	/// Gets the user created asset information filtered by the given asset type.
	/// </summary>
	[HttpGet("/v1/creations/get-assets")]
	public async Task<IActionResult> GetAssets([FromQuery] string assetType, [FromQuery] long? groupId, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		if (!TypeNames.TryGetValue(assetType ?? "", out var t)) return Err(400, 1, "Invalid asset type.");
		return await Creations(t, groupId, limit, cursor);
	}

	// image header check, roblox took png jpg bmp tga
	private static bool IsImage(byte[] b, string fileName)
	{
		if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return true;
		if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return true;
		if (b.Length > 2 && b[0] == 0x42 && b[1] == 0x4D) return true;
		return fileName.EndsWith(".tga", StringComparison.OrdinalIgnoreCase) && b.Length > 18;
	}

	private static bool IsAudio(byte[] b)
	{
		if (b.Length > 4 && b[0] == 0x4F && b[1] == 0x67 && b[2] == 0x67 && b[3] == 0x53) return true; // OggS
		if (b.Length > 3 && b[0] == 0x49 && b[1] == 0x44 && b[2] == 0x33) return true; // ID3
		return b.Length > 2 && b[0] == 0xFF && (b[1] & 0xE0) == 0xE0; // mpeg frame
	}

	// rbxmx wrapping the uploaded image, same as what roblox stored for decals and clothing
	private static string Wrapper(int assetTypeId, long imageId)
	{
		var (cls, prop, name) = assetTypeId switch
		{
			13 => ("Decal", "Texture", "Decal"),
			11 => ("Shirt", "ShirtTemplate", "Shirt"),
			12 => ("Pants", "PantsTemplate", "Pants"),
			_ => ("ShirtGraphic", "Graphic", "Shirt Graphic"),
		};
		var extra = assetTypeId == 13 ? "\n\t\t\t<token name=\"Face\">5</token>" : "";
		return "<roblox xmlns:xmime=\"http://www.w3.org/2005/05/xmlmime\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" xsi:noNamespaceSchemaLocation=\"http://www.rophix.lol/roblox.xsd\" version=\"4\">\n" +
			"\t<External>null</External>\n\t<External>nil</External>\n" +
			"\t<Item class=\"" + cls + "\" referent=\"RBX0\">\n\t\t<Properties>\n" +
			"\t\t\t<Content name=\"" + prop + "\"><url>http://www.rophix.lol/asset/?id=" + imageId + "</url></Content>" + extra + "\n" +
			"\t\t\t<string name=\"Name\">" + SecurityElement.Escape(name) + "</string>\n" +
			"\t\t</Properties>\n\t</Item>\n</roblox>";
	}

	private async Task<long?> StoreAsync(string name, int assetTypeId, long creatorId, int creatorType, byte[] content)
	{
		using var doc = await CallAsync("assetdelivery", "POST", "/i1/assets", new
		{
			name, assetTypeId, creatorId, creatorType, contentBase64 = Convert.ToBase64String(content)
		}, 120);
		return doc?.RootElement.GetProperty("assetId").GetInt64();
	}

	/// <summary>
	/// Uploads a decal, audio, shirt, t-shirt or pants (2021 www /build/upload).
	/// </summary>
	/// <response code="400">1 type, 2 name, 3 file, 4 size, 5 image, 6 audio</response>
	/// <response code="429">7 too fast</response>
	[HttpPost("/v1/develop/upload")]
	[HttpPost("/v1/assets/upload")]
	[RequestSizeLimit(MaxBytes + 1024 * 1024)]
	public async Task<IActionResult> Upload([FromForm] IFormFile? file, [FromForm] string? name, [FromForm] int assetTypeId, [FromForm] long? groupId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		if (!UploadTypes.Contains(assetTypeId)) return Err(400, 1, "Invalid asset type.");
		var n = (name ?? "").Trim();
		if (n.Length == 0 || n.Length > 50) return Err(400, 2, "Name is required (max 50 characters).");
		if (await _filter.CheckNameAsync(n, me.Value, 2) is { } badName) return badName;
		if (file == null || file.Length == 0) return Err(400, 3, "File is required.");
		if (file.Length > MaxBytes) return Err(400, 4, "File is too large.");
		var creator = await CreatorAsync(me.Value, groupId);
		if (creator == null) return Err(403, 8, "You do not have permission to upload to this group.");

		// 5s between uploads, 2021 had a captcha here
		var now = DateTime.UtcNow;
		if (_lastUpload.TryGetValue(me.Value, out var last) && now - last < TimeSpan.FromSeconds(5))
			return Err(429, 7, "You are uploading too fast. Please wait a few seconds and try again.");
		_lastUpload[me.Value] = now;

		using var ms = new MemoryStream();
		await file.CopyToAsync(ms);
		var bytes = ms.ToArray();

		long? assetId;
		long? imageId = null;
		if (assetTypeId == 3)
		{
			if (!IsAudio(bytes)) return Err(400, 6, "Invalid audio file, use .mp3 or .ogg.");
			assetId = await StoreAsync(n, 3, creator.Value.id, creator.Value.type, bytes);
		}
		else
		{
			if (!IsImage(bytes, file.FileName)) return Err(400, 5, "Invalid image file. Use .png, .jpg, .bmp or .tga.");
			imageId = await StoreAsync(n, 1, creator.Value.id, creator.Value.type, bytes);
			assetId = imageId == null ? null : await StoreAsync(n, assetTypeId, creator.Value.id, creator.Value.type, Encoding.UTF8.GetBytes(Wrapper(assetTypeId, imageId.Value)));
		}
		if (assetId == null) return Err(503, 0, "Upload failed, please try again.");

		// listing so the item/library page works, off sale until configured
		_db.Items.Add(new Database.Models.CatalogItem
		{
			AssetId = assetId.Value, Name = n, Description = "", AssetTypeId = assetTypeId,
			CreatorId = creator.Value.id, CreatorType = creator.Value.type, PriceRobux = 0, IsForSale = false,
			Genres = "All", Created = now, Updated = now
		});
		await _db.SaveChangesAsync();

		// creator gets a copy like 2021
		using (await CallAsync("inventory", "POST", "/i1/ownerships", new
		{
			userId = me.Value, assetId = assetId.Value, assetTypeId, name = n, limited = false
		})) { }

		return Ok(new { assetId = assetId.Value, imageId, name = n, assetTypeId });
	}

	// min price per type, 2021 configure page rules
	private static int MinPrice(int t) => t switch { 11 or 12 => 5, 2 => 2, _ => 0 };

	// places and badges were never sold as items (paid access lives on the game)
	private static bool CanSell(int t) => t is not (9 or 21);

	private async Task<(Database.Models.CatalogItem? item, JsonElement? asset, IActionResult? err)> OwnedAsync(long me, long assetId)
	{
		if ((await Services.GiftStore.HiddenAsync(_db)).Contains(assetId)) return (null, null, Err(404, 1, "The asset id is invalid.")); // next version of an unopened gift
		using var doc = await CallAsync("assetdelivery", "GET", "/i1/assets/" + assetId);
		if (doc == null) return (null, null, Err(404, 1, "The asset id is invalid."));
		var a = doc.RootElement.Clone();
		var creatorId = a.GetProperty("creatorId").GetInt64();
		var creatorType = a.GetProperty("creatorType").GetInt32();
		var ok = creatorType == 2
			? (await ManagedGroupsAsync(me)).Any(g => g.id == creatorId)
			: creatorId == me;
		if (!ok) return (null, null, Err(403, 2, "You do not have permission to configure this asset."));
		var item = await _db.Items.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.AssetId == assetId);
		return (item, a, null);
	}

	/// <summary>
	/// Configure page data for an owned asset.
	/// </summary>
	[HttpGet("/v1/develop/assets/{assetId}")]
	public async Task<IActionResult> Get(long assetId)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var (item, asset, err) = await OwnedAsync(me.Value, assetId);
		if (err != null) return err;
		var a = asset!.Value;
		var t = a.GetProperty("assetTypeId").GetInt32();
		var updated = a.GetProperty("updated").GetDateTime();
		return Ok(new
		{
			id = assetId,
			name = item?.Name is { Length: > 0 } n ? n : a.GetProperty("name").GetString(),
			description = item?.Description ?? "",
			assetTypeId = t,
			creatorId = a.GetProperty("creatorId").GetInt64(),
			creatorType = a.GetProperty("creatorType").GetInt32() == 2 ? "Group" : "User",
			genres = (item?.Genres ?? "All").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
			isForSale = item?.IsForSale ?? false,
			priceInRobux = item?.PriceRobux ?? 0,
			canSetPrice = ClothingTypes.Contains(t),
			canUnlist = !ClothingTypes.Contains(t), // library assets, clothing uses the shop listing instead
			canSell = CanSell(t),
			isUnlisted = a.TryGetProperty("isUnlisted", out var ul) && ul.ValueKind == JsonValueKind.True,
			minPrice = MinPrice(t),
			isLimited = item != null && (item.IsLimited || item.IsLimitedUnique),
			created = Stamp(a.GetProperty("created").GetDateTime()),
			updated = Stamp(item != null && item.Updated > updated ? item.Updated : updated)
		});
	}

	public class ConfigureBody
	{
		public string? name { get; set; }
		public string? description { get; set; }
		public List<string>? genres { get; set; }
		public bool? isForSale { get; set; }
		public int? priceInRobux { get; set; }
		public bool? isUnlisted { get; set; }
	}

	private static readonly HashSet<string> Genres = new(StringComparer.OrdinalIgnoreCase)
	{
		"All", "Town and City", "Medieval", "Sci-Fi", "Fighting", "Horror", "Naval", "Adventure", "Sports",
		"Comedy", "Western", "Military", "Building", "FPS", "RPG"
	};

	/// <summary>
	/// Saves the configure page.
	/// </summary>
	/// <response code="400">3 name, 4 description, 5 price, 6 limited</response>
	[HttpPatch("/v1/develop/assets/{assetId}")]
	public async Task<IActionResult> Configure(long assetId, [FromBody] ConfigureBody b)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var (item, asset, err) = await OwnedAsync(me.Value, assetId);
		if (err != null) return err;
		var a = asset!.Value;
		var t = a.GetProperty("assetTypeId").GetInt32();
		if (item != null && (item.IsLimited || item.IsLimitedUnique)) return Err(400, 6, "Limited items can't be configured.");

		var name = b.name?.Trim();
		if (name != null && (name.Length == 0 || name.Length > 50)) return Err(400, 3, "Name is required (max 50 characters).");
		if (b.description != null && b.description.Length > 1000) return Err(400, 4, "Description is too long (max 1000 characters).");
		if (name != null && await _filter.CheckNameAsync(name, me.Value, 3) is { } badName) return badName;
		if (b.description != null)
		{
			b.description = await _filter.PublicAsync(b.description, me.Value);
			if (b.description == null) return Roblox.TextFilter.Client.TextFilterClient.Down();
		}
		var price = b.priceInRobux;
		if (ClothingTypes.Contains(t))
		{
			if (b.isForSale == true && (price == null || price < MinPrice(t) || price > 1_000_000_000))
				return Err(400, 5, "Price must be at least " + MinPrice(t) + " Rophux.");
		}
		else price = 0; // library items were free or off sale

		var now = DateTime.UtcNow;
		if (item == null)
		{
			item = new Database.Models.CatalogItem
			{
				AssetId = assetId, Name = a.GetProperty("name").GetString() ?? "", AssetTypeId = t,
				CreatorId = a.GetProperty("creatorId").GetInt64(), CreatorType = a.GetProperty("creatorType").GetInt32() == 2 ? 2 : 1,
				Genres = "All", Created = now
			};
			_db.Items.Add(item);
		}
		if (name != null) item.Name = name;
		if (b.description != null) item.Description = b.description;
		if (b.genres != null)
		{
			var g = b.genres.Where(Genres.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
			item.Genres = g.Count == 0 ? "All" : string.Join(",", g);
		}
		if (!CanSell(t)) b.isForSale = false;
		if (b.isForSale != null) item.IsForSale = b.isForSale.Value;
		if (b.isForSale == true && price != null) item.PriceRobux = price.Value;
		item.Updated = now;
		await _db.SaveChangesAsync();

		var unlist = ClothingTypes.Contains(t) ? null : b.isUnlisted;
		if (name != null || unlist != null) using (await CallAsync("assetdelivery", "PATCH", "/i1/assets/" + assetId, new { name, isUnlisted = unlist })) { }
		return Ok(new { id = assetId, name = item.Name, description = item.Description, isForSale = item.IsForSale, priceInRobux = item.PriceRobux, isUnlisted = unlist });
	}
}
