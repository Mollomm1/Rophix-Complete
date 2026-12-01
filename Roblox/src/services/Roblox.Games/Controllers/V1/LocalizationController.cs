using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Roblox.Authentication.Client;
using Roblox.Games.Database;

namespace Roblox.Games.Controllers;

/// <summary>
/// Game localization (gameinternationalization.*, localizationtables.*, translationroles.*): what studio's game
/// settings Localization page and the Localization Tools plugin edit, and the cloud table game servers load.
/// </summary>
[ApiController]
public class LocalizationController : ControllerBase
{
	private const int PageSize = 500;
	private const int MaxEntries = 20000;
	private readonly AppDbContext _db;
	private readonly AuthClient _auth;
	private readonly GameAccess _access;
	private readonly ILogger<LocalizationController> _log;

	public LocalizationController(AppDbContext db, AuthClient auth, GameAccess access, ILogger<LocalizationController> log)
	{
		_db = db;
		_auth = auth;
		_access = access;
		_log = log;
	}

	// the locale service's language list (2021 roblox languages)
	private static readonly Dictionary<string, (string name, string native)> Languages = new(StringComparer.OrdinalIgnoreCase)
	{
		["en"] = ("English", "English"), ["es"] = ("Spanish", "Español"), ["fr"] = ("French", "Français"), ["de"] = ("German", "Deutsch"),
		["pt"] = ("Portuguese", "Português (Brasil)"), ["it"] = ("Italian", "Italiano"), ["ko"] = ("Korean", "한국어"), ["ja"] = ("Japanese", "日本語"),
		["zh-hans"] = ("Chinese (Simplified)", "简体中文"), ["zh-hant"] = ("Chinese (Traditional)", "繁體中文"), ["ru"] = ("Russian", "Русский"),
		["tr"] = ("Turkish", "Türkçe"), ["id"] = ("Indonesian", "Bahasa Indonesia"), ["pl"] = ("Polish", "Polski"), ["th"] = ("Thai", "ภาษาไทย"),
		["vi"] = ("Vietnamese", "Tiếng Việt"), ["ar"] = ("Arabic", "العربية")
	};

	private static object Language(string code) => Languages.TryGetValue(code, out var l)
		? new { languageCodeType = "Language", languageCode = code, name = l.name, nativeName = l.native, displayName = l.name }
		: new { languageCodeType = "Language", languageCode = code, name = code, nativeName = code, displayName = code };

	private static IActionResult Err(int status, int code, string message) => new ObjectResult(new { errors = new[] { new { code, message } } }) { StatusCode = status };

