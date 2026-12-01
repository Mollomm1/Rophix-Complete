using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Inventory.Database;
using Roblox.Authentication.Client;
using Roblox.Users.Client;

namespace Roblox.Inventory.Controllers;

[ApiController]
public class InventoryV2Controller : ControllerBase
{

	private readonly AppDbContext _db;
	private readonly UsersClient _users;
	private readonly AuthClient _auth;
	private readonly Roblox.AccountSettings.Client.PrivacyClient _privacy;

	public InventoryV2Controller(AppDbContext db, UsersClient users, AuthClient auth, Roblox.AccountSettings.Client.PrivacyClient privacy)
	{
		_db = db;
		_users = users;
		_auth = auth;
		_privacy = privacy;
	}

	// same rule as v1, owner's inventory privacy
	private async Task<bool> CanViewAsync(long userId) =>
		(await _privacy.CheckAsync("inventory", (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId ?? 0, userId)).allowed;

	private static IActionResult Hidden() => new ObjectResult(
		new { errors = new[] { new { code = 11, message = "You don't have permissions to view the specified user's inventory." } } }) { StatusCode = 403 };

	private static IActionResult BadUser() => new BadRequestObjectResult(
		new { errors = new[] { new { code = 1, message = "The user is invalid." } } });

	private static string Stamp(DateTime d) => d.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

	private async Task<bool> UserExistsAsync(long userId)
	{
		try { return await _users.GetByIdAsync(userId) != null; }
		catch { return false; }
	}

	private async Task<string> NameAsync(long userId)
	{
		try
		{
			var u = await _users.GetByIdAsync(userId);
			if (u != null) return u.Name;
		}
		catch { }
		return "Unknown"; // users unreachable
	}

	private static int Take(int? limit) => limit switch { 10 or 25 or 50 or 100 => limit.Value, _ => 10 };

	/// <summary>
	/// Gets owners of an asset.
	/// </summary>
	[HttpGet("/v2/assets/{assetId}/owners")]
	public async Task<IActionResult> Owners(long assetId,
		[FromQuery] string? sortOrder, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		var take = Take(limit);
		var desc = !string.Equals(sortOrder, "Asc", StringComparison.OrdinalIgnoreCase);
		var after = long.TryParse(cursor, out var c) ? c : 0;

		var q = _db.UserAssets.Where(x => x.AssetId == assetId);
		if (await HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.HiddenAssets>().IsHiddenAsync(assetId)) q = q.Where(x => false); // next version of an unopened gift
		q = desc ? q.Where(x => after == 0 || x.Id < after).OrderByDescending(x => x.Id)
			: q.Where(x => x.Id > after).OrderBy(x => x.Id);

		var rows = await q.Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var data = new List<object>();
		foreach (var x in page)
			data.Add(new
			{
				id = x.Id,
				serialNumber = x.SerialNumber,
				owner = new { type = "User", targetId = x.UserId, name = await NameAsync(x.UserId) },
				created = Stamp(x.Created),
				updated = Stamp(x.Updated)
			});

		return Ok(new
		{
			previousPageCursor = (string?)null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data
		});
	}

	/// <summary>
	/// Gets paged inventory across asset types.
	/// </summary>
	[HttpGet("/v2/users/{userId}/inventory")]
	public async Task<IActionResult> Inventory(long userId, [FromQuery] string? assetTypes,
		[FromQuery] int? limit, [FromQuery] string? cursor, [FromQuery] string? sortOrder)
	{
		if (!await UserExistsAsync(userId)) return BadUser();
		if (!await CanViewAsync(userId)) return Hidden();

		var take = Take(limit);
		var desc = !string.Equals(sortOrder, "Asc", StringComparison.OrdinalIgnoreCase);
		var after = long.TryParse(cursor, out var c) ? c : 0;

		var types = (assetTypes ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
			.Select(s => int.TryParse(s.Trim(), out var t) ? t : -1).Where(t => t > 0).ToList();

		var hidden = (await HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.HiddenAssets>().GetAsync()).ToList(); // next version of an unopened gift
		var q = _db.UserAssets.Where(x => x.UserId == userId);
		if (hidden.Count > 0) q = q.Where(x => !hidden.Contains(x.AssetId));
		if (types.Count > 0) q = q.Where(x => types.Contains(x.AssetTypeId));
		q = desc ? q.Where(x => after == 0 || x.Id < after).OrderByDescending(x => x.Id)
			: q.Where(x => x.Id > after).OrderBy(x => x.Id);

		var rows = await q.Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var name = await NameAsync(userId);
		var data = page.Select(x => new
		{
			assetName = x.Name,
			userAssetId = x.Id,
			assetId = x.AssetId,
			serialNumber = x.SerialNumber,
			owner = new { userId, username = name, buildersClubMembershipType = "None" },
			created = Stamp(x.Created),
			updated = Stamp(x.Updated)
		}).ToList();

		return Ok(new
		{
			previousPageCursor = (string?)null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data
		});
	}

	/// <summary>
	/// Gets paged inventory for one asset type.
	/// </summary>
	[HttpGet("/v2/users/{userId}/inventory/{assetTypeId}")]
	public async Task<IActionResult> InventoryByType(long userId, int assetTypeId,
		[FromQuery] string? sortOrder, [FromQuery] int? limit, [FromQuery] string? cursor)
	{
		if (!await UserExistsAsync(userId)) return BadUser();
		if (!await CanViewAsync(userId)) return Hidden();

		var take = Take(limit);
		var desc = !string.Equals(sortOrder, "Asc", StringComparison.OrdinalIgnoreCase);
		var after = long.TryParse(cursor, out var c) ? c : 0;

		if (assetTypeId == 34) return Ok(await PassesAsync(userId)); // passes aren't assets, the games service owns them

		var hidden = (await HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.HiddenAssets>().GetAsync()).ToList(); // next version of an unopened gift
		var q = _db.UserAssets.Where(x => x.UserId == userId && x.AssetTypeId == assetTypeId);
		if (hidden.Count > 0) q = q.Where(x => !hidden.Contains(x.AssetId));
		q = desc ? q.Where(x => after == 0 || x.Id < after).OrderByDescending(x => x.Id)
			: q.Where(x => x.Id > after).OrderBy(x => x.Id);

		var rows = await q.Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var data = page.Select(x => new
		{
			assetId = x.AssetId,
			name = x.Name,
			assetType = "Asset",
			created = Stamp(x.Created)
		}).ToList();

		return Ok(new
		{
			previousPageCursor = (string?)null,
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data
		});
	}

	private async Task<object> PassesAsync(long userId)
	{
		var data = new List<object>();
		try
		{
			var resolver = HttpContext.RequestServices.GetRequiredService<Roblox.ServiceDiscovery.IServiceResolver>();
			var svc = await resolver.GetServiceAsync("games");
			if (svc != null && svc.Endpoints.Any())
			{
				var ep = svc.PickEndpoint();
				using var client = HttpContext.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient();
				client.BaseAddress = new Uri("http://" + ep.Host + ":" + ep.Port);
				client.DefaultRequestHeaders.Add("X-Internal-Key", HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Internal:AccessKey"] ?? "");
				client.Timeout = TimeSpan.FromSeconds(10);
				using var doc = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync("/i1/users/" + userId + "/game-passes"));
				foreach (var r in doc.RootElement.GetProperty("data").EnumerateArray())
					data.Add(new { assetId = r.GetProperty("id").GetInt64(), name = r.GetProperty("name").GetString(), assetType = "GamePass", created = r.GetProperty("created").GetString() });
			}
		}
		catch { } // games down, show none
		return new { previousPageCursor = (string?)null, nextPageCursor = (string?)null, data };
	}
}
