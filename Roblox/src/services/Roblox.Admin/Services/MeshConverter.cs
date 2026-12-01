using System.Text;

namespace Roblox.Admin.Services;

/// <summary>
/// Rewrites meshes newer than 2021 clients read (4.00+, chunked 6/7) to version 2.00:
/// vertices + LOD0 faces only, bones / facs / subsets dropped. Draco compressed cores can't be read and stay as is.
/// </summary>
public static class MeshConverter
{
	// tools/meshdecode/decode.js (node + google's draco3d), set at startup; null skips draco cores
	public static string? DracoScript { get; set; }

	public static string? Version(byte[] data)
	{
		if (data.Length < 13 || Encoding.ASCII.GetString(data, 0, 8) != "version ") return null;
		return Encoding.ASCII.GetString(data, 8, 4);
	}

	// the 0.461 rcc/client draw 4.00 and 4.01 as nothing (every v4 hat of the 2026-11-12 mass import rendered blank,
	// every 1.00/2.00 one fine): roblox served old clients older formats. 3.0x and below stay as they are
	public static bool NeedsConvert(byte[] data)
	{
		var v = Version(data);
		return v != null && string.CompareOrdinal(v, "3.01") > 0;
	}

	private struct Vert { public float px, py, pz, nx, ny, nz, u, v; public uint rgba; }

	/// <summary>Returns the 2.00 mesh, or null with the reason when it can't convert.</summary>
	public static byte[]? ToV2(byte[] data, out string reason)
	{
		reason = "";
		var ver = Version(data);
		try
		{
			var nl = Array.IndexOf(data, (byte)'\n');
			if (ver == null || nl < 0) { reason = "not a mesh"; return null; }
			using var br = new BinaryReader(new MemoryStream(data, nl + 1, data.Length - nl - 1));
			var (verts, faces) = ver switch
			{
				"5.00" or "4.00" or "4.01" => ReadV4(br, ver == "5.00"),
				"3.00" or "3.01" => ReadV3(br),
				"6.00" or "7.00" => ReadChunked(br, out reason),
				_ => (null, null)
			};
			if (verts == null || faces == null) { if (reason == "") reason = "unsupported mesh version " + ver; return null; }
			return WriteV2(verts, faces);
		}
		catch (Exception e) { reason = "bad mesh data (" + e.Message + ")"; return null; }
	}

	// v3+ vertex: pos, normal, uv, tangent (4 sbytes), rgba
	private static Vert ReadVert40(BinaryReader br)
	{
		var v = new Vert
		{
			px = br.ReadSingle(), py = br.ReadSingle(), pz = br.ReadSingle(),
			nx = br.ReadSingle(), ny = br.ReadSingle(), nz = br.ReadSingle(),
			u = br.ReadSingle(), v = br.ReadSingle()
		};
		br.ReadUInt32(); // tangent
		v.rgba = br.ReadUInt32();
		return v;
	}

	private static uint[] Lod0(uint[] faces, uint[] lods)
	{
		if (lods.Length < 2 || lods[1] <= lods[0] || lods[1] * 3 > faces.Length) return faces;
		return faces.Skip((int)lods[0] * 3).Take((int)(lods[1] - lods[0]) * 3).ToArray();
	}

	private static (Vert[]?, uint[]?) ReadV3(BinaryReader br)
	{
		var headerSize = br.ReadUInt16();
		var vertSize = br.ReadByte();
		var faceSize = br.ReadByte();
		var lodSize = br.ReadUInt16();
		var numLods = br.ReadUInt16();
		var numVerts = br.ReadUInt32();
		var numFaces = br.ReadUInt32();
		br.BaseStream.Seek(headerSize - 16, SeekOrigin.Current);
		var verts = new Vert[numVerts];
		for (var i = 0; i < numVerts; i++)
		{
			var start = br.BaseStream.Position;
			verts[i] = vertSize >= 40 ? ReadVert40(br) : ReadVert40Partial(br, vertSize);
			br.BaseStream.Position = start + vertSize;
		}
		var faces = ReadFaces(br, numFaces, faceSize);
		var lods = new uint[numLods];
		for (var i = 0; i < numLods; i++) { lods[i] = br.ReadUInt32(); br.BaseStream.Seek(lodSize - 4, SeekOrigin.Current); }
		return (verts, Lod0(faces, lods));
	}

	private static Vert ReadVert40Partial(BinaryReader br, int size)
	{
		var v = new Vert
		{
			px = br.ReadSingle(), py = br.ReadSingle(), pz = br.ReadSingle(),
			nx = br.ReadSingle(), ny = br.ReadSingle(), nz = br.ReadSingle(),
			u = br.ReadSingle(), v = br.ReadSingle(), rgba = 0xFFFFFFFF
		};
		return v;
	}

	private static uint[] ReadFaces(BinaryReader br, uint count, int faceSize)
	{
		var f = new uint[count * 3];
		for (var i = 0; i < count; i++)
		{
			f[i * 3] = br.ReadUInt32(); f[i * 3 + 1] = br.ReadUInt32(); f[i * 3 + 2] = br.ReadUInt32();
			if (faceSize > 12) br.BaseStream.Seek(faceSize - 12, SeekOrigin.Current);
		}
		return f;
	}

