using System.Text;
using System.Text.RegularExpressions;

namespace Roblox.Admin.Services;

/// <summary>
/// Points imported assets at rophix.lol and finds the asset ids they reference.
/// roblox.com and rophix.lol are both 10 bytes, so length prefixed strings in rbxm stay valid.
/// </summary>
public static class AssetPatcher
{

	private static readonly byte[] BinaryMagic = Encoding.ASCII.GetBytes("<roblox!");
	private static readonly byte[] From = Encoding.ASCII.GetBytes("roblox.com");
	private static readonly byte[] To = Encoding.ASCII.GetBytes("rophix.lol");

	// asset/?id=1, asset?id=1, asset/?ID=1&version=2, rbxassetid://1
	private static readonly Regex Refs = new(@"(?:asset/?\?(?:[^""<>\s]{0,40}?(?:&amp;|&))?id=(\d+))|(?:rbxassetid://(\d+))",
		RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex Requires = new(@"\brequire\s*\(\s*(0x[0-9a-f]{4,12}|\d{5,15})\s*\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	public enum Kind { BinaryModel, XmlModel, Mesh, Image, Other }

	public static Kind Detect(byte[] d)
	{
		if (StartsWith(d, BinaryMagic)) return Kind.BinaryModel;
		var head = Encoding.ASCII.GetString(d, 0, Math.Min(d.Length, 64)).TrimStart('﻿', ' ', '\r', '\n', '\t');
		if (head.StartsWith("<roblox", StringComparison.OrdinalIgnoreCase)) return Kind.XmlModel;
		if (head.StartsWith("version ", StringComparison.OrdinalIgnoreCase)) return Kind.Mesh;
		if (d.Length > 4 && ((d[0] == 0x89 && d[1] == 0x50) || (d[0] == 0xFF && d[1] == 0xD8) || (d[0] == 0x47 && d[1] == 0x49))) return Kind.Image;
		return Kind.Other;
	}

	/// <summary>
	/// Asset type from what a model holds, for assets roblox has no details for anymore (old deleted t-shirts were
	/// stored as models and rendered blank). 0 when it can't tell. Wants patched data (binary chunks uncompressed).
	/// </summary>
	public static int TypeFromContent(byte[] patched)
	{
		var classes = new List<string>();
		var kind = Detect(patched);
		if (kind == Kind.XmlModel)
		{
			var m = Regex.Match(Encoding.UTF8.GetString(patched), "<Item\\s+class=\"(\\w+)\"");
			if (m.Success) classes.Add(m.Groups[1].Value); // the first item is the root
		}
		else if (kind == Kind.BinaryModel)
		{
			try
			{
				for (var p = 32; p + 16 <= patched.Length;)
				{
					var name = Encoding.ASCII.GetString(patched, p, 4);
					var clen = BitConverter.ToInt32(patched, p + 4);
					var rlen = BitConverter.ToInt32(patched, p + 8);
					var len = clen > 0 ? clen : rlen;
					// body: class index (4), name length (4), name
					if (name == "INST" && clen == 0 && rlen > 8)
						classes.Add(Encoding.ASCII.GetString(patched, p + 24, BitConverter.ToInt32(patched, p + 20)));
					if (name == "END\0") break;
					p += 16 + len;
				}
			}
			catch { }
		}
		foreach (var c in classes)
		{
			var t = c switch
			{
				"ShirtGraphic" => 2,
				"Shirt" => 11,
				"Pants" => 12,
				"KeyframeSequence" => 24,
				"Accessory" or "Hat" => 8,
				"Tool" or "HopperBin" => 19,
				_ => 0
			};
			if (t != 0) return t;
		}
		return 0;
	}

	/// <summary>
	/// Rewrites domains and returns referenced asset ids. Binary chunks come back uncompressed.
	/// </summary>
	public static byte[] Patch(byte[] data, HashSet<long> refs)
	{
		switch (Detect(data))
		{
			case Kind.BinaryModel:
				return PatchBinary(data, refs);
			case Kind.XmlModel:
				var copy = (byte[])data.Clone();
				Replace(copy);
				Collect(copy, refs);
				return copy;
			default:
				return data; // meshes and images reference nothing
		}
	}

	private static readonly HashSet<string> Known = new() { "META", "SSTR", "INST", "PROP", "PRNT", "END\0" };
	private const byte MaxPropType = 0x1D; // ProtectedString is the newest type a 2021 reader knows

	// PhysicalProperties: newer flag bit 2 adds an acoustic float, 2021 reads 0 or 1 then 5 floats
	private static byte[] OldPhysical(byte[] body, int start)
	{
		using var ms = new MemoryStream();
		ms.Write(body, 0, start);
		var p = start;
		while (p < body.Length)
		{
			var flags = body[p++];
			var custom = (flags & 1) != 0;
			ms.WriteByte(custom ? (byte)1 : (byte)0);
			if (custom) { ms.Write(body, p, 20); p += 20; }
			if ((flags & 2) != 0) p += 4;
		}
		return ms.ToArray();
	}

	private static byte[] PatchBinary(byte[] data, HashSet<long> refs)
	{
		// header: magic 8, signature 6, version 2, classes 4, instances 4, reserved 8
		const int headerLen = 32;
		using var outMs = new MemoryStream();
		outMs.Write(data, 0, headerLen);
		var chunks = new List<(string name, byte[] body)>();
		var p = headerLen;
		while (p + 16 <= data.Length)
		{
			var name = Encoding.ASCII.GetString(data, p, 4);
			var comp = BitConverter.ToInt32(data, p + 4);
			var raw = BitConverter.ToInt32(data, p + 8);
			var payloadLen = comp == 0 ? raw : comp;
			if (p + 16 + payloadLen > data.Length) throw new InvalidDataException("truncated rbxm chunk " + name);
			var payload = new byte[payloadLen];
			Buffer.BlockCopy(data, p + 16, payload, 0, payloadLen);
			p += 16 + payloadLen;

			byte[] body;
			if (comp == 0) body = payload;
			else if (payload.Length >= 4 && payload[0] == 0x28 && payload[1] == 0xB5 && payload[2] == 0x2F && payload[3] == 0xFD)
				body = Zstd(payload, raw); // roblox writes zstd chunks since 2022, a 2021 reader only knows lz4
			else body = Lz4Block(payload, raw);
			chunks.Add((name, body));
			if (name == "END\0") break;
		}

		// class names and instance counts (INST), and the props each class already has under a 2021 type
		var classes = new Dictionary<int, (string cls, int count)>();
		var have = new HashSet<(int, string)>();
		foreach (var (name, body) in chunks)
		{
			if (name == "INST" && body.Length > 8)
			{
				var nl = BitConverter.ToInt32(body, 4);
				if (8 + nl + 5 <= body.Length)
					classes[BitConverter.ToInt32(body, 0)] = (Encoding.ASCII.GetString(body, 8, nl), BitConverter.ToInt32(body, 8 + nl + 1));
			}
			else if (name == "PROP" && body.Length > 8)
			{
				var nl = BitConverter.ToInt32(body, 4);
				if (8 + nl < body.Length && body[8 + nl] <= MaxPropType) have.Add((BitConverter.ToInt32(body, 0), Encoding.ASCII.GetString(body, 8, nl)));
			}
		}

		for (var c = 0; c < chunks.Count; c++)
		{
			var (name, body) = chunks[c];
			// 2021 readers choke on newer chunks and property types (Capabilities 0x21, Font, UniqueId...), drop them
			if (!Known.Contains(name)) continue;
			if (name == "PROP" && body.Length > 8)
			{
				var nameLen = BitConverter.ToInt32(body, 4);
				// roblox saves MeshId/TextureId/Image... as Content (0x22) now: back to the 2021 string prop, or the
				// part loads with no mesh or texture (blank thumbnails, invisible hats)
				if (8 + nameLen < body.Length && body[8 + nameLen] == ContentType)
				{
					var conv = ContentToLegacy(body, classes, have);
					if (conv == null) continue;
					body = conv;
					nameLen = BitConverter.ToInt32(body, 4);
				}
				if (8 + nameLen < body.Length && body[8 + nameLen] > MaxPropType) continue;
				if (8 + nameLen < body.Length && body[8 + nameLen] == 0x19) body = OldPhysical(body, 9 + nameLen);
			}

			Replace(body);
			// ids only from inside each string: scanning the raw chunk read a following length byte of 0x30-0x39 as one
			// more digit (8650495273 + "8"), the real mesh never got imported and bundles lost their upper/lower arms
			if (name == "PROP" && body.Length > 8)
			{
				var nameLen = BitConverter.ToInt32(body, 4);
				var type = 8 + nameLen < body.Length ? body[8 + nameLen] : (byte)0;
				var prop = Encoding.ASCII.GetString(body, 8, nameLen);
				if (type is 0x01 or 0x1D && !NewerRefProps.Contains(prop)) CollectStrings(body, 9 + nameLen, refs); // String, ProtectedString (script source)
				else if (type == 0x1B && IdProps.Contains(prop)) CollectInt64(body, 9 + nameLen, refs);
			}
			else if (name == "SSTR") CollectShared(body, refs);

			// write back uncompressed, the engine accepts compressed length 0
			outMs.Write(Encoding.ASCII.GetBytes(name));
			outMs.Write(BitConverter.GetBytes(0));
			outMs.Write(BitConverter.GetBytes(body.Length));
			outMs.Write(BitConverter.GetBytes(0));
			outMs.Write(body);
			if (name == "END\0") break;
		}
		return outMs.ToArray();
	}

	private const byte ContentType = 0x22;

	// the 2021 name of a Content prop, null for ones a 2021 client has no use for (cages, hsr)
	private static string? LegacyName(string cls, string prop)
	{
		if (NewerRefProps.Contains(prop) || !prop.EndsWith("Content", StringComparison.Ordinal)) return null;
		var stem = prop[..^"Content".Length];
		return stem switch
		{
			"Mesh" => "MeshId",
			"Texture" => cls == "MeshPart" ? "TextureID" : cls is "Decal" or "Texture" ? "Texture" : "TextureId",
			"ColorMap" when cls is "Decal" or "Texture" => "Texture",
			"Image" or "HoverImage" or "PressedImage" or "ColorMap" or "MetalnessMap" or "NormalMap" or "RoughnessMap" => stem,
			"Sound" => "SoundId",
			"Animation" => "AnimationId",
			_ => stem + "Id",
		};
	}

	// Content (0x22): SourceTypes (u32 per instance, big endian, byte interleaved; 0 none, 1 uri, 2 object),
	// UriCount + that many strings in order, then object refs we can't use. Rewritten as a String (0x01) prop.
	private static byte[]? ContentToLegacy(byte[] body, Dictionary<int, (string cls, int count)> classes, HashSet<(int, string)> have)
	{
		try
		{
			var classId = BitConverter.ToInt32(body, 0);
			var nameLen = BitConverter.ToInt32(body, 4);
			if (!classes.TryGetValue(classId, out var ci)) return null;
			var legacy = LegacyName(ci.cls, Encoding.ASCII.GetString(body, 8, nameLen));
			if (legacy == null || !have.Add((classId, legacy))) return null; // the file has the old prop too, keep that one
			var n = ci.count;
			var p = 9 + nameLen;
			var raw = new uint[n];
			for (var i = 0; i < n; i++)
			{
				uint v = 0;
				for (var b = 0; b < 4; b++) v = (v << 8) | body[p + b * n + i];
				raw[i] = v;
			}
			p += 4 * n;
			var uriCount = BitConverter.ToInt32(body, p);
			p += 4;
			// the spec says plain enum (uri = 1) but roblox's files can carry it as a transformed int32 (uri = 2 on disk):
			// take whichever reading has exactly uriCount uris, else hand the uris out in order
			var types = new int[n];
			var plain = raw.Count(v => v == 1);
			var zig = raw.Count(v => v == 2);
			for (var i = 0; i < n; i++)
				types[i] = plain == uriCount ? (int)raw[i] : zig == uriCount ? (raw[i] == 2 ? 1 : 0) : (i < uriCount ? 1 : 0);
			var uris = new List<byte[]>();
			for (var i = 0; i < uriCount; i++)
			{
				var len = BitConverter.ToInt32(body, p);
				uris.Add(body.AsSpan(p + 4, len).ToArray());
				p += 4 + len;
			}
			if (!uris.Any(x => x.Length > 0))
			{
				// layout not what we expect: any length prefixed asset url in the prop, in order
				uris.Clear();
				for (var q = 9 + nameLen; q + 4 <= body.Length; q++)
				{
					var len = BitConverter.ToInt32(body, q);
					if (len < 8 || len > 1024 || q + 4 + len > body.Length) continue;
					var s = Encoding.ASCII.GetString(body, q + 4, len);
					if (!s.StartsWith("rbxasset", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
					uris.Add(body.AsSpan(q + 4, len).ToArray());
					q += 3 + len;
				}
				for (var i = 0; i < n; i++) types[i] = i < uris.Count ? 1 : 0;
			}
			using var ms = new MemoryStream();
			var nameBytes = Encoding.ASCII.GetBytes(legacy);
			ms.Write(BitConverter.GetBytes(classId));
			ms.Write(BitConverter.GetBytes(nameBytes.Length));
			ms.Write(nameBytes);
			ms.WriteByte(0x01);
			var u = 0;
			for (var i = 0; i < n; i++)
			{
				var s = types[i] == 1 && u < uris.Count ? uris[u++] : Array.Empty<byte>();
				ms.Write(BitConverter.GetBytes(s.Length));
				ms.Write(s);
			}
			return ms.ToArray();
		}
		catch { return null; } // malformed, drop it like before
	}

	private static byte[] Zstd(byte[] src, int size)
	{
		using var z = new ZstdSharp.Decompressor();
		var dst = z.Unwrap(src, size).ToArray();
		if (dst.Length != size) throw new InvalidDataException("zstd size mismatch");
		return dst;
	}

	// lz4 block format, no frame
	private static byte[] Lz4Block(byte[] src, int size)
	{
		var dst = new byte[size];
		int ip = 0, op = 0;
		while (ip < src.Length)
		{
			int token = src[ip++];
			int lit = token >> 4;
			if (lit == 15) { int b; do { b = src[ip++]; lit += b; } while (b == 255); }
			Buffer.BlockCopy(src, ip, dst, op, lit);
			ip += lit;
			op += lit;
			if (ip >= src.Length) break; // last sequence is literals only
			int offset = src[ip] | (src[ip + 1] << 8);
			ip += 2;
			int match = token & 15;
			if (match == 15) { int b; do { b = src[ip++]; match += b; } while (b == 255); }
			match += 4;
			var from = op - offset;
			if (from < 0) throw new InvalidDataException("bad lz4 offset");
			for (var i = 0; i < match; i++) dst[op++] = dst[from + i]; // may overlap, copy byte by byte
		}
		if (op != size) throw new InvalidDataException("lz4 size mismatch");
		return dst;
	}

	private static void Replace(byte[] buf)
	{
		for (var i = 0; i + From.Length <= buf.Length; i++)
		{
			var hit = true;
			for (var j = 0; j < From.Length; j++)
				if ((buf[i + j] | 0x20) != From[j]) { hit = false; break; } // ascii case insensitive
			if (hit) { Buffer.BlockCopy(To, 0, buf, i, To.Length); i += To.Length - 1; }
		}
	}

	// layered clothing (2022+) references a 2021 client never loads: cages, hidden surface removal. not worth importing
	private static readonly HashSet<string> NewerRefProps = new(StringComparer.Ordinal)
	{
		"CageMeshId", "ReferenceMeshId", "HSRAssetId", "HSRMeshIdData", "CageMeshContent", "ReferenceMeshContent"
	};

	// CharacterMesh
	private static readonly HashSet<string> IdProps = new(StringComparer.Ordinal) { "MeshId", "BaseTextureId", "OverlayTextureId" };
	private static readonly Regex XmlIdProps = new(@"<int64\s+name=""(?:MeshId|BaseTextureId|OverlayTextureId)"">\s*(\d+)\s*</int64>", RegexOptions.Compiled);

	private static void CollectInt64(byte[] body, int p, HashSet<long> refs)
	{
		var n = (body.Length - p) / 8;
		for (var i = 0; i < n; i++)
		{
			ulong v = 0;
			for (var b = 0; b < 8; b++) v = (v << 8) | body[p + b * n + i];
			var id = (long)(v >> 1) ^ -(long)(v & 1);
			if (id > 0) refs.Add(id);
		}
	}

	// PROP string values: u32 length + bytes each, back to back
	private static void CollectStrings(byte[] body, int p, HashSet<long> refs)
	{
		while (p + 4 <= body.Length)
		{
			var len = BitConverter.ToInt32(body, p);
			if (len < 0 || p + 4 + len > body.Length) break;
			if (len > 0) Collect(Encoding.Latin1.GetString(body, p + 4, len), refs);
			p += 4 + len;
		}
	}

	// SSTR: u32 version, u32 count, then (16 byte hash, u32 length, bytes) each
	private static void CollectShared(byte[] body, HashSet<long> refs)
	{
		if (body.Length < 8) return;
		var count = BitConverter.ToInt32(body, 4);
		var p = 8;
		for (var i = 0; i < count && p + 20 <= body.Length; i++)
		{
			var len = BitConverter.ToInt32(body, p + 16);
			if (len < 0 || p + 20 + len > body.Length) break;
			Collect(Encoding.Latin1.GetString(body, p + 20, len), refs);
			p += 20 + len;
		}
	}

	private static void Collect(byte[] buf, HashSet<long> refs) => Collect(Encoding.Latin1.GetString(buf), refs);

	private static void Collect(string text, HashSet<long> refs)
	{
		foreach (Match m in Refs.Matches(text))
		{
			var g = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
			if (long.TryParse(g, out var id) && id > 0) refs.Add(id);
		}
		foreach (Match m in XmlIdProps.Matches(text))
			if (long.TryParse(m.Groups[1].Value, out var id) && id > 0) refs.Add(id);
		// modules a script loads by id, require(123456) or require(0x1E240)
		foreach (Match m in Requires.Matches(text))
		{
			var g = m.Groups[1].Value;
			var hex = g.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
			if (long.TryParse(hex ? g[2..] : g, hex ? System.Globalization.NumberStyles.HexNumber : System.Globalization.NumberStyles.None, null, out var id) && id > 9999) refs.Add(id);
		}
	}

	private static bool StartsWith(byte[] d, byte[] prefix)
	{
		if (d.Length < prefix.Length) return false;
		for (var i = 0; i < prefix.Length; i++) if (d[i] != prefix[i]) return false;
		return true;
	}
}
