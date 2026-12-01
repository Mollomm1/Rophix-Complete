using Microsoft.AspNetCore.Mvc;
using Roblox.ApiProxy.Services;
using Roblox.Authentication.Client;
using Roblox.ServiceDiscovery;
using System.Text.Json;

namespace Roblox.ApiProxy.Controllers;

[ApiController]
public class CompatController : ControllerBase
{

	private readonly Db _db;
	private readonly AuthClient _auth;
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;

	public CompatController(Db db, AuthClient auth, IServiceResolver resolver, IHttpClientFactory http, IConfiguration config)
	{
		_db = db;
		_auth = auth;
		_resolver = resolver;
		_http = http;
		_key = config["Internal:AccessKey"] ?? "";
	}

	// one internal GET, null when the service is down or says no
	private async Task<JsonDocument?> GetAsync(string service, string path)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(5);
			using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port + path);
			req.Headers.Add("X-Internal-Key", _key);
			using var res = await client.SendAsync(req);
			if (!res.IsSuccessStatusCode) return null;
			return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
		}
		catch { return null; }
	}

	private static IActionResult Denied() => new UnauthorizedObjectResult(
		new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } });

	/// <summary>
	/// Browser tracker id for studio/player. No ab tests here, any id works.
	/// </summary>
	[HttpPost("/device/initialize")]
	public IActionResult DeviceInit() => Ok(new { browserTrackerId = Random.Shared.NextInt64(1_000_000_000, 9_999_999_999), appDeviceIdentifier = (string?)null });

	/// <summary>
	/// Gets the logged-in user. 401 when logged out.
	/// </summary>
	[HttpGet("/users/account-info")]
	public async Task<IActionResult> AccountInfo()
	{
		var check = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]); // check session
		if (check == null) return Denied();
		var u = await _db.RowAsync("users", "SELECT Id, Username, DisplayName FROM Users WHERE Id = @id",
			("@id", check.UserId));
		if (u == null) return Denied();
		// the in game purchase prompt reads RobuxBalance + MembershipType from here (4 = premium)
		using var bal = await GetAsync("economy", "/i1/balances/" + check.UserId);
		using var mem = await GetAsync("premiumfeatures", "/i1/users/" + check.UserId + "/membership");
		var robux = bal != null && bal.RootElement.TryGetProperty("robux", out var r) && r.ValueKind == JsonValueKind.Number ? r.GetInt64() : 0;
		var premium = mem != null && mem.RootElement.TryGetProperty("isPremium", out var ip) && ip.ValueKind == JsonValueKind.True;
		return new JsonResult(new
		{
			UserId = Db.L(u["Id"]),
			Username = Db.S(u["Username"]),
			DisplayName = Db.S(u["DisplayName"]),
			HasPasswordSet = true,
			Email = (string?)null,
			AgeBracket = 0,
			Roles = Array.Empty<string>(),
			MembershipType = premium ? 4 : 0,
			RobuxBalance = robux,
			NotificationCount = 0,
			EmailNotificationEnabled = false,
			PasswordNotificationEnabled = false
		}, new JsonSerializerOptions());
	}

	/// <summary>
	/// Experiment enrollments. Empty until abtesting exists.
	/// </summary>
	[HttpPost("/v1/enrollments")]
	public IActionResult Enrollments() => Ok(new { data = Array.Empty<object>() });

	/// <summary>
	/// Batch enrollment lookup. No experiments run here, so every asked one comes back enrolled in variation 1 (control).
	/// The app's login page reads its variation, an empty list left it nil and the login button did nothing.
	/// </summary>
	[HttpPost("/v1/get-enrollments")]
	public IActionResult GetEnrollments([FromBody] JsonElement body)
	{
		var data = new List<object>();
		if (body.ValueKind == JsonValueKind.Array)
			foreach (var x in body.EnumerateArray())
			{
				string? S(string n) => x.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
				long L(string n) => x.TryGetProperty(n, out var v) && v.TryGetInt64(out var l) ? l : 0;
				data.Add(new
				{
					SubjectType = S("SubjectType") ?? "BrowserTracker", SubjectTargetId = L("SubjectTargetId"),
					ExperimentName = S("ExperimentName") ?? "", Status = "Enrolled", Variation = 1
				});
			}
		return new JsonResult(new { data }, new JsonSerializerOptions());
	}

	/// <summary>
	/// App policy content. Empty behaviors until policy exists.
	/// </summary>
	[HttpGet("/universal-app-configuration/v1/behaviors/app-policy/content")]
	public IActionResult AppPolicy() => Ok(new { behaviors = new { } });

	/// <summary>
	/// App patch manifest. The client polls this while joining; a 404 leaves it retrying.
	/// </summary>
	[HttpGet("/universal-app-configuration/v1/behaviors/app-patch/content")]
	public IActionResult AppPatch() =>
		// same shape as the app's built in default (Canary + Stable channels), asset 0 = no lua patch to download
		Content("{\"SchemaVersion\":\"1\",\"CanaryPercentage\":0.0,\"CanaryUserIds\":[],\"CanaryAppInstallationIds\":[]," +
			"\"Canary\":{\"AssetId\":\"0\",\"AssetVersion\":\"0\",\"IsForcedUpdate\":false,\"AppStorageResetId\":\"0\"}," +
			"\"Stable\":{\"AssetId\":\"0\",\"AssetVersion\":\"0\",\"IsForcedUpdate\":false,\"AppStorageResetId\":\"0\"}}", "text/plain");

	/// <summary>
	/// Player policies the client checks before it finishes loading. 404 here stalls the join screen,
	/// so answer with the permissive defaults a normal account gets.
	/// </summary>
	[HttpGet("/v1/player-policies-client")]
	public IActionResult PlayerPolicies() => Ok(new
	{
		isSubjectToChinaPolicies = false,
		arePaidRandomItemsRestricted = false,
		isPaidItemTradingAllowed = true,
		areAdsAllowed = true,
		allowedExternalLinkReferences = new[] { "Discord", "YouTube", "Twitch", "Facebook" }
	});

	/// <summary>
	/// Telemetry sink. Accepted and dropped.
	/// </summary>
	[HttpPost("/v1.0/SequenceStatistics/BatchAddToSequencesV2")]
	public IActionResult SeqStats() => Ok(new { });

	/// <summary>
	/// Telemetry sink. Accepted and dropped.
	/// </summary>
	[HttpPost("/v1.1/Counters/BatchIncrement")]
	public IActionResult Counters() => Ok(new { });
}
