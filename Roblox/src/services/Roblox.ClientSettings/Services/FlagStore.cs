using System.Text.Json;

namespace Roblox.ClientSettings.Services;

public class FlagStore
{

	private readonly string _dir;
	private readonly Dictionary<string, (DateTime at, string text)> _cache = new(StringComparer.OrdinalIgnoreCase);

	// binary type to fflag blob
	private static readonly Dictionary<string, string> Blobs = new(StringComparer.OrdinalIgnoreCase)
	{
		{ "WindowsPlayer", "PCDesktopClient.json" },
		{ "WindowsStudio", "StudioApp.json" },
		{ "WindowsStudio64", "StudioApp.json" },
		{ "MacPlayer", "MacDesktopClient.json" },
		{ "MacStudio", "StudioApp.json" },
		{ "Studio", "StudioApp.json" },
		{ "AndroidApp", "AndroidApp.json" },
		{ "iOSApp", "iOSApp.json" },
		{ "XboxClient", "XboxClient.json" },
	};

	// bootstrapper application name to fflag blob
	private static readonly Dictionary<string, string> Apps = new(StringComparer.OrdinalIgnoreCase)
	{
		{ "PCDesktopClient", "PCDesktopClient.json" },
		{ "MacDesktopClient", "MacDesktopClient.json" },
		{ "MacClientBootstrapper", "MacClientBootstrapper.json" }, // 2021 mac launcher (Rophix.app), a 404 aborts it
		{ "MacStudioBootstrapper", "MacStudioBootstrapper.json" }, // 2021 mac studio launcher (RophixStudio.app)
		{ "MacStudioApp", "StudioApp.json" }, // 2021 mac studio, same set as windows studio (one StudioApp back then)
		{ "PCStudio", "StudioApp.json" },
		{ "PCStudioApp", "StudioApp.json" }, // 2021 studio asks for this one
		{ "MacStudio", "StudioApp.json" },
		{ "AndroidApp", "AndroidApp.json" },
		{ "iOSApp", "iOSApp.json" },
		{ "XboxClient", "XboxClient.json" },
		{ "RCCService", "RCCService.json" }, // own rcc set (2021e game servers)
		{ "RCCServicee", "RCCService.json" },
		{ "Site", "SiteFlags.json" }, // site-wide switches, gateway + frontend read these (admin panel Site flags)
	};

	public FlagStore(IHostEnvironment env)
	{
		_dir = Path.Combine(env.ContentRootPath, "Data", "flags");
	}

	// cached until the file changes on disk, edits apply without a restart
	private string? Read(string file)
	{
		var path = Path.Combine(_dir, file);
		if (!File.Exists(path)) return null;
		var at = File.GetLastWriteTimeUtc(path);
		lock (_cache)
		{
			if (_cache.TryGetValue(file, out var hit) && hit.at == at) return hit.text;
			var text = File.ReadAllText(path);
			_cache[file] = (at, text);
			return text;
		}
	}

	public bool Known(string binaryType) => Blobs.ContainsKey(binaryType);

	public string? AppBlob(string applicationName)
	{
		if (!Apps.TryGetValue(applicationName, out var file)) return null;
		return Read(file);
	}

	public string? Blob(string binaryType)
	{
		if (!Blobs.TryGetValue(binaryType, out var file)) return null;
		return Read(file);
	}

	public enum SaveResult { Ok, UnknownFile, BadJson }

	// every file something reads, with who reads it
	public List<object> Files()
	{
		var files = Blobs.Values.Concat(Apps.Values).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
		return files.Select(f =>
		{
			var path = Path.Combine(_dir, f);
			int count = 0;
			try { using var d = JsonDocument.Parse(Read(f) ?? "{}"); count = d.RootElement.ValueKind == JsonValueKind.Object ? d.RootElement.EnumerateObject().Count() : 0; } catch { }
			return (object)new
			{
				file = f,
				binaryTypes = Blobs.Where(kv => string.Equals(kv.Value, f, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToArray(),
				applications = Apps.Where(kv => string.Equals(kv.Value, f, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToArray(),
				exists = File.Exists(path),
				size = File.Exists(path) ? new FileInfo(path).Length : 0,
				updated = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : (DateTime?)null,
				count
			};
		}).ToList();
	}

	private bool KnownFile(string file) =>
		Blobs.Values.Concat(Apps.Values).Any(f => string.Equals(f, file, StringComparison.OrdinalIgnoreCase));

	public string? ReadFile(string file) => KnownFile(file) ? Read(file) ?? "{}" : null;

	public SaveResult SaveFile(string file, string json)
	{
		if (!KnownFile(file)) return SaveResult.UnknownFile;
		try
		{
			using var doc = JsonDocument.Parse(json);
			if (doc.RootElement.ValueKind != JsonValueKind.Object) return SaveResult.BadJson;
		}
		catch { return SaveResult.BadJson; }
		var path = Path.Combine(_dir, file);
		if (File.Exists(path)) File.Copy(path, path + ".prev", true);
		File.WriteAllText(path + ".tmp", json);
		File.Move(path + ".tmp", path, true);
		lock (_cache) _cache.Remove(file);
		return SaveResult.Ok;
	}

	public bool Save(string binaryType, string json)
	{
		if (!Blobs.TryGetValue(binaryType, out var file)) return false;
		try
		{
			using var doc = JsonDocument.Parse(json); // must be valid json
		}
		catch { return false; }
		File.WriteAllText(Path.Combine(_dir, file), json);
		_cache[file] = (File.GetLastWriteTimeUtc(Path.Combine(_dir, file)), json);
		return true;
	}
}
