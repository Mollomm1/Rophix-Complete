using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.AccountSettings.Database;
using Roblox.AccountSettings.Services;
using Roblox.Authentication.Client;
using Roblox.Users.Client;

namespace Roblox.AccountSettings.Controllers.V1;

// accountsettings.roblox.com v1 from the 2021E swagger
[ApiController]
[Route("/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class AccountSettingsController : ControllerBase
{

	private const int MaxBlocked = 100;

	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly UsersClient _users;
	private readonly Privacy _privacy;

	public AccountSettingsController(AppDbContext db, AuthClient auth, UsersClient users, Privacy privacy)
	{
		_db = db;
		_auth = auth;
		_users = users;
		_privacy = privacy;
	}

	private static IActionResult Fail(int status, int code, string message) =>
		new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private static IActionResult Denied() => Fail(401, 0, "Authorization has been denied for this request.");

	private async Task<long?> MeAsync() => (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;

	private async Task<(long? me, IActionResult? fail)> WriterAsync()
	{
		var s = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		if (s == null) return (null, Denied());
		if (!string.IsNullOrEmpty(s.CsrfToken) && Request.Headers["X-CSRF-TOKEN"].ToString() != s.CsrfToken)
		{
			Response.Headers["x-csrf-token"] = s.CsrfToken;
			return (null, Fail(403, 0, "Token Validation Failed"));
		}
		return (s.UserId, null);
	}

	private static JsonElement Field(JsonElement body, string name) =>
		body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var v) ? v : default;

	[HttpGet("account/settings/metadata")]
	public IActionResult Metadata() => Ok(new
	{
		IsAccountsRestrictionsSpamBugFixEnabled = true,
		MaximumParentalControlsMonthlySpendLimitInUSD = 0,
		IsParentalMonthlyLimitInUIEnabled = false,
		IsParentalNotificationSettingsInUIEnabled = false,
		IsContentControlsEnabled = false
	});

	// privacy getters/setters share one shape: { "<name>": "Friends" }
	private async Task<IActionResult> GetLevel(Func<Database.Models.UserSettings, string> pick, string name)
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var s = await _privacy.GetAsync(me.Value);
		return Ok(new Dictionary<string, string> { [name] = pick(s) });
	}

	private async Task<IActionResult> SetLevel(JsonElement body, string name, string[] allowed, int min, Action<Database.Models.UserSettings, string> apply)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		var v = Enums.Parse(Field(body, name), allowed, min);
		if (v == null) return Fail(400, 1, "Invalid " + name + ".");
		await _privacy.EditAsync(me!.Value, s => apply(s, v));
		return Ok(new { });
	}

	[HttpGet("app-chat-privacy")] public Task<IActionResult> GetAppChat() => GetLevel(s => s.AppChatPrivacy, "appChatPrivacy");
	[HttpPost("app-chat-privacy")] public Task<IActionResult> SetAppChat([FromBody] JsonElement b) => SetLevel(b, "appChatPrivacy", Enums.PrivacyLevel, 1, (s, v) => s.AppChatPrivacy = v);
	[HttpGet("game-chat-privacy")] public Task<IActionResult> GetGameChat() => GetLevel(s => s.GameChatPrivacy, "gameChatPrivacy");
	[HttpPost("game-chat-privacy")] public Task<IActionResult> SetGameChat([FromBody] JsonElement b) => SetLevel(b, "gameChatPrivacy", Enums.PrivacyLevel, 1, (s, v) => s.GameChatPrivacy = v);
	[HttpGet("private-message-privacy")] public Task<IActionResult> GetMessages() => GetLevel(s => s.PrivateMessagePrivacy, "privateMessagePrivacy");
	[HttpPost("private-message-privacy")] public Task<IActionResult> SetMessages([FromBody] JsonElement b) => SetLevel(b, "privateMessagePrivacy", Enums.PrivacyLevel, 1, (s, v) => s.PrivateMessagePrivacy = v);
	[HttpGet("follow-me-privacy")] public Task<IActionResult> GetFollowMe() => GetLevel(s => s.FollowMePrivacy, "followMePrivacy");
	[HttpPost("follow-me-privacy")] public Task<IActionResult> SetFollowMe([FromBody] JsonElement b) => SetLevel(b, "followMePrivacy", Enums.PrivacyLevel, 1, (s, v) => s.FollowMePrivacy = v);
	[HttpGet("inventory-privacy")] public Task<IActionResult> GetInventory() => GetLevel(s => s.InventoryPrivacy, "inventoryPrivacy");
	[HttpGet("trade-privacy")] public Task<IActionResult> GetTrade() => GetLevel(s => s.TradePrivacy, "tradePrivacy");
	[HttpGet("trade-value")] public Task<IActionResult> GetTradeValue() => GetLevel(s => s.TradeValue, "tradeValue");
	[HttpPost("trade-value")] public Task<IActionResult> SetTradeValue([FromBody] JsonElement b) => SetLevel(b, "tradeValue", Enums.TradeValue, 1, (s, v) => s.TradeValue = v);

	// these two answer with both settings like 2021 (inventory + trade are linked in the ui)
	[HttpPost("inventory-privacy")]
	public async Task<IActionResult> SetInventory([FromBody] JsonElement b)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		var v = Enums.Parse(Field(b, "inventoryPrivacy"), Enums.PrivacyLevel, 1);
		if (v == null) return Fail(400, 1, "Invalid inventoryPrivacy.");
		var s = await _privacy.EditAsync(me!.Value, x => x.InventoryPrivacy = v);
		return Ok(new { inventoryPrivacy = s.InventoryPrivacy, tradePrivacy = s.TradePrivacy, privacySettingResponse = "Success" });
	}

	[HttpPost("trade-privacy")]
	public async Task<IActionResult> SetTrade([FromBody] JsonElement b)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		var v = Enums.Parse(Field(b, "tradePrivacy"), Enums.TradePrivacy, 1);
		if (v == null) return Fail(400, 1, "Invalid tradePrivacy.");
		var s = await _privacy.EditAsync(me!.Value, x => x.TradePrivacy = v);
		return Ok(new { tradePrivacy = s.TradePrivacy, inventoryPrivacy = s.InventoryPrivacy, privacySettingResponse = "Success" });
	}

	[HttpGet("themes/types")]
	public IActionResult ThemeTypes() => Ok(new { data = Enums.Themes });

	[HttpGet("themes/{consumerType}/{consumerId}")]
	public async Task<IActionResult> GetTheme(string consumerType, long consumerId)
	{
		if (!string.Equals(consumerType, "User", StringComparison.OrdinalIgnoreCase)) return Fail(400, 1, "Invalid consumer type.");
		var s = await _privacy.GetAsync(consumerId);
		return Ok(new { themeType = s.Theme });
	}

	[HttpPatch("themes/{consumerType}/{consumerId}")]
	public async Task<IActionResult> SetTheme(string consumerType, long consumerId, [FromBody] JsonElement b)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		if (!string.Equals(consumerType, "User", StringComparison.OrdinalIgnoreCase) || consumerId != me) return Fail(403, 2, "You can only change your own theme.");
		var v = Enums.Parse(Field(b, "themeType"), Enums.Themes);
		if (v == null) return Fail(400, 1, "Invalid theme.");
		await _privacy.EditAsync(me!.Value, x => x.Theme = v);
		return Ok(new { });
	}

	// no mail server, nobody has one on file
	[HttpGet("email")]
	public async Task<IActionResult> Email()
	{
		if (await MeAsync() == null) return Denied();
		return Ok(new { emailAddress = (string?)null, verified = false, canBypassPasswordForEmailUpdate = false });
	}

	[HttpGet("users/get-blocked-users")]
	public async Task<IActionResult> BlockedIds()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ids = await _db.Blocks.Where(x => x.UserId == me).OrderByDescending(x => x.Created).Select(x => x.BlockedUserId).ToListAsync();
		return Ok(new { blockedUserIds = ids });
	}

	/// <summary>
	/// Legacy api.* block list (CoreScripts BlockingUtility reads success + userList). Only your own list.
	/// </summary>
	[HttpGet("/userblock/getblockedusers")]
	public async Task<IActionResult> LegacyBlocked([FromQuery] long userId)
	{
		var me = await MeAsync();
		if (me == null || (userId != 0 && userId != me)) return Ok(new { success = false, userList = Array.Empty<long>(), total = 0 });
		var ids = await _db.Blocks.Where(x => x.UserId == me).OrderByDescending(x => x.Created).Select(x => x.BlockedUserId).ToListAsync();
		return Ok(new { success = true, userList = ids, total = ids.Count });
	}

	// userId from the form body or the query, CoreScripts post it urlencoded
	private async Task<long> LegacyUserIdAsync()
	{
		string? v = null;
		try { if (Request.HasFormContentType) v = (await Request.ReadFormAsync())["userId"].FirstOrDefault(); } catch { }
		v ??= Request.Query.FirstOrDefault(q => string.Equals(q.Key, "userId", StringComparison.OrdinalIgnoreCase)).Value.FirstOrDefault();
		return long.TryParse(v, out var id) ? id : 0;
	}

	/// <summary>
	/// Legacy api.* block (CoreScripts BlockingUtility, in game player list and menu), reads success.
	/// </summary>
	[HttpPost("/userblock/block")]
	public async Task<IActionResult> LegacyBlock()
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		var userId = await LegacyUserIdAsync();
		if (userId == me || userId <= 0) return Ok(new { success = false });
		if (!await _db.Blocks.AnyAsync(x => x.UserId == me && x.BlockedUserId == userId))
		{
			if (await _db.Blocks.CountAsync(x => x.UserId == me) >= MaxBlocked) return Ok(new { success = false });
			_db.Blocks.Add(new Database.Models.Block { UserId = me!.Value, BlockedUserId = userId, Created = DateTime.UtcNow });
			await _db.SaveChangesAsync();
		}
		return Ok(new { success = true });
	}

	/// <summary>
	/// Legacy api.* unblock.
	/// </summary>
	[HttpPost("/userblock/unblock")]
	public async Task<IActionResult> LegacyUnblock()
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		var userId = await LegacyUserIdAsync();
		await _db.Blocks.Where(x => x.UserId == me && x.BlockedUserId == userId).ExecuteDeleteAsync();
		return Ok(new { success = true });
	}

	[HttpGet("users/get-detailed-blocked-users")]
	public async Task<IActionResult> BlockedDetailed()
	{
		var me = await MeAsync();
		if (me == null) return Denied();
		var ids = await _db.Blocks.Where(x => x.UserId == me).OrderByDescending(x => x.Created).Select(x => x.BlockedUserId).ToListAsync();
		var list = new List<object>();
		foreach (var id in ids)
		{
			InternalUser? u = null;
			try { u = await _users.GetByIdAsync(id); } catch { }
			list.Add(new { userId = id, name = u?.Name ?? "Account Deleted", displayName = u == null ? "Account Deleted" : string.IsNullOrEmpty(u.DisplayName) ? u.Name : u.DisplayName });
		}
		return Ok(new { blockedUsers = list, maxBlockedUsers = MaxBlocked, total = list.Count });
	}

	[HttpPost("users/{userId}/block")]
	public async Task<IActionResult> BlockUser(long userId)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		if (userId == me || userId <= 0) return Fail(400, 1, "You can not block that user.");
		if (await _db.Blocks.AnyAsync(x => x.UserId == me && x.BlockedUserId == userId)) return Ok(new { });
		if (await _db.Blocks.CountAsync(x => x.UserId == me) >= MaxBlocked) return Fail(400, 2, "You have blocked the maximum number of users.");
		_db.Blocks.Add(new Database.Models.Block { UserId = me!.Value, BlockedUserId = userId, Created = DateTime.UtcNow });
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	[HttpPost("users/{userId}/unblock")]
	public async Task<IActionResult> UnblockUser(long userId)
	{
		var (me, fail) = await WriterAsync();
		if (fail != null) return fail;
		await _db.Blocks.Where(x => x.UserId == me && x.BlockedUserId == userId).ExecuteDeleteAsync();
		return Ok(new { });
	}

}
