using Microsoft.EntityFrameworkCore;
using Roblox.Thumbnails.Database;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Roblox.Thumbnails.Services;

/// <summary>
/// Turns rcc's obj package (camera, AABB, files{scene.obj, scene.mtl, *.png}) into
/// 2021 style 3d thumbnails: every file stored by hash, plus a manifest
/// {camera, aabb, mtl, obj, textures} the web viewer loads.
/// </summary>
public static class ThreeDee
{

	public static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant()[..32];

	private static string TypeOf(string name) =>
		name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png"
		: name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? "image/jpeg"
		: name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? "application/json"
		: "text/plain";

	private static async Task PutAsync(AppDbContext db, string hash, string type, byte[] bytes)
	{
		if (await db.Files.AnyAsync(x => x.Hash == hash)) return; // content addressed, same bytes same row
		db.Files.Add(new Database.Models.ThumbFile { Hash = hash, ContentType = type, Bytes = bytes, Created = DateTime.UtcNow });
		await db.SaveChangesAsync();
	}

	private static double[] V(JsonElement e) => new[] { e.GetProperty("x").GetDouble(), e.GetProperty("y").GetDouble(), e.GetProperty("z").GetDouble() };
	private static object Xyz(double[] v) => new { x = Math.Round(v[0], 5), y = Math.Round(v[1], 5), z = Math.Round(v[2], 5) };

	// rcc's camera sits right on the model, keep its direction and back off so the aabb's sphere fits the fov
	private static object Fit(JsonElement cam, JsonElement aabb)
	{
		var fov = cam.TryGetProperty("fov", out var f) ? f.GetDouble() : 70;
		var min = V(aabb.GetProperty("min"));
		var max = V(aabb.GetProperty("max"));
		var dir = V(cam.GetProperty("direction"));
		var len = Math.Sqrt(dir[0] * dir[0] + dir[1] * dir[1] + dir[2] * dir[2]);
		if (len < 1e-6) dir = new[] { 0.40558, 0.40558, 0.819152 }; else for (var i = 0; i < 3; i++) dir[i] /= len;
		var c = new double[3];
		double r2 = 0;
		for (var i = 0; i < 3; i++)
		{
			c[i] = (min[i] + max[i]) / 2;
			r2 += (max[i] - min[i]) * (max[i] - min[i]);
		}
		var radius = Math.Max(Math.Sqrt(r2) / 2, 0.1);
		var dist = radius / Math.Sin(fov / 2 * Math.PI / 180);
		var pos = new[] { c[0] + dir[0] * dist, c[1] + dir[1] * dist, c[2] + dir[2] * dist };
		return new { position = Xyz(pos), direction = Xyz(dir), fov };
	}

	/// <summary>
	/// Stores the package files and returns the manifest bytes (also stored, its hash is the 3d url).
	/// </summary>
	public static async Task<byte[]> StorePackageAsync(AppDbContext db, byte[] package)
	{
		using var doc = JsonDocument.Parse(package);
		var root = doc.RootElement;
		var files = new Dictionary<string, byte[]>();
		foreach (var f in root.GetProperty("files").EnumerateObject())
			files[f.Name] = Convert.FromBase64String(f.Value.GetProperty("content").GetString() ?? "");

		// textures first, the mtl points at them by hash like roblox's cdn
		var texHash = new Dictionary<string, string>();
		foreach (var (name, bytes) in files.Where(f => TypeOf(f.Key).StartsWith("image/")))
		{
			var h = Hash(bytes);
			texHash[name] = h;
			await PutAsync(db, h, TypeOf(name), bytes);
		}

		var mtlName = files.Keys.FirstOrDefault(k => k.EndsWith(".mtl", StringComparison.OrdinalIgnoreCase));
		var objName = files.Keys.FirstOrDefault(k => k.EndsWith(".obj", StringComparison.OrdinalIgnoreCase));
		if (mtlName == null || objName == null) throw new InvalidDataException("package has no obj/mtl");

		var mtl = Encoding.UTF8.GetString(files[mtlName]);
		foreach (var (name, h) in texHash) mtl = mtl.Replace(name, h);
		var mtlBytes = Encoding.UTF8.GetBytes(mtl);
		var mtlHash = Hash(mtlBytes);
		await PutAsync(db, mtlHash, "text/plain", mtlBytes);

		var objBytes = files[objName];
		var objHash = Hash(objBytes);
		await PutAsync(db, objHash, "text/plain", objBytes);

		JsonElement P(string a, string b) => root.GetProperty(a).GetProperty(b);
		var manifest = JsonSerializer.SerializeToUtf8Bytes(new
		{
			camera = Fit(root.GetProperty("camera"), root.GetProperty("AABB")),
			aabb = new { min = P("AABB", "min"), max = P("AABB", "max") },
			mtl = mtlHash,
			obj = objHash,
			textures = texHash.Values.ToList()
		});
		await PutAsync(db, Hash(manifest), "application/json", manifest);
		return manifest;
	}

