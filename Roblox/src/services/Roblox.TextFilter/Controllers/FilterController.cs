using Microsoft.AspNetCore.Mvc;

namespace Roblox.TextFilter.Controllers;

/// <summary>
/// textfilter.roblox.com: game servers filter chat and TextService/FilterStringAsync text through this.
/// </summary>
[ApiController]
public class FilterController : ControllerBase
{
	private const int MaxLength = 4000;
	// rcc reads "AgeUnder13" / "Age13OrOver" case sensitively, no camelCase
	private static readonly System.Text.Json.JsonSerializerOptions Exact = new() { PropertyNamingPolicy = null };
	private readonly WordFilter _filter;

	public FilterController(WordFilter filter)
	{
		_filter = filter;
	}

	public class FilterForm
	{
		public string? text { get; set; }
		public long? userId { get; set; }
		// rcc sends roblox's TextFilterContext: 1 PublicChat, 2 PrivateChat (FilterStringAsync's default, most game chat).
		// Our own services send 3 for names, descriptions and the rest, which aren't chat lines
		public int? context { get; set; }
		public string? userLocale { get; set; }
		public string? gameInstanceID { get; set; }
	}

	/// <summary>
	/// Filters text both ways: what under 13 players see and what everyone else sees.
	/// </summary>
	/// <param name="f">the text</param>
	/// <param name="explain">admin test only: also return risk scores and reasons. RCC never sends it.</param>
	[HttpPost("/moderation/v2/filtertext")]
	public IActionResult FilterV2([FromForm] FilterForm f, [FromQuery] bool explain = false)
	{
		var text = Clip(f.text);
		if (!explain)
		{
			var (u, o) = Filter(f, text);
			return new JsonResult(new { success = true, data = new { AgeUnder13 = u, Age13OrOver = o } }, Exact);
		}
		var kid = _filter.Explain(text, true);
		var adult = _filter.Explain(text, false);
		return new JsonResult(new
		{
			success = true,
			data = new { AgeUnder13 = kid.Text, Age13OrOver = adult.Text },
			risk = new
			{
				AgeUnder13 = new { score = kid.Score, threshold = kid.Threshold, wholeMessage = kid.Whole, reasons = kid.Reasons },
				Age13OrOver = new { score = adult.Score, threshold = adult.Threshold, wholeMessage = adult.Whole, reasons = adult.Reasons }
			}
		}, Exact);
	}

	/// <summary>
	/// Older white/black list form of the same thing.
	/// </summary>
	[HttpPost("/moderation/filtertext")]
	public IActionResult FilterV1([FromForm] FilterForm f)
	{
		var text = Clip(f.text);
		var (u, o) = Filter(f, text);
		return new JsonResult(new { success = true, data = new { white = u, black = o } }, Exact);
	}

	public const int SiteText = 3;

	// chat lines (rcc's context 1 or 2) are checked against the player's last few lines: split phone numbers,
	// "nig" / "ga", "dis" / "cord", a run of risky messages. Our own services' text (context 3) is filtered alone
	private (string under13, string over13) Filter(FilterForm f, string text)
	{
		if ((f.context ?? 1) != SiteText && f.userId is > 0)
		{
			var (kid, adult) = _filter.Chat(text, f.userId.Value);
			return (kid.Text, adult.Text);
		}
		return (_filter.Under13(text), _filter.Over13(text));
	}

	private static string Clip(string? text) => (text ?? "").Length > MaxLength ? text![..MaxLength] : text ?? "";
}
