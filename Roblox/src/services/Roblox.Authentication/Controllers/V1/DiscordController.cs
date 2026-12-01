using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Roblox.AccountInformation.Client;
using Roblox.Authentication.Api.Security;
using Roblox.Authentication.Database;
using Roblox.Authentication.Database.Models;
using Roblox.Authentication.Services;
using Roblox.Authentication.Validators;
using Roblox.Discord.Client;
using Roblox.ServiceDiscovery;
using Roblox.Users.Client;

namespace Roblox.Authentication.Controllers;

/// <summary>
/// Discord signup completion and Discord login. Errors go back to the site as ?discordError=:
/// cancelled, expired, failed, unavailable, taken, username_taken, signup_failed, incomplete, not_linked.
/// </summary>
[ApiController]
[Route("/v1")]
[ApiExplorerSettings(GroupName = "v1")]
public class DiscordController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly UsersClient _users;
	private readonly AuthTokenService _tokens;
	private readonly AccountInfoClient _accountInfo;
	private readonly DiscordOAuth _discord;
	private readonly IDistributedCache _cache;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;
	private readonly string? _cookieDomain;
	private readonly ILogger<DiscordController> _logger;
	private readonly DiscordClient _bot;

	public DiscordController(AppDbContext db, UsersClient users, AuthTokenService tokens, AccountInfoClient accountInfo,
		DiscordOAuth discord, IDistributedCache cache, IServiceResolver resolver, IHttpClientFactory http,
		IConfiguration config, ILogger<DiscordController> logger, DiscordClient bot)
	{
		_db = db;
		_users = users;
		_tokens = tokens;
		_accountInfo = accountInfo;
		_discord = discord;
		_cache = cache;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
		_cookieDomain = config["Auth:CookieDomain"];
		_logger = logger;
		_bot = bot;
	}

	private static IActionResult Fail(int code, string message, int status = 403) =>
		new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private IActionResult Back(string page, string error) => Redirect(_discord.SiteRedirect(page, error));

	private async Task DeleteState(Guid stateId)
	{
		try
		{
			await _db.SavedStates.Where(x => x.Id == stateId).ExecuteDeleteAsync();
		}
		catch (Exception e)
		{
			_logger.LogError(e, "Failed to delete signup state {StateId}", stateId);
		}
	}

	private async Task StartSessionAsync(long userId)
	{
		var tokens = await _tokens.CreateSessionAsync(userId);
		Response.Cookies.Append(RobloSecurity.CookieName, tokens.CookieValue, AuthTokenService.SessionCookie(_cookieDomain));
		Response.Headers["X-CSRF-TOKEN"] = tokens.CsrfToken;
		await AuthenticationController.SyncLocaleAsync(HttpContext, _resolver, _http, _key, _cookieDomain, userId);
	}

	/// <summary>
	/// Starts a Discord login. Redirects to Discord.
	/// </summary>
	[HttpGet("login/discord")]
	public Task<IActionResult> LoginStart([FromQuery] string? returnUrl) =>
		StartFlowAsync(DiscordOAuth.KindLogin, "/login", DiscordOAuth.SafeReturnUrl(returnUrl));

	/// <summary>Starts a Discord flow from a page navigation: always ends in a redirect, never a raw error page.</summary>
	private async Task<IActionResult> StartFlowAsync(string kind, string page, string? returnUrl = null)
	{
		try
		{
			var url = await _discord.BeginAsync(Request, Response, kind, null, returnUrl);
			return Redirect(url);
		}
		catch (DiscordUnavailableException e)
		{
			_logger.LogError(e, "Discord {Kind} can't start: the discord service is down or not set up.", kind);
			return Back(page, "unavailable");
		}
		catch (Exception e)
		{
			_logger.LogError(e, "Failed to start Discord {Kind}.", kind);
			return Back(page, "failed");
		}
	}

	/// <summary>
	/// Discord OAuth callback for both signup and login (one registered redirect URI).
	/// </summary>
	[HttpGet("signup/discord/callback")]
	public async Task<IActionResult> Callback(
		[FromQuery] string? code,
		[FromQuery] string? state,
		[FromQuery] string? error)
	{
		DiscordOAuth.Flow? flow;
		try
		{
			flow = await _discord.TakeFlowAsync(Request, state);
		}
		catch (Exception e)
		{
			_logger.LogError(e, "Reading the Discord flow failed.");
			return Back("/login", "failed");
		}

		if (flow == null)
			return Back("/login", "expired"); // unknown, used, or started in another browser

		var page = flow.Kind == DiscordOAuth.KindLogin ? "/login"
			: flow.Kind == DiscordOAuth.KindLink ? AccountPage
			: flow.Kind == DiscordOAuth.KindReset ? ResetPage
			: flow.Kind == DiscordOAuth.KindUsernames ? UsernamesPage
			: "/"; // the signup form is the landing page

		try
		{
			return await CallbackFor(flow, page, code, error);
		}
		catch (Exception e)
		{
			// a page navigation: never answer with a raw 500 (database or users service down)
			_logger.LogError(e, "Discord {Kind} callback failed.", flow.Kind);
			return Back(page, flow.Kind == DiscordOAuth.KindSignup ? "signup_failed" : "failed");
		}
	}

	private async Task<IActionResult> CallbackFor(DiscordOAuth.Flow flow, string page, string? code, string? error)
	{
		if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code))
		{
			if (flow.SignupId is Guid sid) await DeleteState(sid);
			return Back(page, !string.IsNullOrEmpty(error) ? "cancelled" : "failed");
		}

		DiscordOAuth.Identity? discord;
		try
		{
			discord = await _discord.ExchangeAsync(code);
		}
		catch (DiscordUnavailableException e)
		{
			_logger.LogError(e, "Discord {Kind} callback: the discord service is down or not set up.", flow.Kind);
			if (flow.SignupId is Guid sid) await DeleteState(sid);
			return Back(page, "unavailable");
		}
		if (discord == null)
		{
			if (flow.SignupId is Guid sid) await DeleteState(sid);
			return Back(page, "failed");
		}

		if (flow.Kind == DiscordOAuth.KindLogin)
			return await FinishLogin(discord, flow.ReturnUrl);

		if (flow.Kind == DiscordOAuth.KindSignup && flow.SignupId is Guid signupId)
			return await FinishSignup(signupId, discord);

		if (flow.Kind == DiscordOAuth.KindLink && flow.UserId is long linkUserId)
			return await FinishLink(linkUserId, discord);

		if (flow.Kind == DiscordOAuth.KindReset)
			return await FinishReset(discord);

		if (flow.Kind == DiscordOAuth.KindUsernames)
			return await FinishUsernames(discord);

		return Back("/login", "expired");
	}

	private async Task<IActionResult> FinishSignup(Guid stateId, DiscordOAuth.Identity discord)
	{
		// Atomic claim. Only one callback can claim this signup.
		var claimed = await _db.SavedStates
			.Where(x => x.Id == stateId && x.ExpiresAt > DateTime.UtcNow && !x.Processing)
			.ExecuteUpdateAsync(s => s.SetProperty(x => x.Processing, true));

		if (claimed != 1)
			return Back("/", "expired");

		var saved = await _db.SavedStates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == stateId);
		if (saved == null || string.IsNullOrEmpty(saved.username) || string.IsNullOrEmpty(saved.passwordHash) || saved.birthday == null)
		{
			await DeleteState(stateId);
			return Back("/", "expired");
		}

		// The pending signup is single use from here on: the user goes back to the form on any failure.
		long userId;
		try
		{
			// the limit is checked again inside users, atomically, so racing callbacks can't both pass
			userId = await _users.CreateUserAsync(saved.username, saved.username, discord.Id, _discord.MaxAccountsPerDiscord, discord.Username);
		}
		catch (InternalError e) when (e.Code == 3)
		{
			await DeleteState(stateId);
			return Back("/", "username_taken");
		}
		catch (InternalError e) when (e.Code == 9)
		{
			await DeleteState(stateId);
			return Back("/", "taken");
		}
		catch (Exception e)
		{
			_logger.LogError(e, "Failed to create user for signup state {StateId}", stateId);
			await DeleteState(stateId);
			return Back("/", "signup_failed");
		}

		// The user exists (linked to this Discord account), so if anything below fails
		// they can still get in with "Log in with Discord".
		await DeleteState(stateId); // don't keep the password hash around

		try
		{
			// a row can already be there for this id (left behind by an account that no longer exists): that password is not this user's
			var old = await _db.Credentials.FirstOrDefaultAsync(x => x.UserId == userId);
			if (old == null)
				_db.Credentials.Add(new UserCredentials { UserId = userId, PasswordHash = saved.passwordHash });
			else
			{
				_logger.LogWarning("New user {UserId} had a leftover password row; replacing it.", userId);
				old.PasswordHash = saved.passwordHash;
				old.IsBanned = false;
				old.BanReason = null;
			}
			await _db.SaveChangesAsync();
			await _tokens.RevokeAllExceptAsync(userId, null); // and any session left from that account
		}
		catch (Exception e)
		{
			_logger.LogError(e, "User {UserId} was created, but saving the password failed.", userId);
			return Back("/login", "incomplete");
		}

		var bd = saved.birthday.Value;
		for (var attempt = 1; attempt <= 2; attempt++)
		{
			try
			{
				await _accountInfo.SetBirthdateAsync(userId, bd.Month, bd.Day, bd.Year, (int?)saved.gender);
				break;
			}
			catch (Exception e)
			{
				_logger.LogError(e, "Setting the birthdate for new user {UserId} failed (attempt {Attempt}).", userId, attempt);
			}
		}

		try
		{
			await StartSessionAsync(userId);
		}
		catch (Exception e)
		{
			_logger.LogError(e, "User {UserId} was created, but starting a session failed.", userId);
			return Back("/login", "incomplete");
		}

		return Redirect(_discord.SiteUrl + "/home");
	}

	private async Task<IActionResult> FinishLogin(DiscordOAuth.Identity discord, string? returnUrl)
	{
		var discordId = discord.Id;

		try
		{
			await _users.SetDiscordUsernameAsync(discordId, discord.Username); // keep account settings showing the current name
		}
		catch (Exception e)
		{
			_logger.LogWarning(e, "Refreshing the stored Discord username failed.");
		}

		List<InternalUser> accounts;
		try
		{
			accounts = await _users.GetAccountsByDiscordAsync(discordId);
		}
		catch (Exception e)
		{
			_logger.LogError(e, "Discord account lookup failed.");
			return Back("/login", "failed");
		}

		if (accounts.Count == 0)
			return Back("/login", "not_linked");

		if (accounts.Count == 1)
		{
			try
			{
				await StartSessionAsync(accounts[0].Id);
			}
			catch (Exception e)
			{
				_logger.LogError(e, "Starting a Discord login session failed for {UserId}.", accounts[0].Id);
				return Back("/login", "failed");
			}
			return Redirect(_discord.SiteUrl + (returnUrl ?? "/home"));
		}

		// several accounts: let the user pick (the site page calls the two endpoints below)
		await _discord.SavePickAsync(Response, new DiscordOAuth.Pick { DiscordId = discordId, ReturnUrl = returnUrl });
		return Redirect(_discord.SiteUrl + "/login/discord");
	}

	private const string AccountPage = "/my/account";
	private const string ResetPage = "/login/forgot-password-or-username";
	private const string UsernamesPage = ResetPage + "?tab=username";

	private async Task<(SessionInfo? session, IActionResult? fail)> SignedInAsync(bool write)
	{
		var session = await _tokens.ValidateSessionAsync(Request.Cookies[RobloSecurity.CookieName]);
		if (session == null)
			return (null, Fail(0, "Authorization has been denied for this request.", 401));
		if (write && !string.IsNullOrEmpty(session.CsrfToken) && Request.Headers["X-CSRF-TOKEN"].ToString() != session.CsrfToken)
		{
			Response.Headers["x-csrf-token"] = session.CsrfToken;
			return (null, Fail(0, "Token Validation Failed"));
		}
		return (session, null);
	}

	/// <summary>
	/// The Discord account linked to the signed-in user.
	/// </summary>
	[HttpGet("discord")]
	public async Task<IActionResult> Status()
	{
		var (session, fail) = await SignedInAsync(false);
		if (fail != null) return fail;

		var linked = await _users.GetDiscordAsync(session!.UserId);
		return Ok(new
		{
			linked = linked?.DiscordId != null,
			username = linked?.DiscordId != null ? linked.Value.DiscordUsername : null
		});
	}

	/// <summary>
	/// Starts linking a Discord account to the signed-in user. Returns the Discord URL to go to.
	/// </summary>
	/// <response code="400">1: Your account is already linked to Discord. 2: Discord is unavailable.</response>
	[HttpPost("discord/link")]
	public async Task<IActionResult> LinkStart()
	{
		var (session, fail) = await SignedInAsync(true);
		if (fail != null) return fail;

		var linked = await _users.GetDiscordAsync(session!.UserId);
		if (linked?.DiscordId != null)
			return Fail(1, "Your account is already linked to Discord.", 400);

		try
		{
			var discordUrl = await _discord.BeginAsync(Request, Response, DiscordOAuth.KindLink, null, null, session.UserId);
			return Ok(new { discordUrl });
		}
		catch (DiscordUnavailableException e)
		{
			_logger.LogError(e, "Discord linking can't start: the discord service is down or not set up.");
			return Fail(2, "Linking Discord is unavailable right now. Please try again later.", 400);
		}
	}

	private async Task<IActionResult> FinishLink(long userId, DiscordOAuth.Identity discord)
	{
		// still signed in as the account that started linking (not logged out or switched meanwhile)
		var session = await _tokens.ValidateSessionAsync(Request.Cookies[RobloSecurity.CookieName]);
		if (session == null || session.UserId != userId)
			return Back(AccountPage, "expired");

		try
		{
			// limit + "already linked" are checked atomically inside users
			await _users.LinkDiscordAsync(userId, discord.Id, discord.Username, _discord.MaxAccountsPerDiscord);
		}
		catch (InternalError e) when (e.Code == 9)
		{
			return Back(AccountPage, "link_taken");
		}
		catch (InternalError e) when (e.Code == 10)
		{
			return Back(AccountPage, "already_linked");
		}

		return Redirect(_discord.SiteUrl + AccountPage + "?discordLinked=1");
	}

	/// <summary>
	/// Accounts the pending Discord login can sign in to. The first one (oldest) is the default.
	/// </summary>
	/// <response code="403">0: Discord login expired.</response>
	[HttpGet("login/discord/accounts")]
	public async Task<IActionResult> Accounts()
	{
		var pick = await _discord.GetPickAsync(Request);
		if (pick == null)
			return Fail(0, "Your Discord login expired. Please try again.");

		var accounts = await _users.GetAccountsByDiscordAsync(pick.DiscordId);
		if (accounts.Count == 0)
			return Fail(0, "Your Discord login expired. Please try again.");

		return Ok(new
		{
			accounts = accounts.Select(x => new { id = x.Id, name = x.Name, displayName = x.DisplayName }),
			defaultUserId = accounts[0].Id
		});
	}

	public class SelectRequest
	{
		/// <summary>Account to log in to. Omitted or 0 logs in to the default (oldest) account.</summary>
		public long? userId { get; set; }
	}

	/// <summary>
	/// Finishes a Discord login with the chosen account.
	/// </summary>
	/// <response code="403">0: Discord login expired. 1: Account not linked to this Discord account.</response>
	[HttpPost("login/discord/select")]
	public async Task<IActionResult> Select([FromBody] SelectRequest? request)
	{
		var pick = await _discord.GetPickAsync(Request);
		if (pick == null)
			return Fail(0, "Your Discord login expired. Please try again.");

		var accounts = await _users.GetAccountsByDiscordAsync(pick.DiscordId);
		if (accounts.Count == 0)
			return Fail(0, "Your Discord login expired. Please try again.");

		var wanted = request?.userId is > 0 ? request.userId.Value : accounts[0].Id;
		var user = accounts.FirstOrDefault(x => x.Id == wanted);
		if (user == null)
			return Fail(1, "That account isn't linked to your Discord account.");

		await _discord.ClearPickAsync(Request, Response); // one use
		await StartSessionAsync(user.Id);

		// punished users still log in, the site sends them to not-approved
		var banned = await _cache.GetStringAsync("moderated:" + user.Id) != null;
		return Ok(new
		{
			user = new { id = user.Id, name = user.Name, displayName = user.DisplayName },
			isBanned = banned,
			returnUrl = pick.ReturnUrl ?? "/home"
		});
	}

	// ---- password reset with Discord: verify Discord, pick one of its accounts, set a new password ----

	/// <summary>
	/// Starts a password reset with Discord. Redirects to Discord.
	/// </summary>
	[HttpGet("password-reset/discord")]
	public Task<IActionResult> ResetStart() => StartFlowAsync(DiscordOAuth.KindReset, ResetPage);

	private async Task<IActionResult> FinishReset(DiscordOAuth.Identity discord)
	{
		var accounts = await _users.GetAccountsByDiscordAsync(discord.Id);
		if (accounts.Count == 0)
			return Back(ResetPage, "not_linked");

		try
		{
			await _users.SetDiscordUsernameAsync(discord.Id, discord.Username);
		}
		catch (Exception e)
		{
			_logger.LogWarning(e, "Refreshing the stored Discord username failed.");
		}

		await _discord.SavePickAsync(Response, new DiscordOAuth.Pick { DiscordId = discord.Id }, reset: true);
		return Redirect(_discord.SiteUrl + ResetPage + "?discord=1");
	}

	/// <summary>
	/// Accounts the verified Discord account can reset the password of. The first one (oldest) is the default.
	/// </summary>
	/// <response code="403">0: Discord verification expired.</response>
	[HttpGet("password-reset/discord/accounts")]
	public async Task<IActionResult> ResetAccounts()
	{
		var pick = await _discord.GetPickAsync(Request, reset: true);
		if (pick == null)
			return Fail(0, "Your Discord verification expired. Please try again.");

		var accounts = await _users.GetAccountsByDiscordAsync(pick.DiscordId);
		if (accounts.Count == 0)
			return Fail(0, "Your Discord verification expired. Please try again.");

		return Ok(new
		{
			accounts = accounts.Select(x => new { id = x.Id, name = x.Name, displayName = x.DisplayName }),
			defaultUserId = accounts[0].Id
		});
	}

	public class ResetRequest
	{
		public long userId { get; set; }
		public string? password { get; set; }
	}

	/// <summary>
	/// Sets a new password on an account linked to the verified Discord account, signs every
	/// session out, then signs this browser in to that account.
	/// </summary>
	/// <response code="400">7: Invalid password.</response>
	/// <response code="403">0: Discord verification expired. 1: Account not linked to this Discord account.</response>
	[HttpPost("password-reset/discord/reset")]
	public async Task<IActionResult> Reset([FromBody] ResetRequest request)
	{
		var pick = await _discord.GetPickAsync(Request, reset: true);
		if (pick == null)
			return Fail(0, "Your Discord verification expired. Please try again.");

		var accounts = await _users.GetAccountsByDiscordAsync(pick.DiscordId);
		var user = accounts.FirstOrDefault(x => x.Id == request.userId);
		if (user == null)
			return Fail(1, "That account isn't linked to your Discord account.");

		PasswordValidator.PasswordValidationResult check;
		try { check = PasswordValidator.Validate(user.Name, request.password); }
		catch (ArgumentException) { return Fail(7, "Password must be between 8 and 200 characters long", 400); }
		if (!check.Valid)
			return Fail(7, check.Status switch
			{
				Api.Models.PasswordValidationStatus.ShortPasswordError => "Password must be between 8 and 200 characters long",
				Api.Models.PasswordValidationStatus.WeakPasswordError => "Password is too weak",
				Api.Models.PasswordValidationStatus.PasswordSameAsUsernameError => "Password must not be your username",
				Api.Models.PasswordValidationStatus.ForbiddenPasswordError => "Password is not allowed",
				Api.Models.PasswordValidationStatus.DumbStringsError => "Password is too simple.",
				_ => "Please create a more complex password"
			}, 400);

		var creds = await _db.Credentials.FirstOrDefaultAsync(x => x.UserId == user.Id);
		if (creds == null)
			_db.Credentials.Add(new UserCredentials { UserId = user.Id, PasswordHash = PasswordHasher.Hash(request.password!) });
		else
			creds.PasswordHash = PasswordHasher.Hash(request.password!);
		await _db.SaveChangesAsync();

		await _discord.ClearPickAsync(Request, Response, reset: true); // one use
		await _tokens.RevokeAllExceptAsync(user.Id, null); // whoever had the old password is out
		await StartSessionAsync(user.Id);

		return Ok(new { user = new { id = user.Id, name = user.Name, displayName = user.DisplayName } });
	}

	// ---- username recovery: verify Discord, the bot DMs every username linked to it ----

	/// <summary>
	/// Starts username recovery with Discord. Redirects to Discord; afterwards the bot DMs the usernames.
	/// </summary>
	[HttpGet("username-recovery/discord")]
	public Task<IActionResult> UsernamesStart() => StartFlowAsync(DiscordOAuth.KindUsernames, UsernamesPage);

	// Discord markdown: usernames like a_b would turn italic, display names could hold links or formatting
	private static string Escape(string text) =>
		System.Text.RegularExpressions.Regex.Replace(text, @"([\\*_~`|>#\-\[\]()<@:])", @"\$1");

	private async Task<IActionResult> FinishUsernames(DiscordOAuth.Identity discord)
	{
		var accounts = await _users.GetAccountsByDiscordAsync(discord.Id);
		if (accounts.Count == 0)
			return Back(UsernamesPage, "not_linked");

		var host = new Uri(_discord.SiteUrl).Host;
		var lines = new List<string> { "Accounts on " + Escape(host) + " linked to your Discord account:" };
		foreach (var a in accounts.Take(50))
			lines.Add("- **" + Escape(a.Name) + "**" + (string.IsNullOrEmpty(a.DisplayName) || a.DisplayName == a.Name ? "" : " (" + Escape(a.DisplayName) + ")"));
		lines.Add("");
		lines.Add("Log in at " + _discord.SiteUrl + "/login");
		lines.Add("Forgot the password? Reset it with Discord at " + _discord.SiteUrl + ResetPage);
		lines.Add("If you didn't ask for this, you can ignore this message.");

		DiscordClient.DmResult sent;
		try
		{
			sent = await _bot.SendDmAsync(discord.Id, string.Join("\n", lines));
		}
		catch (DiscordUnavailableException e)
		{
			_logger.LogError(e, "Username DM failed: the discord bot is offline or not set up.");
			return Back(UsernamesPage, "unavailable");
		}

		if (sent != DiscordClient.DmResult.Sent)
			return Back(UsernamesPage, "dm_failed"); // not in a server with the bot, or DMs off

		return Redirect(_discord.SiteUrl + UsernamesPage + "&discordSent=1");
	}
}
