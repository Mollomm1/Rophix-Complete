using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Roblox.Gateway.Localization;

/// <summary>
/// Turns english api text into the visitor's language (RBXLocale cookie).
/// Data: Localization/*.json, { "_locales": [..], "English text": ["texte", ..] }, "{0}" marks a variable part.
/// content.json scopes plain content fields (sort names, badge names) to paths so user content is never touched.
/// </summary>
public sealed class Translator
{
	// error/result text, translated in any json response
	private static readonly HashSet<string> MessageFields = new(StringComparer.Ordinal) { "message", "userFacingMessage", "errorMsg", "errorMessage" };

	private readonly Dictionary<string, Dictionary<string, string>> _exact = new();
	private readonly Dictionary<string, List<(Regex re, string text)>> _patterns = new();
	private readonly List<(Regex path, HashSet<string> fields)> _content = new();
	private static readonly JsonSerializerOptions Out = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

	public Translator(string dir)
	{
		if (!Directory.Exists(dir)) return;
		foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(x => x, StringComparer.Ordinal))
		{
			using var doc = JsonDocument.Parse(File.ReadAllText(file));
			var root = doc.RootElement;
			if (Path.GetFileName(file) == "content.json")
			{
				foreach (var r in root.GetProperty("rules").EnumerateArray())
					_content.Add((new Regex(r.GetProperty("path").GetString()!, RegexOptions.IgnoreCase | RegexOptions.Compiled),
						r.GetProperty("fields").EnumerateArray().Select(x => x.GetString()!).ToHashSet()));
				continue;
			}
			// { "_locale": "ru_ru", "English": "текст" } or { "_locales": [..], "English": [..] }
			var single = root.TryGetProperty("_locale", out var sl) ? sl.GetString() : null;
			var locales = single == null ? root.GetProperty("_locales").EnumerateArray().Select(x => x.GetString()!).ToArray() : Array.Empty<string>();
			foreach (var p in root.EnumerateObject())
			{
				if (p.Name == "_locales" || p.Name == "_locale") continue;
				if (single != null)
				{
					if (p.Value.ValueKind == JsonValueKind.String) Add(single, p.Name, p.Value.GetString()!);
					continue;
				}
				var i = 0;
				foreach (var v in p.Value.EnumerateArray())
				{
					var loc = locales[i++];
					if (v.ValueKind != JsonValueKind.String) continue; // null = no translation
					Add(loc, p.Name, v.GetString()!);
				}
			}
		}
	}

	private void Add(string loc, string english, string text)
	{
		if (!english.Contains("{0}"))
		{
			(_exact.TryGetValue(loc, out var d) ? d : _exact[loc] = new Dictionary<string, string>(StringComparer.Ordinal))[english] = text;
			return;
		}
		// "Price must be at least {0} Robux." -> ^Price must be at least (.+?) Robux\.$
		var re = "^" + Regex.Replace(Regex.Escape(english), @"\\\{(\d)}", "(?<v$1>.+?)") + "$";
		(_patterns.TryGetValue(loc, out var l) ? l : _patterns[loc] = new()).Add((new Regex(re, RegexOptions.Compiled), text));
	}

	public bool Has(string locale) => _exact.ContainsKey(locale) || _patterns.ContainsKey(locale);

	public string? Text(string locale, string english)
	{
		if (_exact.TryGetValue(locale, out var d) && d.TryGetValue(english, out var t)) return t;
		if (_patterns.TryGetValue(locale, out var list))
			foreach (var (re, text) in list)
			{
				var m = re.Match(english);
				if (m.Success) return Regex.Replace(text, @"\{(\d)}", x => m.Groups["v" + x.Groups[1].Value].Value);
			}
		return null;
	}

	/// <summary>Translated body, or null when nothing changed.</summary>
	public byte[]? Translate(string locale, string path, byte[] body)
	{
		JsonNode? node;
		try { node = JsonNode.Parse(body); } catch { return null; }
		if (node == null) return null;
		var content = _content.Where(x => x.path.IsMatch(path)).SelectMany(x => x.fields).ToHashSet();
		return Walk(node, locale, content) ? JsonSerializer.SerializeToUtf8Bytes(node, Out) : null;
	}

	private bool Walk(JsonNode node, string locale, HashSet<string> content)
	{
		var changed = false;
		switch (node)
		{
			case JsonObject o:
				foreach (var (key, value) in o.ToList())
				{
					if (value == null) continue;
					if (value is JsonValue v && v.TryGetValue<string>(out var s))
					{
						if (s.Length == 0 || !(MessageFields.Contains(key) || content.Contains(key))) continue;
						var t = Text(locale, s);
						if (t != null && t != s) { o[key] = t; changed = true; }
					}
					else changed |= Walk(value, locale, content);
				}
				break;
			case JsonArray a:
				foreach (var item in a)
					if (item != null) changed |= Walk(item, locale, content);
				break;
		}
		return changed;
	}
}
