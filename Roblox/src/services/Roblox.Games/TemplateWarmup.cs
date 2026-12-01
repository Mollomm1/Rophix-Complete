using Roblox.ServiceDiscovery;

namespace Roblox.Games;

/// <summary>
/// Once per start: puts every template place in assetdelivery at roblox's newest version by the end of 2020, replacing
/// a copy an on demand import stored at its end of 2021 version (studio opening a template asks assetdelivery directly),
/// then their icons and thumbnails, and drops the template's cached render. One at a time, unchanged places cost only
/// roblox's version lookups.
/// </summary>
public class TemplateWarmup : BackgroundService
{
	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly ILogger<TemplateWarmup> _log;
	private readonly string _key;

	public TemplateWarmup(IServiceResolver resolver, IHttpClientFactory http, IConfiguration config, ILogger<TemplateWarmup> log)
	{
		_resolver = resolver;
		_http = http;
		_log = log;
		_key = config["Internal:AccessKey"] ?? "";
	}

	private async Task<int> PostAsync(string service, string path, CancellationToken ct, object? body = null)
	{
		try
		{
			var svc = await _resolver.GetServiceAsync(service);
			if (svc == null || !svc.Endpoints.Any()) return 0;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromMinutes(5);
			using var req = new HttpRequestMessage(HttpMethod.Post, "http://" + ep.Host + ":" + ep.Port + path);
			req.Headers.Add("X-Internal-Key", _key);
			if (body != null) req.Content = System.Net.Http.Json.JsonContent.Create(body);
			using var res = await client.SendAsync(req, ct);
			return (int)res.StatusCode;
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
		catch { return 0; }
	}

	protected override async Task ExecuteAsync(CancellationToken ct)
	{
		await Task.Delay(TimeSpan.FromMinutes(1), ct); // admin and assetdelivery come up with the stack
		var cutoff = Uri.EscapeDataString(GameTemplates.PlaceCutoff.ToString("o"));
		foreach (var t in GameTemplates.All)
		{
			// through assetdelivery to the admin importer (games may not call admin). admin down at boot: a few tries, then the next start (or the first new game) does it
			var st = 0;
			for (var attempt = 0; attempt < 5 && st is 0 or 503; attempt++)
			{
				st = await PostAsync("assetdelivery", "/i1/assets/" + t.PlaceId + "/import?cutoff=" + cutoff + "&overwrite=true", ct);
				if (st is 0 or 503) await Task.Delay(TimeSpan.FromMinutes(2), ct);
			}
			_log.LogInformation("template {Name} ({Id}) by {Cutoff:yyyy-MM-dd}: {Status}", t.Name, t.PlaceId, GameTemplates.PlaceCutoff, st == 200 ? "ok" : st.ToString());
			// a render of an older copy (the end of 2021 one had a black sky: its skybox ids were past our local range) goes,
			// the next view draws the place as stored now. games' own icons are drawn from their copies, not this
			if (st == 200) await PostAsync("thumbnails", "/i1/cache/invalidate", ct, new { userId = 0, placeId = t.PlaceId });
			foreach (var img in t.ThumbnailImageIds.Append(t.IconImageId).Where(x => x > 0))
				await PostAsync("assetdelivery", "/i1/assets/" + img + "/import", ct);
		}
	}
}
