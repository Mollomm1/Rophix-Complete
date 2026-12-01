namespace Roblox.Admin.Services;

/// <summary>
/// Panel-wide settings an admin with settings.edit may change. Stored in admin.Settings, read through IConfiguration.
/// </summary>
public static class AdminSettings
{
	public record Def(string Key, string Type, string Group, bool Secret = false, long Min = 0, long Max = 0);

	public static readonly Def[] All =
	{
		new("Importer:WaybackTimestamp", "string", "importer"),
		new("Importer:BundlePageTimestamp", "string", "importer"),
		new("Importer:MaxDepth", "int", "importer", Min: 0, Max: 10),
		new("Importer:CreatorId", "int", "importer", Min: 1, Max: long.MaxValue),
		new("Importer:RobloSecurity", "string", "importer", Secret: true),
		new("EmoteCalibration:Enabled", "bool", "rendering"),
	};

	public static Def? Find(string key) => All.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));

	public static bool IsSecret(string key) => Find(key)?.Secret == true;

	// null when the value is fine (empty string = back to appsettings)
	public static string? Validate(Def d, string value)
	{
		if (value == "") return null;
		switch (d.Type)
		{
			case "int":
				if (!long.TryParse(value, out var n) || n < d.Min || n > d.Max) return "Enter a number from " + d.Min + " to " + (d.Max == long.MaxValue ? "any" : d.Max) + ".";
				return null;
			case "bool":
				return value is "true" or "false" ? null : "Enter true or false.";
			default:
				if (d.Key.EndsWith("Timestamp") && !System.Text.RegularExpressions.Regex.IsMatch(value, @"^\d{4,14}$")) return "Enter a wayback timestamp (yyyy to yyyyMMddhhmmss).";
				return null;
		}
	}
}
