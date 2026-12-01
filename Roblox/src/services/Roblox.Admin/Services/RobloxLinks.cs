using System.Text.RegularExpressions;

namespace Roblox.Admin.Services;

/// <summary>
/// Reads what an admin pastes into the importer: roblox ids and links, one or many, separated by spaces, commas or lines.
/// Ids are taken from where a link keeps them, never from a link's title, so numbers in names don't become items and
/// short ids (bundles start at 1) count like any other.
///   assets:  48474313, rbxassetid://123, roblox.com/catalog/123/Name, /library/123, /asset/?id=123, /item.aspx?id=123,
///            create.roblox.com/store/asset/123, /marketplace/asset/123, /dashboard/creations/store/123/configure, /models/123
///   bundles: roblox.com/bundles/75/Name, /bundle/75, /catalog/bundles/75, ?bundleId=75, "bundle 75", "bundle:75", b75
/// </summary>
public static class RobloxLinks
{
	public sealed class Result
	{
		public List<long> Assets { get; } = new();
		public List<long> Bundles { get; } = new();
		public List<string> Unreadable { get; } = new(); // links that name no item we can import
	}

	private static readonly HashSet<string> BundleWords = new(StringComparer.OrdinalIgnoreCase) { "bundles", "bundle" };
	private static readonly HashSet<string> AssetWords = new(StringComparer.OrdinalIgnoreCase)
	{
		"catalog", "library", "asset", "assets", "item", "items", "store", "marketplace", "models", "model", "decals", "decal",
		"audio", "plugins", "plugin", "meshes", "mesh", "images", "image", "videos", "video", "animations", "animation", "fonts"
	};
	private static readonly Regex Spaced = new(@"\bbundle\s*[:#]?\s+(\d+)\b|\bbundle\s*[:#]\s*(\d+)\b", RegexOptions.IgnoreCase);
	private static readonly Regex BundleShort = new(@"^(?:b|bundle)[:#]?(\d+)$", RegexOptions.IgnoreCase);
	private static readonly Regex Number = new(@"^#?(\d{1,19})$");
	private static readonly Regex RbxAssetId = new(@"^rbxassetid://(\d{1,19})", RegexOptions.IgnoreCase);

	public static Result Parse(string? text)
	{
		var r = new Result();
		// "bundle 75" / "bundle: 75" are one token
		var t = Spaced.Replace(text ?? "", m => " b" + (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) + " ");
		foreach (var raw in Regex.Split(t, @"[\s,;]+"))
		{
			var tok = raw.Trim().Trim('<', '>', '(', ')', '[', ']', '"', '\'');
			if (tok.Length == 0) continue;
			Match m;
			if ((m = Number.Match(tok)).Success) { Add(r.Assets, m.Groups[1].Value); continue; }
			if ((m = BundleShort.Match(tok)).Success) { Add(r.Bundles, m.Groups[1].Value); continue; }
			if ((m = RbxAssetId.Match(tok)).Success) { Add(r.Assets, m.Groups[1].Value); continue; }
			if (tok.Contains('/') || tok.Contains('?'))
			{
				if (!FromLink(tok, r)) r.Unreadable.Add(tok);
			}
			// anything else is words around the ids (a pasted title), not an item
		}
		Dedupe(r.Assets);
		Dedupe(r.Bundles);
		return r;
	}

	// a link: the id after a bundles/catalog/... path segment, else an id= / assetId= / bundleId= query value
	private static bool FromLink(string link, Result r)
	{
		var s = link;
		if (!s.Contains("://")) s = "https://" + s.TrimStart('/');
		if (!Uri.TryCreate(s, UriKind.Absolute, out var u)) return false;
		var segs = u.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
		for (int i = 0; i < segs.Length - 1; i++)
		{
			if (!IsId(segs[i + 1])) continue;
			if (BundleWords.Contains(segs[i])) { Add(r.Bundles, segs[i + 1]); return true; }
			if (AssetWords.Contains(segs[i])) { Add(r.Assets, segs[i + 1]); return true; }
		}
		foreach (var part in u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			var kv = part.Split('=', 2);
			if (kv.Length != 2 || !IsId(kv[1])) continue;
			var k = kv[0].ToLowerInvariant();
			if (k is "bundleid") { Add(r.Bundles, kv[1]); return true; }
			if (k is "id" or "assetid") { Add(r.Assets, kv[1]); return true; }
		}
		return false;
	}

	private static bool IsId(string s) => s.Length is > 0 and <= 19 && s.All(char.IsAsciiDigit);

	private static void Add(List<long> to, string digits)
	{
		if (long.TryParse(digits, out var id) && id > 0) to.Add(id);
	}

	private static void Dedupe(List<long> l)
	{
		var seen = new HashSet<long>();
		l.RemoveAll(x => !seen.Add(x));
	}
}