	private async Task<(Database.Models.Universe? u, IActionResult? err)> ManagedAsync(long universeId)
	{
		var me = (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;
		if (me == null) return (null, Err(401, 0, "Authorization has been denied for this request."));
		var u = await _db.Universes.FirstOrDefaultAsync(x => x.Id == universeId);
		if (u == null) return (null, Err(404, 1, "The game does not exist."));
		if (!await _access.CanManageAsync(me.Value, u)) return (null, Err(403, 2, "You do not have permission to manage this game's localization."));
		return (u, null);
	}

	private static List<string> Supported(Database.Models.Universe u) => u.SupportedLanguages.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();

	private static object Settings(Database.Models.Universe u) => new
	{
		isAutolocalizationEnabled = u.AutoTextCapture, shouldUseLocalizationTable = u.UseTranslatedContent,
		autoLocalizationTableId = u.LocalizationTableId?.ToString(), assetId = u.LocalizationAssetId > 0 ? u.LocalizationAssetId : (long?)null
	};

	private static string Hash(string key, string context, string source) =>
		Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key + "\0" + context + "\0" + source))).ToLowerInvariant();

	// ---- languages ----

	[HttpGet("/v1/source-language/games/{gameId:long}")]
	public async Task<IActionResult> SourceLanguage(long gameId)
	{
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == gameId);
		return Ok(Language(u?.SourceLanguage ?? "en"));
	}

	[HttpPatch("/v1/source-language/games/{gameId:long}")]
	public async Task<IActionResult> SetSourceLanguage(long gameId, [FromQuery] string? languageCode)
	{
		var (u, err) = await ManagedAsync(gameId);
		if (err != null) return err;
		if (string.IsNullOrEmpty(languageCode) || !Languages.ContainsKey(languageCode)) return Err(400, 3, "Invalid language code.");
		u!.SourceLanguage = languageCode.ToLowerInvariant();
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Languages the game is translated into, source language first.
	/// </summary>
	[HttpGet("/v1/supported-languages/games/{gameId:long}")]
	public async Task<IActionResult> SupportedLanguages(long gameId)
	{
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == gameId);
		if (u == null) return Err(404, 1, "The game does not exist.");
		var list = new[] { u.SourceLanguage }.Concat(Supported(u)).Distinct(StringComparer.OrdinalIgnoreCase);
		return Ok(new { data = list.Select(Language) });
	}

	public class LanguagePatch { public string? languageCodeType { get; set; } public string? languageCode { get; set; } public bool delete { get; set; } }

	[HttpPatch("/v1/supported-languages/games/{gameId:long}")]
	public async Task<IActionResult> SetSupportedLanguages(long gameId, [FromBody] List<LanguagePatch> body)
	{
		var (u, err) = await ManagedAsync(gameId);
		if (err != null) return err;
		var set = Supported(u!).ToHashSet(StringComparer.OrdinalIgnoreCase);
		foreach (var p in body ?? new())
		{
			var code = (p.languageCode ?? "").ToLowerInvariant();
			if (!Languages.ContainsKey(code)) return Err(400, 3, "Invalid language code " + code + ".");
			if (p.delete) set.Remove(code); else set.Add(code);
		}
		set.Remove(u!.SourceLanguage);
		u.SupportedLanguages = string.Join(",", set.OrderBy(x => x));
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	/// <summary>
	/// Game name/description per language (clients show the localized one). Only the source language exists here.
	/// </summary>
	[HttpGet("/v1/name-description/games/{gameId:long}")]
	public async Task<IActionResult> NameDescription(long gameId)
	{
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == gameId);
		if (u == null) return Err(404, 1, "The game does not exist.");
		return Ok(new { data = new[] { new { name = u.Name, description = u.Description, languageCode = u.SourceLanguage } } });
	}

	// automatic (machine) translation was a roblox service, there is none here
	[HttpGet("/v1/supported-languages/games/{gameId:long}/automatic-translation-status")]
	public IActionResult TranslationStatus(long gameId) => Ok(new { data = Array.Empty<object>() });

	[HttpPatch("/v1/supported-languages/games/{gameId:long}/languages/{languageCode}/automatic-translation-status")]
	public IActionResult SetTranslationStatus(long gameId, string languageCode) => Ok(new { });

	[HttpGet("/v1/automatic-translation/games/{gameId:long}/feature-status")]
	public IActionResult AutoTranslationFeature(long gameId) => Ok(new { gameId, isAutomaticTranslationAllowed = false, isAutomaticTranslationSwitchesUIEnabled = false });

	[HttpGet("/v1/automatic-translation/languages/{languageCode}/target-languages")]
	public IActionResult TargetLanguages(string languageCode) => Ok(new { sourceLanguage = languageCode, targetLanguages = Array.Empty<object>() });

	// ---- auto localization settings ----

	/// <summary>
	/// Settings game servers read on start (no auth, like the rest of what rcc fetches).
	/// </summary>
	[HttpGet("/v1/autolocalization/games/{gameId:long}")]
	[HttpGet("/v1/auto-localization-table/games/{gameId:long}")]
	public async Task<IActionResult> GetSettings(long gameId)
	{
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == gameId);
		if (u == null) return Err(404, 1, "The game does not exist.");
		return Ok(Settings(u));
	}

	/// <summary>
	/// Gets or makes the game's cloud table (studio game settings / localization tools).
	/// </summary>
	[HttpPost("/v1/autolocalization/games/{gameId:long}/autolocalizationtable")]
	[HttpPost("/v1/auto-localization-table/games/{gameId:long}/autolocalizationtable")]
	public async Task<IActionResult> GetOrCreateTable(long gameId)
	{
		var (u, err) = await ManagedAsync(gameId);
		if (err != null) return err;
		if (u!.LocalizationTableId == null)
		{
			u.LocalizationTableId = Guid.NewGuid();
			await _db.SaveChangesAsync();
		}
		return Ok(Settings(u));
	}

	public class SettingsBody { public bool? isAutolocalizationEnabled { get; set; } public bool? shouldUseLocalizationTable { get; set; } }

	[HttpPatch("/v1/autolocalization/games/{gameId:long}/settings")]
	public async Task<IActionResult> SetSettings(long gameId, [FromBody] SettingsBody b)
	{
		var (u, err) = await ManagedAsync(gameId);
		if (err != null) return err;
		if (b.isAutolocalizationEnabled != null) u!.AutoTextCapture = b.isAutolocalizationEnabled.Value;
		if (b.shouldUseLocalizationTable != null) u!.UseTranslatedContent = b.shouldUseLocalizationTable.Value;
		await _db.SaveChangesAsync();
		return Ok(new { });
	}

	// ---- cloud table ----

	private async Task<(Database.Models.Universe? u, IActionResult? err)> TableAsync(string tableId, long gameId)
	{
		var (u, err) = await ManagedAsync(gameId);
		if (err != null) return (null, err);
		if (!Guid.TryParse(tableId, out var id) || u!.LocalizationTableId != id) return (null, Err(404, 4, "The localization table does not exist."));
		return (u, null);
	}

	[HttpGet("/v1/localization-table/tables/{tableId}")]
	public async Task<IActionResult> GetTable(string tableId, [FromQuery] long gameId)
	{
		var (u, err) = await TableAsync(tableId, gameId);
		if (err != null) return err;
		return Ok(new { id = tableId, name = u!.Name, ownerType = "Universe", ownerId = u.Id, assetId = u.LocalizationAssetId > 0 ? u.LocalizationAssetId : (long?)null });
	}

	private static object WebEntry(Database.Models.LocalizationEntry e)
	{
		var t = new Dictionary<string, string>();
		try { t = JsonSerializer.Deserialize<Dictionary<string, string>>(e.Translations) ?? t; } catch { }
		return new
		{
			identifier = new { key = e.Key, context = e.Context, source = e.Source },
			metadata = new { example = e.Example, gameLocations = (object?)null },
			translations = t.Select(x => new { locale = x.Key, translationText = x.Value })
		};
	}

	[HttpGet("/v1/localization-table/tables/{tableId}/entries")]
	public async Task<IActionResult> Entries(string tableId, [FromQuery] long gameId, [FromQuery] string? cursor)
	{
		var (u, err) = await TableAsync(tableId, gameId);
		if (err != null) return err;
		var after = long.TryParse(cursor, out var c) ? c : 0;
		var rows = await _db.LocalizationEntries.AsNoTracking().Where(e => e.UniverseId == u!.Id && e.Id > after).OrderBy(e => e.Id).Take(PageSize + 1).ToListAsync();
		return Ok(new
		{
			previousPageCursor = (string?)null,
			nextPageCursor = rows.Count > PageSize ? rows[PageSize - 1].Id.ToString() : null,
			data = rows.Take(PageSize).Select(WebEntry)
		});
	}

	/// <summary>
	/// Applies a localization tools upload: rows added/changed/deleted, translations set or deleted per language.
	/// Bad rows come back in failedEntriesAndTranslations (38 invalid identifier, 43 invalid translation).
	/// </summary>
	[HttpPatch("/v1/localization-table/tables/{tableId}")]
	public async Task<IActionResult> Patch(string tableId, [FromQuery] long gameId, [FromBody] JsonElement body)
	{
		var (u, err) = await TableAsync(tableId, gameId);
		if (err != null) return err;
		if (!body.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array) return Err(400, 5, "No entries.");
		string S(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

		var failed = new List<object>();
		var count = await _db.LocalizationEntries.CountAsync(e => e.UniverseId == u!.Id);
		var now = DateTime.UtcNow;
		foreach (var entry in entries.EnumerateArray())
		{
			var id = entry.TryGetProperty("identifier", out var i) ? i : default;
			string key = S(id, "key"), context = S(id, "context"), source = S(id, "source");
			if ((key.Length == 0 && source.Length == 0) || key.Length > 1000 || source.Length > 4000 || context.Length > 1000)
			{
				failed.Add(new { identifier = new { key, context, source }, error = new { errorCode = 38, errorMessage = "Invalid entry identifier." } });
				continue;
			}
			var hash = Hash(key, context, source);
			var row = await _db.LocalizationEntries.FirstOrDefaultAsync(e => e.UniverseId == u!.Id && e.Hash == hash);
			if (entry.TryGetProperty("delete", out var del) && del.ValueKind == JsonValueKind.True)
			{
				if (row != null) { _db.LocalizationEntries.Remove(row); count--; }
				continue;
			}
			if (row == null)
			{
				if (count >= MaxEntries) { failed.Add(new { identifier = new { key, context, source }, error = new { errorCode = 39, errorMessage = "The table is full." } }); continue; }
				_db.LocalizationEntries.Add(row = new Database.Models.LocalizationEntry { UniverseId = u!.Id, Hash = hash, Key = key, Context = context, Source = source });
				count++;
			}
			if (entry.TryGetProperty("metadata", out var meta) && meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("example", out var ex) && ex.ValueKind == JsonValueKind.String)
				row.Example = ex.GetString() ?? "";
			var map = new Dictionary<string, string>();
			try { map = JsonSerializer.Deserialize<Dictionary<string, string>>(row.Translations) ?? map; } catch { }
			if (entry.TryGetProperty("translations", out var tr) && tr.ValueKind == JsonValueKind.Array)
				foreach (var t in tr.EnumerateArray())
				{
					var locale = S(t, "locale").ToLowerInvariant().Replace('_', '-');
					var text = S(t, "translationText");
					if (t.TryGetProperty("delete", out var td) && td.ValueKind == JsonValueKind.True) { map.Remove(locale); continue; }
					if (locale.Length == 0 || locale.Length > 20 || text.Length > 4000)
					{
						failed.Add(new { identifier = new { key, context, source }, translations = new[] { new { locale, translationText = text } }, error = new { errorCode = 43, errorMessage = "Invalid translation." } });
						continue;
					}
					map[locale] = text;
				}
			row.Translations = JsonSerializer.Serialize(map);
			row.Updated = now;
		}
		await _db.SaveChangesAsync();
		return Ok(new { failedEntriesAndTranslations = failed });
	}

	/// <summary>
	/// Builds the table game servers load: LocalizationTable json (key/context/source/examples/values) stored as an
	/// unlisted asset, its id goes out in the autolocalization settings.
	/// </summary>
	[HttpPost("/v1/localizationtable/games/{gameId:long}/assets-generation-request")]
	[HttpPost("/v1/auto-localization-table/games/{gameId:long}/assets-generation-request")]
	public async Task<IActionResult> GenerateAsset(long gameId)
	{
		var (u, err) = await ManagedAsync(gameId);
		if (err != null) return err;
		var rows = await _db.LocalizationEntries.AsNoTracking().Where(e => e.UniverseId == u!.Id).OrderBy(e => e.Id).ToListAsync();
		var json = JsonSerializer.Serialize(rows.Select(e =>
		{
			var values = new Dictionary<string, string>();
			try { values = JsonSerializer.Deserialize<Dictionary<string, string>>(e.Translations) ?? values; } catch { }
			return new { key = e.Key, context = e.Context, examples = e.Example, source = e.Source, values };
		}), new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
		var (st, doc) = await _access.CallAsync("assetdelivery", HttpMethod.Post, "/i1/assets", new
		{
			assetId = u!.LocalizationAssetId > 0 ? u.LocalizationAssetId : (long?)null, name = u.Name + " Localization", assetTypeId = 10,
			creatorId = u.CreatorId, creatorType = u.CreatorType == "Group" ? 2 : 1,
			contentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(json)), isUnlisted = true, local = true
		});
		using var _d = doc;
		if (st != 200 || doc == null || !doc.RootElement.TryGetProperty("assetId", out var aid)) return Err(503, 0, "Couldn't generate the localization asset.");
		u.LocalizationAssetId = aid.GetInt64();
		await _db.SaveChangesAsync();
		_log.LogInformation("localization asset {Asset} for game {Game}, {Rows} entries", u.LocalizationAssetId, u.Id, rows.Count);
		return Ok(new { assetId = u.LocalizationAssetId });
	}

	// ---- translator roles ----

	/// <summary>
	/// Roles of the signed in user for a game's localization: managers are owners, collaborators translators.
	/// </summary>
	[HttpGet("/v1/game-localization-roles/games/{gameId:long}/current-user/roles")]
	public async Task<IActionResult> MyRoles(long gameId)
	{
		var me = (await _auth.ValidateSessionAsync(Request.Cookies[".ROBLOSECURITY"]))?.UserId;
		var u = await _db.Universes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == gameId);
		var roles = new List<string>();
		if (me != null && u != null)
		{
			if (await _access.CanManageAsync(me.Value, u)) roles.Add("owner");
			else if (await _access.CanEditAsync(me.Value, u)) roles.Add("translator");
		}
		return Ok(new { data = roles });
	}
}
