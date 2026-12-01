using System.Text.Json;

namespace Roblox.AssetDelivery.Services;

/// <summary>
/// Asset review states and the review settings (Data/moderation.json, written by the admin panel).
/// Pending content is only handed to rcc (accesskey header) so renders and game servers still load it;
/// rejected content is never served.
/// </summary>
public class AssetModeration
{
	public const int Approved = 0;
	public const int Pending = 1;
	public const int Rejected = 2;

	public class Settings
	{
		public bool ReviewUploads { get; set; }
		// images, t-shirts, audio, meshes, models, shirts, pants, decals
		public int[] ReviewTypes { get; set; } = { 1, 2, 3, 4, 10, 11, 12, 13 };
	}

	private static readonly JsonSerializerOptions Opts = new(JsonSerializerDefaults.Web) { WriteIndented = true };
	private readonly string _path;
	private readonly string _rccKey;
	private Settings? _cached;
	private DateTime _at;

	public AssetModeration(IHostEnvironment env, IConfiguration config)
	{
		_path = Path.Combine(env.ContentRootPath, "Data", "moderation.json");
		_rccKey = config["Rcc:AccessKey"] ?? "";
	}

	public Settings Current
	{
		get
		{
			try
			{
				if (!File.Exists(_path)) return _cached = new Settings();
				var at = File.GetLastWriteTimeUtc(_path);
				if (_cached != null && at == _at) return _cached;
				_cached = JsonSerializer.Deserialize<Settings>(File.ReadAllText(_path), Opts) ?? new Settings();
				_at = at;
				return _cached;
			}
			catch { return _cached ?? new Settings(); }
		}
	}

	public void Save(Settings s)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
		var tmp = _path + ".tmp";
		File.WriteAllText(tmp, JsonSerializer.Serialize(s, Opts));
		File.Move(tmp, _path, true);
		_cached = null;
	}

	// status a fresh local upload (or a new version of one) starts in
	public int StatusForUpload(int assetTypeId)
	{
		var s = Current;
		return s.ReviewUploads && s.ReviewTypes.Contains(assetTypeId) ? Pending : Approved;
	}

	// rcc sends the registry AccessKey on every http call
	public bool IsRcc(HttpRequest r)
	{
		if (string.IsNullOrEmpty(_rccKey)) return false;
		var got = r.Headers["accesskey"].ToString();
		return got.Length == _rccKey.Length &&
			System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
				System.Text.Encoding.UTF8.GetBytes(got), System.Text.Encoding.UTF8.GetBytes(_rccKey));
	}

	public bool CanServe(int status, HttpRequest r) => status == Approved || (status == Pending && IsRcc(r));

	public static string Message(int status) => status == Rejected ? "Asset is not approved." : "Asset is pending review.";
}
