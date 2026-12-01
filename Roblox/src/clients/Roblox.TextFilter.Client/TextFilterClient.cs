using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Roblox.ServiceDiscovery;
using System.Net.Http;
using System.Text.Json;

namespace Roblox.TextFilter.Client;

/// <summary>
/// Runs text people type on the site (chat, messages, names, descriptions...) through textfilter, the same filter game
/// servers use. Every call fails closed: null means the filter couldn't be reached and the text must not be saved.
/// </summary>
public class TextFilterClient
{
	/// <summary>Error for when the filter is down. Already translated by the gateway.</summary>
	public const string Unavailable = "The text filter service is unavailable.";

	/// <summary>Error for a name the filter would change.</summary>
	public const string NotAppropriate = "This name is not appropriate. Try another one.";

	// textfilter's context for site text (rcc's chat lines are 1 and 2)
	private const string SiteText = "3";

	private readonly IServiceResolver _resolver;
	private readonly IHttpClientFactory _http;
	private readonly ILogger<TextFilterClient> _log;

	public TextFilterClient(IServiceResolver resolver, IHttpClientFactory http, ILogger<TextFilterClient> log)
	{
		_resolver = resolver;
		_http = http;
		_log = log;
	}

	/// <summary>Both versions of the text: what under 13 and 13+ players see.</summary>
	public record Filtered(string Under13, string Over13);

	/// <summary>Filters text. chat: a chat line from this user, so it's checked with their last few lines too.</summary>
	public async Task<Filtered?> FilterAsync(string? text, long userId, bool chat = false)
	{
		text ??= "";
		if (text.Trim().Length == 0) return new Filtered(text, text);
		try
		{
			var svc = await _resolver.GetServiceAsync("textfilter");
			if (svc == null || !svc.Endpoints.Any()) return null;
			var ep = svc.PickEndpoint();
			using var client = _http.CreateClient();
			client.Timeout = TimeSpan.FromSeconds(10);
			using var form = new FormUrlEncodedContent(new Dictionary<string, string>
			{
				["text"] = text, ["userId"] = userId.ToString(), ["context"] = chat ? "1" : SiteText
			});
			using var res = await client.PostAsync("http://" + ep.Host + ":" + ep.Port + "/moderation/v2/filtertext", form);
			if (!res.IsSuccessStatusCode) return null;
			using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
			var data = doc.RootElement.GetProperty("data");
			return new Filtered(data.GetProperty("AgeUnder13").GetString() ?? "", data.GetProperty("Age13OrOver").GetString() ?? "");
		}
		catch (Exception e)
		{
			_log.LogWarning(e, "textfilter call failed");
			return null;
		}
	}

	/// <summary>
	/// Text everyone can see (descriptions, walls, statuses, titles): the under 13 version, the strictest.
	/// null = filter down, don't save.
	/// </summary>
	public async Task<string?> PublicAsync(string? text, long userId) => (await FilterAsync(text, userId))?.Under13;

	/// <summary>
	/// Names (usernames, display names, group and game names): true when the filter leaves them alone, false when it
	/// would hash something, null when the filter is down. Names are refused, not saved hashed.
	/// Held to the 13+ version: the strict one hides any 5 digit number and would refuse "bob12345". Phone length
	/// numbers, slurs inside the name and contact apps are refused either way.
	/// </summary>
	public async Task<bool?> NameOkAsync(string? name, long userId)
	{
		var f = await FilterAsync(name, userId);
		if (f == null) return null;
		return f.Over13 == (name ?? "");
	}

	/// <summary>503 in the roblox error shape, for when the filter is down.</summary>
	public static IActionResult Down() =>
		new ObjectResult(new { errors = new[] { new { code = 0, message = Unavailable } } }) { StatusCode = 503 };

	/// <summary>
	/// A name check as a response: null when the name is fine, a 400 (with this error code) when the filter would change
	/// it, a 503 when the filter is down.
	/// </summary>
	public async Task<IActionResult?> CheckNameAsync(string? name, long userId, int code = 0)
	{
		var ok = await NameOkAsync(name, userId);
		if (ok == null) return Down();
		return ok.Value ? null : new ObjectResult(new { errors = new[] { new { code, message = NotAppropriate } } }) { StatusCode = 400 };
	}
}
