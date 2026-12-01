using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Roblox.Authentication.Client;
using Roblox.ServiceDiscovery;
using Roblox.Users.Client;

namespace Roblox.Catalog.Controllers;

/// <summary>
/// 2021 studio toolbox. www /IDE/Toolbox/* and apis /toolbox-service/* are forwarded here,
/// develop /v1/toolbox/items and itemconfiguration /v1/metadata land here directly.
/// </summary>
[ApiController]
public class ToolboxController : ControllerBase
{

	private readonly AuthClient _auth;
	private readonly UsersClient _users;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;
	private readonly Database.AppDbContext _db;

	// recent inserts per user, newest first. memory only, like a session history
	private static readonly ConcurrentDictionary<long, List<(long id, int type)>> _recent = new();
	private const int RecentMax = 50;

	public ToolboxController(AuthClient auth, UsersClient users, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, Database.AppDbContext db)
	{
		_db = db;
		_auth = auth;
		_users = users;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	// toolbox category -> (asset type, whose). whose: free = library, my = caller, group = groupId, recent = insert history
	private static readonly Dictionary<string, (int type, string whose)> Cats = new(StringComparer.OrdinalIgnoreCase)
	{
		{ "FreeModels", (10, "free") }, { "FreeDecals", (13, "free") }, { "FreeMeshes", (40, "free") },
		{ "FreeAudio", (3, "free") }, { "FreeVideo", (62, "free") }, { "FreePlugins", (38, "free") }, { "WhitelistedPlugins", (38, "free") },
		{ "MyModelsExceptPackage", (10, "my") }, { "MyModels", (10, "my") }, { "MyDecals", (13, "my") }, { "MyMeshes", (40, "my") },
		{ "MyAudio", (3, "my") }, { "MyPlugins", (38, "my") }, { "MyVideo", (62, "my") }, { "MyPackages", (-1, "my") },
		{ "GroupModelsExceptPackage", (10, "group") }, { "GroupModels", (10, "group") }, { "GroupDecals", (13, "group") },
		{ "GroupMeshes", (40, "group") }, { "GroupAudio", (3, "group") }, { "GroupPlugins", (38, "group") }, { "GroupPackages", (-1, "group") },
		{ "RecentModels", (10, "recent") }, { "RecentDecals", (13, "recent") }, { "RecentMeshes", (40, "recent") },
		{ "RecentAudio", (3, "recent") }, { "RecentVideo", (62, "recent") },
	};

	// toolbox-service/v1/{name}
	private static readonly Dictionary<string, int> ServiceCats = new(StringComparer.OrdinalIgnoreCase)
	{
		{ "Audio", 3 }, { "Plugins", 38 }, { "Meshes", 40 }, { "Decals", 13 }, { "Models", 10 }, { "Videos", 62 },
	};

	private static readonly JsonSerializerOptions Pascal = new() { PropertyNamingPolicy = null };

	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;

	private async Task<JsonDocument?> CallAsync(string service, string path)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
			client.DefaultRequestHeaders.Add("X-Internal-Key", _key);
			client.Timeout = TimeSpan.FromSeconds(10);
			using var res = await client.GetAsync(path);
			if (!res.IsSuccessStatusCode) return null;
			return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		}
		catch { return null; }
	}

	private record Row(long Id, string Name, int TypeId, long CreatorId, int CreatorType);

	private static Row ToRow(JsonElement a) => new(
		a.GetProperty("id").GetInt64(),
		a.GetProperty("name").GetString() ?? "",
		a.GetProperty("assetTypeId").GetInt32(),
		a.TryGetProperty("creatorId", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt64() : 0,
		a.TryGetProperty("creatorType", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt32() : 1);

	// one page of library/creations rows plus the total
	private async Task<(List<Row> rows, int total, bool more)> PageAsync(int type, string keyword, int skip, int take, long? creatorId, int creatorType)
	{
		var path = "/i1/assets/search?assetTypeId=" + type + "&take=" + take + "&skip=" + skip + "&withTotal=true"
			+ "&keyword=" + Uri.EscapeDataString(keyword)
			+ (creatorId != null ? "&creatorId=" + creatorId + "&creatorType=" + creatorType : "&listedOnly=true");
		using var doc = await CallAsync("assetdelivery", path);
		if (doc == null) return (new(), 0, false);
		var r = doc.RootElement;
		var hidden = await Services.GiftStore.HiddenAsync(_db); // next version of an unopened gift
		var rows = r.GetProperty("data").EnumerateArray().Select(ToRow).Where(x => !hidden.Contains(x.Id)).ToList();
		var total = r.TryGetProperty("total", out var tv) && tv.ValueKind == JsonValueKind.Number ? tv.GetInt32() : rows.Count;
		return (rows, total, r.GetProperty("more").GetBoolean());
	}

	private async Task<Row?> AssetAsync(long id)
	{
		if ((await Services.GiftStore.HiddenAsync(_db)).Contains(id)) return null; // next version of an unopened gift
		using var doc = await CallAsync("assetdelivery", "/i1/assets/" + id);
		if (doc == null) return null;
		var a = doc.RootElement;
		return new Row(id, a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
			a.TryGetProperty("assetTypeId", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt32() : 0,
			a.TryGetProperty("creatorId", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt64() : 0,
			a.TryGetProperty("creatorType", out var ct) && ct.ValueKind == JsonValueKind.Number ? ct.GetInt32() : 1);
	}

	private readonly Dictionary<(long, int), string> _names = new();
	private async Task<string> CreatorNameAsync(long id, int type)
	{
		if (_names.TryGetValue((id, type), out var hit)) return hit;
		var name = "";
		if (type == 2)
		{
			using var g = await CallAsync("groups", "/v1/groups/" + id);
			if (g != null && g.RootElement.TryGetProperty("name", out var gn)) name = gn.GetString() ?? "";
		}
		else
		{
			try { name = (await _users.GetByIdAsync(id))?.Name ?? ""; } catch { }
		}
		return _names[(id, type)] = name;
	}

	private static string Thumb(long id) => "https://thumbnails.rophix.lol/v1/image/Asset/" + id + "?size=150x150&format=Png";

	// IDE/Toolbox/Items row, creator type 1 user / 2 group like the 2021 backend
	private async Task<object> LegacyItemAsync(Row r) => new
	{
		Asset = new { Id = r.Id, Name = r.Name, TypeId = r.TypeId, IsEndorsed = false, AssetGenres = new[] { "All" }, Description = "", Duration = 0 },
		Creator = new { Id = r.CreatorId, Name = await CreatorNameAsync(r.CreatorId, r.CreatorType), Type = r.CreatorType == 2 ? 2 : 1 },
		Thumbnail = new { Final = true, Url = Thumb(r.Id), RetryUrl = (string?)null, UserId = 0, EndpointType = "Avatar" },
		Voting = new { ShowVotes = false, UpVotes = 0, DownVotes = 0, CanVote = false, UserVote = (bool?)null, HasVoted = false, ReasonForNotVoteable = "" },
	};

	// toolbox-service items/details row, camelCase
	private async Task<object> DetailsItemAsync(Row r) => new
	{
		asset = new
		{
			id = r.Id, name = r.Name, typeId = r.TypeId, assetGenres = new[] { "All" }, isEndorsed = false, description = "", duration = 0,
			createdUtc = "2021-01-01T00:00:00Z", updatedUtc = "2021-01-01T00:00:00Z"
		},
		creator = new { id = r.CreatorId, name = await CreatorNameAsync(r.CreatorId, r.CreatorType), type = r.CreatorType == 2 ? 2 : 1 },
		thumbnail = new { final = true, url = Thumb(r.Id), retryUrl = (string?)null, userId = 0, endpointType = "Avatar" },
		voting = new { showVotes = false, upVotes = 0, downVotes = 0, canVote = false, userVote = (bool?)null, hasVoted = false, reasonForNotVoteable = "" },
	};

	private async Task<(List<Row> rows, int total)> CategoryAsync(string category, string keyword, int page, int num, long? groupId, long? creatorId)
	{
		if (!Cats.TryGetValue(category, out var c) || c.type < 0) return (new(), 0); // packages dont exist here
		var skip = Math.Max(0, page - 1) * num;
		switch (c.whose)
		{
			case "my":
			{
				var me = await MeAsync();
				if (me == null) return (new(), 0);
				var (rows, total, _) = await PageAsync(c.type, keyword, skip, num, me, 1);
				return (rows, total);
			}
			case "group":
			{
				if (groupId == null || groupId <= 0) return (new(), 0);
				var (rows, total, _) = await PageAsync(c.type, keyword, skip, num, groupId, 2);
				return (rows, total);
			}
			case "recent":
			{
				var me = await MeAsync();
				if (me == null || !_recent.TryGetValue(me.Value, out var list)) return (new(), 0);
				List<long> ids;
				lock (list) ids = list.Where(x => x.type == c.type).Select(x => x.id).ToList();
				var rows = new List<Row>();
				foreach (var id in ids.Skip(skip).Take(num))
					if (await AssetAsync(id) is { } a && (keyword.Length == 0 || a.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase))) rows.Add(a);
				return (rows, ids.Count);
			}
			default:
			{
				// creator filter in the marketplace search box
				var (rows, total, _) = creatorId is > 0
					? await PageAsync(c.type, keyword, skip, num, creatorId, 1)
					: await PageAsync(c.type, keyword, skip, num, null, 1);
				return (rows, total);
			}
		}
	}

	/// <summary>
	/// Marketplace, inventory and recent pages of the 2021 toolbox (www.roblox.com/IDE/Toolbox/Items).
	/// </summary>
	[HttpGet("/IDE/Toolbox/Items")]
	public async Task<IActionResult> Items([FromQuery] string? category, [FromQuery] string? keyword, [FromQuery] int? num,
		[FromQuery] int? page, [FromQuery] long? groupId, [FromQuery] string? creatorId)
	{
		var take = Math.Clamp(num ?? 30, 1, 100);
		long.TryParse(creatorId, out var cid);
		var (rows, total) = await CategoryAsync(category ?? "FreeModels", (keyword ?? "").Trim(), page ?? 1, take, groupId, cid);
		var results = new List<object>();
		foreach (var r in rows) results.Add(await LegacyItemAsync(r));
		return new JsonResult(new { TotalResults = total, Results = results }, Pascal); // 2021 plugin reads Asset.Id, not asset.id
	}

	/// <summary>
	/// Same as IDE/Toolbox/Items for creator owned categories (develop.roblox.com/v1/toolbox/items, my audio and friends).
	/// </summary>
	[HttpGet("/v1/toolbox/items")]
	public Task<IActionResult> DevelopItems([FromQuery] string? category, [FromQuery] string? keyword, [FromQuery] int? num,
		[FromQuery] int? page, [FromQuery] long? groupId, [FromQuery] string? creatorId) =>
		Items(category, keyword, num, page, groupId, creatorId);

	/// <summary>
	/// Records an insert for the Recent tab.
	/// </summary>
	[HttpPost("/IDE/Toolbox/InsertAsset")]
	public async Task<IActionResult> InsertAsset([FromQuery] long? assetId)
	{
		var me = await MeAsync();
		if (me == null || assetId == null || assetId <= 0) return Ok(new { success = false });
		var a = await AssetAsync(assetId.Value);
		if (a == null) return Ok(new { success = false });
		var list = _recent.GetOrAdd(me.Value, _ => new());
		lock (list)
		{
			list.RemoveAll(x => x.id == a.Id);
			list.Insert(0, (a.Id, a.TypeId));
			if (list.Count > RecentMax) list.RemoveRange(RecentMax, list.Count - RecentMax);
		}
		return Ok(new { success = true });
	}

	/// <summary>
	/// Toolbox votes. Voting isnt stocked, report it as not voteable.
	/// </summary>
	[HttpPost("/voting/vote")]
	public IActionResult Vote() => Ok(new { Success = false, ModalType = (string?)null, Model = (object?)null, Message = "Voting is not available." });

	/// <summary>
	/// apis toolbox-service search (Audio, Plugins, ...): ids + cursor, details come from items/details.
	/// </summary>
	[HttpGet("/toolbox-service/v1/{name}")]
	public async Task<IActionResult> ServiceSearch(string name, [FromQuery] string? keyword, [FromQuery] string? cursor, [FromQuery] int? limit,
		[FromQuery] long? creatorTargetId)
	{
		if (!ServiceCats.TryGetValue(name, out var type))
			return NotFound(new { errors = new[] { new { code = 0, message = "NotFound" } } });
		var take = Math.Clamp(limit ?? 30, 1, 100);
		int.TryParse(cursor, out var skip); // cursor is an offset
		var (rows, total, more) = await PageAsync(type, (keyword ?? "").Trim(), Math.Max(0, skip), take,
			creatorTargetId is > 0 ? creatorTargetId : null, 1);
		return Ok(new
		{
			totalResults = total,
			filteredKeyword = keyword ?? "",
			data = rows.Select(r => new { id = r.Id, itemType = "Asset" }),
			nextPageCursor = more ? (skip + take).ToString() : null,
		});
	}

	public class DetailsBody { public List<JsonElement>? items { get; set; } }

	/// <summary>
	/// toolbox-service item details, post body {items:[{id}]} or ?ids= on newer builds.
	/// </summary>
	[HttpPost("/toolbox-service/v1/items/details")]
	[HttpGet("/toolbox-service/v1/items/details")]
	public async Task<IActionResult> ServiceDetails([FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] DetailsBody? body,
		[FromQuery] string? assetIds)
	{
		var ids = new List<long>();
		foreach (var e in body?.items ?? new())
			if (e.TryGetProperty("id", out var v) && (v.ValueKind == JsonValueKind.Number ? v.TryGetInt64(out var n) : long.TryParse(v.GetString(), out n))) ids.Add(n);
		foreach (var s in (assetIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
			if (long.TryParse(s, out var n)) ids.Add(n);
		var data = new List<object>();
		foreach (var id in ids.Distinct().Take(100))
			if (await AssetAsync(id) is { } a) data.Add(await DetailsItemAsync(a));
		return Ok(new { data });
	}

	/// <summary>
	/// itemconfiguration metadata the toolbox reads on load. No item tags here.
	/// </summary>
	[HttpGet("/v1/metadata")]
	public IActionResult Metadata() => Ok(new
	{
		isItemTagsFeatureEnabled = false,
		enabledAssetTypes = Array.Empty<string>(),
		maximumItemTagsPerItem = 0,
		allowedAssetTypesForRelease = new Dictionary<string, object>(),
		allowedAssetTypeForUpload = new Dictionary<string, object>(),
	});
}
