using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.ServiceDiscovery;
using Roblox.Users.Database;

namespace Roblox.Users.Controllers;

/// <summary>
/// 2021 My Feed: status posts ("What are you up to?") from you and your friends, newest first.
/// </summary>
[ApiController]
[ApiExplorerSettings(GroupName = "v1")]
public class FeedController : ControllerBase
{
	private readonly AppDbContext _db;
	private readonly Roblox.Authentication.Client.AuthClient _auth;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public FeedController(AppDbContext db, Roblox.Authentication.Client.AuthClient auth, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_db = db;
		_auth = auth;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private async Task<List<long>> FriendIdsAsync(long userId)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync("friends");
			if (svc == null || !svc.Endpoints.Any()) return new();
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(5);
			using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + "/i1/users/" + userId + "/friends");
			req.Headers.Add("X-Internal-Key", _key);
			using var res = await client.SendAsync(req);
			if (!res.IsSuccessStatusCode) return new();
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			return doc.RootElement.GetProperty("friendIds").EnumerateArray().Select(x => x.GetInt64()).ToList();
		}
		catch { return new(); }
	}

	/// <summary>
	/// Feed page: your posts and your friends' posts. cursor is the last post id seen.
	/// </summary>
	[HttpGet("/v1/feed")]
	public async Task<IActionResult> Feed([FromQuery] long? cursor, [FromQuery] int? limit)
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
		if (check == null) return Unauthorized(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });
		var take = Math.Clamp(limit ?? 20, 1, 50);
		var who = await FriendIdsAsync(check.UserId);
		who.Add(check.UserId);
		// only posts people made themselves, moderator resets are audit rows too
		var rows = await _db.StatusChanges
			.Where(x => who.Contains(x.UserId) && x.Cause == "{self}" && (cursor == null || x.Id < cursor))
			.OrderByDescending(x => x.Id).Take(take + 1).ToListAsync();
		var page = rows.Take(take).ToList();
		var ids = page.Select(x => x.UserId).Distinct().ToList();
		var users = await _db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
		return Ok(new
		{
			nextPageCursor = rows.Count > take ? page.Last().Id.ToString() : null,
			data = page.Select(x => new
			{
				id = x.Id,
				userId = x.UserId,
				name = users.TryGetValue(x.UserId, out var u) ? u.Username : "",
				displayName = users.TryGetValue(x.UserId, out var u2) ? (u2.DisplayName ?? u2.Username) : "",
				status = x.Status,
				created = DateTime.SpecifyKind(x.ChangedAt, DateTimeKind.Utc)
			})
		});
	}
}