	// 4.00/4.01/5.00: header, verts, skinning (if bones), faces, lods, ...
	private static (Vert[]?, uint[]?) ReadV4(BinaryReader br, bool v5)
	{
		var headerSize = br.ReadUInt16();
		br.ReadUInt16(); // lodType
		var numVerts = br.ReadUInt32();
		var numFaces = br.ReadUInt32();
		var numLods = br.ReadUInt16();
		var numBones = br.ReadUInt16();
		br.BaseStream.Seek(headerSize - 16, SeekOrigin.Current); // boneNames size, subsets, hq lods, facs (v5)
		var verts = new Vert[numVerts];
		for (var i = 0; i < numVerts; i++) verts[i] = ReadVert40(br);
		if (numBones > 0) br.BaseStream.Seek(numVerts * 8L, SeekOrigin.Current); // 4 bone indices + 4 weights
		var faces = ReadFaces(br, numFaces, 12);
		var lods = new uint[numLods];
		for (var i = 0; i < numLods; i++) lods[i] = br.ReadUInt32();
		return (verts, Lod0(faces, lods));
	}

	// 6.00/7.00: named chunks; COREMESH v1 is plain, v2 is draco
	private static (Vert[]?, uint[]?) ReadChunked(BinaryReader br, out string reason)
	{
		reason = "";
		Vert[]? verts = null;
		uint[]? faces = null;
		uint[] lods = Array.Empty<uint>();
		while (br.BaseStream.Position + 16 <= br.BaseStream.Length)
		{
			var name = Encoding.ASCII.GetString(br.ReadBytes(8)).TrimEnd('\0', ' ');
			var cver = br.ReadUInt32();
			var size = br.ReadUInt32();
			var next = br.BaseStream.Position + size;
			if (name == "COREMESH")
			{
				if (cver == 2)
				{
					var n = br.ReadUInt32();
					var drc = br.ReadBytes((int)n);
					var dec = DecodeDraco(drc, out reason);
					if (dec == null) return (null, null);
					(verts, faces) = dec.Value;
					br.BaseStream.Position = next;
					continue;
				}
				if (cver != 1) { reason = "unknown COREMESH v" + cver; return (null, null); }
				var nv = br.ReadUInt32();
				verts = new Vert[nv];
				for (var i = 0; i < nv; i++) verts[i] = ReadVert40(br);
				var nf = br.ReadUInt32();
				faces = ReadFaces(br, nf, 12);
			}
			else if (name == "LODS" && cver == 1)
			{
				br.ReadUInt16(); // lodType
				br.ReadByte(); // hq lods
				var n = br.ReadUInt32();
				lods = new uint[n];
				for (var i = 0; i < n; i++) lods[i] = br.ReadUInt32();
			}
			br.BaseStream.Position = next;
		}
		return (verts, faces == null ? null : Lod0(faces, lods));
	}

	private static (Vert[], uint[])? DecodeDraco(byte[] drc, out string reason)
	{
		reason = "";
		if (string.IsNullOrEmpty(DracoScript) || !File.Exists(DracoScript)) { reason = "draco compressed mesh, decoder not installed"; return null; }
		var inp = Path.GetTempFileName();
		var outp = Path.GetTempFileName();
		try
		{
			File.WriteAllBytes(inp, drc);
			var psi = new System.Diagnostics.ProcessStartInfo("node", "\"" + DracoScript + "\" \"" + inp + "\" \"" + outp + "\"")
			{ RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
			using var proc = System.Diagnostics.Process.Start(psi)!;
			var err = proc.StandardError.ReadToEnd();
			if (!proc.WaitForExit(60000)) { proc.Kill(); reason = "draco decode timed out"; return null; }
			if (proc.ExitCode != 0) { reason = "draco decode failed: " + err.Trim(); return null; }
			using var br = new BinaryReader(File.OpenRead(outp));
			var nv = br.ReadUInt32();
			var nf = br.ReadUInt32();
			var verts = new Vert[nv];
			for (var i = 0; i < nv; i++)
				verts[i] = new Vert
				{
					px = br.ReadSingle(), py = br.ReadSingle(), pz = br.ReadSingle(),
					nx = br.ReadSingle(), ny = br.ReadSingle(), nz = br.ReadSingle(),
					u = br.ReadSingle(), v = br.ReadSingle(), rgba = br.ReadUInt32()
				};
			var faces = new uint[nf * 3];
			for (var i = 0; i < faces.Length; i++) faces[i] = br.ReadUInt32();
			return (verts, faces);
		}
		catch (Exception e) { reason = "draco decode failed: " + e.Message; return null; }
		finally { try { File.Delete(inp); File.Delete(outp); } catch { } }
	}

	private static byte[] WriteV2(Vert[] verts, uint[] faces)
	{
		using var ms = new MemoryStream();
		var head = Encoding.ASCII.GetBytes("version 2.00\n");
		ms.Write(head, 0, head.Length);
		using var bw = new BinaryWriter(ms);
		bw.Write((ushort)12);
		bw.Write((byte)40); // with vertex color
		bw.Write((byte)12);
		bw.Write((uint)verts.Length);
		bw.Write((uint)(faces.Length / 3));
		foreach (var v in verts)
		{
			bw.Write(v.px); bw.Write(v.py); bw.Write(v.pz);
			bw.Write(v.nx); bw.Write(v.ny); bw.Write(v.nz);
			bw.Write(v.u); bw.Write(v.v); bw.Write(0f);
			bw.Write(v.rgba);
		}
		foreach (var f in faces) bw.Write(f);
		bw.Flush();
		return ms.ToArray();
	}
}