	/// <summary>
	/// rcc AnimationManifest.lua output (PartObjs, Textures, Frames) -> the 2021 animated viewer's
	/// {camera, aabb, partobjs{name: files{scene.obj, scene.mtl}}, frames} with every file by hash.
	/// </summary>
	public static async Task<byte[]> StoreAnimatedAsync(AppDbContext db, byte[] package)
	{
		using var doc = JsonDocument.Parse(package);
		var root = doc.RootElement;

		var texHash = new Dictionary<string, string>();
		foreach (var t in root.GetProperty("Textures").EnumerateObject())
		{
			var bytes = Convert.FromBase64String(t.Value.GetProperty("content").GetString() ?? "");
			var h = Hash(bytes);
			texHash[t.Name] = h;
			await PutAsync(db, h, TypeOf(t.Name), bytes);
		}

		var parts = new Dictionary<string, object>();
		foreach (var p in root.GetProperty("PartObjs").EnumerateObject())
		{
			// invisible parts (korblox leg) export nothing and come back as []
			if (p.Value.ValueKind != JsonValueKind.Object || !p.Value.TryGetProperty("files", out var files)) continue;
			string? Content(string name) => files.TryGetProperty(name, out var f) && f.ValueKind == JsonValueKind.Object
				? Encoding.UTF8.GetString(Convert.FromBase64String(f.GetProperty("content").GetString() ?? "")) : null;
			var obj = Content("scene.obj");
			var mtl = Content("scene.mtl");
			if (obj == null || mtl == null) continue;
			// the mtl keeps rcc's per part file name, "texture" is the deduped one in Textures
			if (files.TryGetProperty("texture", out var tex) && texHash.TryGetValue(tex.GetString() ?? "", out var th))
				mtl = System.Text.RegularExpressions.Regex.Replace(mtl, @"\S+Tex\.png", th);
			var objBytes = Encoding.UTF8.GetBytes(obj);
			var mtlBytes = Encoding.UTF8.GetBytes(mtl);
			var oh = Hash(objBytes);
			var mh = Hash(mtlBytes);
			await PutAsync(db, oh, "text/plain", objBytes);
			await PutAsync(db, mh, "text/plain", mtlBytes);
			parts[p.Name] = new { files = new Dictionary<string, object> { ["scene.obj"] = new { content = oh }, ["scene.mtl"] = new { content = mh } } };
		}
		if (parts.Count == 0) throw new InvalidDataException("animated package has no parts");

		// rcc's AABB is wrong for moving parts (AnimationManifest.lua writes min twice, never max), so also
		// cover every frame's part centers padded by about half a part, or the camera crops the character
		var rcc = root.GetProperty("AABB");
		var lo = V(rcc.GetProperty("min"));
		var hi = V(rcc.GetProperty("max"));
		const double pad = 1.2;
		foreach (var f in root.GetProperty("Frames").EnumerateArray())
			foreach (var part in f.EnumerateObject())
			{
				if (!part.Value.TryGetProperty("Position", out var pos)) continue;
				var v = V(pos);
				for (var i = 0; i < 3; i++)
				{
					lo[i] = Math.Min(lo[i], v[i] - pad);
					hi[i] = Math.Max(hi[i], v[i] + pad);
				}
			}
		var box = JsonSerializer.SerializeToElement(new { min = Xyz(lo), max = Xyz(hi) });
		var manifest = JsonSerializer.SerializeToUtf8Bytes(new
		{
			camera = Fit(root.GetProperty("Camera"), box),
			aabb = box,
			partobjs = parts,
			frames = root.GetProperty("Frames")
		});
		await PutAsync(db, Hash(manifest), "application/json", manifest);
		return manifest;
	}
}
