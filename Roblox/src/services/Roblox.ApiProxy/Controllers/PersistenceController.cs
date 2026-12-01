using Microsoft.AspNetCore.Mvc;
using Roblox.ServiceDiscovery;

namespace Roblox.ApiProxy.Controllers;

/// <summary>
/// gamepersistence.* (DataStoreService) and data.* (old Data Persistence) for game servers.
/// Checks the rcc access key, then hands the request as is to games, which owns the stores.
/// </summary>
[ApiController]
public class PersistenceController : ControllerBase
{
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly string _key;
	private readonly string _rccKey;
	private readonly Roblox.Authentication.Client.AuthClient _auth;

	public PersistenceController(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, Roblox.Authentication.Client.AuthClient auth)
	{
		_resolver = resolver;
		_http = http;
		_auth = auth;
		_key = config["Internal:AccessKey"] ?? "";
		_rccKey = config["Rcc:AccessKey"] ?? "";
	}

	private static IActionResult Refused() =>
		new ObjectResult(new { errors = new[] { new { code = 0, message = "Authorization has been denied for this request." } } }) { StatusCode = 403 };

	// game servers by access key. studio (play solo, command bar) comes with the user's session instead: only for a game
	// they can edit that has "Enable Studio Access to API Services" on
	private async Task<bool> AllowedAsync(long universeId = 0)
	{
		var got = Request.Headers["accesskey"].ToString();
		if (_rccKey.Length >= 32 && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
			System.Text.Encoding.UTF8.GetBytes(got), System.Text.Encoding.UTF8.GetBytes(_rccKey))) return true;
		try
		{
			var session = await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]);
			if (session == null) return false;
			long placeId = 0;
			foreach (var kv in Request.Query)
				if (string.Equals(kv.Key, "placeId", StringComparison.OrdinalIgnoreCase)) long.TryParse(kv.Value.ToString(), out placeId);
			if (placeId == 0) long.TryParse(Request.Headers["Roblox-Place-Id"].ToString(), out placeId);
			if (placeId == 0 && universeId == 0) return false;
			var svc = await _resolver.GetServiceAsync("games");
			if (svc == null || !svc.Endpoints.Any()) return false;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			using var req = new HttpRequestMessage(HttpMethod.Get, "http://" + ep.Host + ":" + ep.Port
				+ "/i1/studio-api-access?placeId=" + placeId + "&universeId=" + universeId + "&userId=" + session.UserId);
			req.Headers.Add("X-Internal-Key", _key);
			using var res = await client.SendAsync(req);
			if (!res.IsSuccessStatusCode) return false;
			using var doc = System.Text.Json.JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			return doc.RootElement.TryGetProperty("allowed", out var a) && a.ValueKind == System.Text.Json.JsonValueKind.True;
		}
		catch { return false; }
	}

	// same method, query, body and content type, under games' /i1
	private async Task<IActionResult> ForwardAsync(string path)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync("games");
			if (svc == null || !svc.Endpoints.Any()) return StatusCode(503, new { error = "Unavailable" });
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(30);
			using var req = new HttpRequestMessage(new HttpMethod(Request.Method), "http://" + ep.Host + ":" + ep.Port + path + Request.QueryString);
			req.Headers.Add("X-Internal-Key", _key);
			if (!HttpMethods.IsGet(Request.Method) && Request.HasFormContentType)
			{
				// mvc's form value provider already read the body during binding, send the parsed form on
				var form = await Request.ReadFormAsync();
				req.Content = new FormUrlEncodedContent(form.SelectMany(kv => kv.Value.Select(v => new KeyValuePair<string, string>(kv.Key, v ?? ""))));
			}
			else if (!HttpMethods.IsGet(Request.Method))
			{
				using var ms = new MemoryStream();
				await Request.Body.CopyToAsync(ms);
				req.Content = new ByteArrayContent(ms.ToArray());
				if (!string.IsNullOrEmpty(Request.ContentType))
					req.Content.Headers.TryAddWithoutValidation("Content-Type", Request.ContentType);
			}
			using var res = await client.SendAsync(req);
			var bytes = await res.Content.ReadAsByteArrayAsync();
			return new FileContentResult(bytes, res.Content.Headers.ContentType?.ToString() ?? "application/json") is var f && (int)res.StatusCode == 200
				? f : new ContentResult { StatusCode = (int)res.StatusCode, Content = System.Text.Encoding.UTF8.GetString(bytes), ContentType = res.Content.Headers.ContentType?.ToString() };
		}
		catch { return StatusCode(503, new { error = "Unavailable" }); }
	}

	/// <summary>
	/// DataStoreService legacy api: getV2, set, increment, remove, getSortedValues.
	/// </summary>
	[HttpPost("/persistence/{op}")]
	public async Task<IActionResult> Persistence(string op)
	{
		if (!await AllowedAsync()) return Refused();
		return op.ToLowerInvariant() switch
		{
			"getv2" => await ForwardAsync("/i1/persistence/getV2"),
			"set" => await ForwardAsync("/i1/persistence/set"),
			"increment" => await ForwardAsync("/i1/persistence/increment"),
			"remove" => await ForwardAsync("/i1/persistence/remove"),
			"getsortedvalues" => await ForwardAsync("/i1/persistence/getSortedValues"),
			_ => NotFound(new { error = "Unknown operation" })
		};
	}

	/// <summary>
	/// ListDataStoresAsync.
	/// </summary>
	[HttpGet("/v2/persistence/{universeId:long}/datastores")]
	public async Task<IActionResult> List(long universeId) =>
		await AllowedAsync(universeId) ? await ForwardAsync("/i1/v2/persistence/" + universeId + "/datastores") : Refused();

	/// <summary>
	/// Old Data Persistence: where to download a player's blob.
	/// </summary>
	[HttpGet("/Persistence/GetBlobUrl.ashx")]
	[RccOnly]
	public Task<IActionResult> BlobUrl() => ForwardAsync("/i1/Persistence/GetBlobUrl.ashx");

	/// <summary>
	/// The blob download itself, rcc fetches it like content (no access key), the url is signed instead.
	/// </summary>
	[HttpGet("/Persistence/GetBlob.ashx")]
	public Task<IActionResult> Blob() => ForwardAsync("/i1/Persistence/GetBlob.ashx");

	/// <summary>
	/// Old Data Persistence save.
	/// </summary>
	[HttpPost("/Persistence/SetBlob.ashx")]
	[RccOnly]
	public Task<IActionResult> SetBlob() => ForwardAsync("/i1/Persistence/SetBlob.ashx");
}
