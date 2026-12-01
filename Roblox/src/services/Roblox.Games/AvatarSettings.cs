using System.Globalization;
using System.Text.Json;

namespace Roblox.Games;

// game settings > avatar: scale ranges and body part overrides, stored as json on the universe
// (empty = defaults). Same shapes for studio's configuration and the game server's game-start-info.
public static class AvatarSettings
{
	// avatar-rules limits
	private static readonly Dictionary<string, (double min, double max)> Limits = new()
	{
		["height"] = (0.9, 1.05), ["width"] = (0.7, 1.0), ["head"] = (0.95, 1.0), ["proportion"] = (0.0, 1.0), ["bodyType"] = (0.0, 1.0)
	};
	// face, head, torso, arms, legs, shirt, pants, t-shirt
	public static readonly int[] OverrideTypes = { 18, 17, 27, 29, 28, 30, 31, 11, 12, 2 };

	public class Scales
	{
		public Dictionary<string, double> Min { get; set; } = Limits.ToDictionary(x => x.Key, x => x.Value.min);
		public Dictionary<string, double> Max { get; set; } = Limits.ToDictionary(x => x.Key, x => x.Value.max);
	}

	public record Override(long assetID, int assetTypeID, bool isPlayerChoice);

	public static Scales ReadScales(string json)
	{
		var s = new Scales();
		if (string.IsNullOrEmpty(json)) return s;
		try
		{
			var saved = JsonSerializer.Deserialize<Scales>(json);
			if (saved != null)
				foreach (var k in Limits.Keys)
				{
					if (saved.Min.TryGetValue(k, out var a)) s.Min[k] = a;
					if (saved.Max.TryGetValue(k, out var b)) s.Max[k] = b;
				}
		}
		catch { }
		return s;
	}

	public static List<Override> ReadOverrides(string json)
	{
		var saved = new List<Override>();
		if (!string.IsNullOrEmpty(json)) try { saved = JsonSerializer.Deserialize<List<Override>>(json) ?? saved; } catch { }
		return OverrideTypes.Select(t => saved.FirstOrDefault(o => o.assetTypeID == t) ?? new Override(0, t, true)).ToList();
	}

	public static object MinScales(Scales s) => Out(s.Min);
	public static object MaxScales(Scales s) => Out(s.Max);
	private static object Out(Dictionary<string, double> d) => new { height = d["height"], width = d["width"], head = d["head"], depth = 0.0, proportion = d["proportion"], bodyType = d["bodyType"] };

	// studio sends partial objects with the numbers as strings ({ height = "0.95" })
	private static string? Merge(Dictionary<string, double> into, JsonElement e)
	{
		if (e.ValueKind != JsonValueKind.Object) return "Invalid avatar scales.";
		foreach (var p in e.EnumerateObject())
		{
			if (!Limits.TryGetValue(p.Name, out var lim)) continue; // depth etc
			double v;
			if (p.Value.ValueKind == JsonValueKind.Number) v = p.Value.GetDouble();
			else if (p.Value.ValueKind != JsonValueKind.String || !double.TryParse(p.Value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return "Invalid value for " + p.Name + ".";
			v = Math.Round(v, 2);
			if (v < lim.min || v > lim.max) return "Invalid value, must be in range [" + lim.min.ToString("0.00", CultureInfo.InvariantCulture) + " - " + lim.max.ToString("0.00", CultureInfo.InvariantCulture) + "]";
			into[p.Name] = v;
		}
		return null;
	}

	// returns the new json or an error message
	public static (string? json, string? error) UpdateScales(string current, JsonElement? min, JsonElement? max)
	{
		var s = ReadScales(current);
		if (min is { } a && Merge(s.Min, a) is { } e1) return (null, e1);
		if (max is { } b && Merge(s.Max, b) is { } e2) return (null, e2);
		foreach (var k in Limits.Keys) if (s.Min[k] > s.Max[k]) return (null, "The minimum " + k + " can't be above the maximum.");
		return (JsonSerializer.Serialize(s), null);
	}

	public static (string? json, string? error) UpdateOverrides(string current, JsonElement list)
	{
		if (list.ValueKind != JsonValueKind.Array) return (null, "Invalid asset overrides.");
		var map = ReadOverrides(current).ToDictionary(o => o.assetTypeID);
		foreach (var o in list.EnumerateArray())
		{
			int type = o.TryGetProperty("assetTypeID", out var t) && t.ValueKind == JsonValueKind.Number ? t.GetInt32() : 0;
			if (!map.ContainsKey(type)) return (null, "Invalid asset type " + type + ".");
			long id = o.TryGetProperty("assetID", out var i) && i.ValueKind == JsonValueKind.Number ? i.GetInt64() : 0;
			var choice = !o.TryGetProperty("isPlayerChoice", out var c) || c.ValueKind != JsonValueKind.False;
			map[type] = new Override(choice ? 0 : Math.Max(id, 0), type, choice || id <= 0);
		}
		return (JsonSerializer.Serialize(map.Values.ToList()), null);
	}
}
