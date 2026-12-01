using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Users.Api.Internal;
using Roblox.Users.Database;
using Roblox.Users.Models.Users;
using Roblox.Users.Services;

namespace Roblox.Users.Controllers.Internal.V1;

[ApiController]
[Route("/i1")]
[ApiExplorerSettings(GroupName = "i1")]
public class UsersController : ControllerBase
{
	private readonly UsersService _usersService;
	private readonly AppDbContext _db;
	private readonly string _key;

	public UsersController(UsersService usersService, AppDbContext db, IConfiguration config)
	{
		_usersService = usersService;
		_db = db;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private bool KeyOk() => InternalAuth.KeyOk(Request, _key); // check key

	/// <summary>
	/// Creates a user.
	/// </summary>
	/// <param name="request">
	/// If userId is specified (not null) it will be used instead.
	/// </param>
	/// <response code="200">
	/// OK
	/// </response>
	/// <response code="400">
	/// 2: Invalid userId (user already exists) <br />
	/// 3: Invalid username (username already exists) <br />
	/// 4: Invalid username (username is invalid) <br />
	/// 5: Invalid displayName (displayName is invalid) <br />
	/// 6: Invalid status (status is invalid) <br />
	/// 7: Invalid userId (userId is invalid)
	/// </response>
	/// <response code="403">
	/// 0: Invalid access key
	/// </response>
	[HttpPost("create-user")]
	[ProducesResponseType(200)]
	public async Task<IActionResult> CreateUser([FromBody] CreateUserRequest request)
	{
		if (!KeyOk()) return InternalAuth.Denied();
		if (request.userId < 1) return BadRequest(new { errors = new[] { new { code = 7, message = "Invalid userId (userId is invalid)" } } });
		long? discordId = null;
		if (!string.IsNullOrWhiteSpace(request.discordId))
		{
			if (!long.TryParse(request.discordId, out var parsedDiscordId) || parsedDiscordId <= 0)
				return BadRequest(new { errors = new[] { new { code = 8, message = "Invalid Discord ID." } } });

			discordId = parsedDiscordId;
		}
		CreateUserResponse output = await _usersService.CreateUser(request.userId ?? 0, request.username, request.displayName, request.status, discordId, request.maxDiscordAccounts, request.discordUsername);
		if (output.Status != CreateUserStatus.Success)
		{
			return output.Status switch
			{
				CreateUserStatus.UserAlreadyExists => BadRequest(new { errors = new[] { new { code = 2, message = "Invalid userId (user already exists)" } } }),
				CreateUserStatus.UsernameAlreadyExists => BadRequest(new { errors = new[] { new { code = 3, message = "Invalid username (username already exists)" } } }),
				CreateUserStatus.InvalidUsername => BadRequest(new { errors = new[] { new { code = 4, message = "Invalid username (username is invalid)" } } }),
				CreateUserStatus.InvalidDisplayName => BadRequest(new { errors = new[] { new { code = 5, message = "Invalid displayName (displayName is invalid)" } } }),
				CreateUserStatus.InvalidStatus => BadRequest(new { errors = new[] { new { code = 6, message = "Invalid status (status is invalid)" } } }),
				CreateUserStatus.DiscordLimitReached => BadRequest(new { errors = new[] { new { code = 9, message = "Discord account limit reached." } } }),
				CreateUserStatus.UnknownError => StatusCode(500, new { errors = new[] { new { code = 0, message = "account creation failed" } } }),
				_ => throw new NotImplementedException($"Unhandled status {output.Status}")
			};
		}

		// TODO create other data for the user, such as inventory, friends, etc. by using clients for those services
		return Ok(new { userId = output.User!.Id });
	}

	/// <summary>
	/// Gets all account IDs linked to a Discord account.
	/// </summary>
	[HttpGet("users/by-discord/{discordId:long}")]
	public async Task<IActionResult> GetByDiscord(long discordId)
	{
		if (!KeyOk()) return InternalAuth.Denied();

		if (discordId <= 0)
			return BadRequest(new { errors = new[] { new { code = 8, message = "Invalid Discord ID." } } });

		var accounts = await _db.Users
			.AsNoTracking()
			.Where(x => x.DiscordId == discordId)
			.OrderBy(x => x.Id)
			.Select(x => new { id = x.Id, name = x.Username, displayName = x.DisplayName ?? x.Username })
			.ToListAsync();

		return Ok(new
		{
			discordId,
			accountIds = accounts.Select(x => x.id),
			accounts
		});
	}

	/// <summary>
	/// The Discord account linked to a user (discordId null when none).
	/// </summary>
	[HttpGet("users/{userId:long}/discord")]
	public async Task<IActionResult> GetDiscord(long userId)
	{
		if (!KeyOk()) return InternalAuth.Denied();

		var user = await _db.Users.AsNoTracking()
			.Where(x => x.Id == userId)
			.Select(x => new { x.DiscordId, x.DiscordUsername })
			.FirstOrDefaultAsync();
		if (user == null)
			return NotFound(new { errors = new[] { new { code = 1, message = "User not found." } } });

		return Ok(new { discordId = user.DiscordId?.ToString(), discordUsername = user.DiscordUsername });
	}

	/// <summary>
	/// Links a Discord account to an existing user.
	/// </summary>
	/// <response code="400">1: User not found. 8: Invalid Discord ID. 9: Discord account limit reached. 10: Already linked to another Discord account.</response>
	[HttpPost("users/{userId:long}/discord/link")]
	public async Task<IActionResult> LinkDiscord(long userId, [FromBody] LinkDiscordRequest request)
	{
		if (!KeyOk()) return InternalAuth.Denied();

		if (!long.TryParse(request.discordId, out var discordId) || discordId <= 0)
			return BadRequest(new { errors = new[] { new { code = 8, message = "Invalid Discord ID." } } });

		var status = await _usersService.LinkDiscord(userId, discordId, request.discordUsername, request.maxDiscordAccounts);
		return status switch
		{
			UsersService.LinkDiscordStatus.Success => Ok(new { }),
			UsersService.LinkDiscordStatus.UserNotFound => BadRequest(new { errors = new[] { new { code = 1, message = "User not found." } } }),
			UsersService.LinkDiscordStatus.DiscordLimitReached => BadRequest(new { errors = new[] { new { code = 9, message = "Discord account limit reached." } } }),
			_ => BadRequest(new { errors = new[] { new { code = 10, message = "Already linked to another Discord account." } } })
		};
	}

	/// <summary>
	/// Updates the stored Discord username on every account linked to a Discord account.
	/// </summary>
	[HttpPost("users/by-discord/{discordId:long}/username")]
	public async Task<IActionResult> SetDiscordUsername(long discordId, [FromBody] DiscordUsernameRequest request)
	{
		if (!KeyOk()) return InternalAuth.Denied();
		await _usersService.SetDiscordUsername(discordId, request.discordUsername);
		return Ok(new { });
	}

	/// <summary>
	/// Gets the number of accounts linked to a Discord account.
	/// </summary>
	[HttpGet("users/by-discord/{discordId:long}/count")]
	public async Task<IActionResult> GetDiscordAccountCount(long discordId)
	{
		if (!KeyOk()) return InternalAuth.Denied();

		if (discordId <= 0)
			return BadRequest(new { errors = new[] { new { code = 8, message = "Invalid Discord ID." } } });

		var count = await _db.Users
			.CountAsync(x => x.DiscordId == discordId);

		return Ok(new
		{
			discordId,
			count
		});
	}

	/// <summary>
	/// Gets a user by username.
	/// </summary>
	/// <response code="200">
	/// OK
	/// </response>
	/// <response code="404">
	/// 0: User not found.
	/// </response>
	/// <response code="403">
	/// 0: Invalid access key
	/// </response>
	[HttpPost("users/by-username")]
	public async Task<IActionResult> GetByUsername([FromBody] ByUsernameRequest request)
	{
		if (!KeyOk()) return InternalAuth.Denied();
		if (string.IsNullOrWhiteSpace(request.username))
			return BadRequest(new { errors = new[] { new { code = 0, message = "Username is required." } } });

		var user = await _db.Users.FirstOrDefaultAsync(x => x.Username == request.username);
		if (user == null)
			return NotFound(new { errors = new[] { new { code = 0, message = "User not found." } } });

		return Ok(new { id = user.Id, name = user.Username, displayName = user.DisplayName ?? user.Username });
	}

	/// <summary>
	/// Pages users for the admin panel, keyword matches id, username or display name.
	/// </summary>
	[HttpGet("users")]
	public async Task<IActionResult> List([FromQuery] string? keyword, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
	{
		if (!KeyOk()) return InternalAuth.Denied();
		pageSize = Math.Clamp(pageSize, 1, 200);
		var q = _db.Users.AsQueryable();
		if (!string.IsNullOrWhiteSpace(keyword))
		{
			var kw = keyword.Trim();
			q = long.TryParse(kw, out var id)
				? q.Where(x => x.Id == id || x.Username.Contains(kw))
				: q.Where(x => x.Username.Contains(kw) || (x.DisplayName != null && x.DisplayName.Contains(kw)));
		}
		var total = await q.CountAsync();
		var rows = await q.OrderByDescending(x => x.Id).Skip((Math.Max(1, page) - 1) * pageSize).Take(pageSize)
			.Select(x => new { id = x.Id, name = x.Username, displayName = x.DisplayName ?? x.Username, created = x.CreatedAt })
			.ToListAsync();
		return Ok(new { total, data = rows });
	}
}
