using System.Globalization;
using System.Text;
using System.Xml;

namespace Roblox.Admin.Services;

/// <summary>
/// CurveAnimation (2022+, what new and ugc emotes ship) -> KeyframeSequence, the only animation a 2021 client plays.
/// The curve tree is Folders named after the parts (HumanoidRootPart > LowerTorso > ...) each holding a Vector3Curve
/// "Position" and an EulerRotationCurve "Rotation" of FloatCurves X/Y/Z. Every key time becomes a Keyframe with the
/// same Pose tree. Works on patched rbxm (AssetPatcher.Patch leaves the chunks uncompressed).
/// </summary>
public static class AnimationConverter
{
	private const double TicksPerSecond = 2400; // curve key times are ticks, 40 apart at 60 fps

	private class Inst
	{
		public string Class = "";
		public int Ref;
		public int Parent = -1;
		public readonly Dictionary<string, byte[]> Strings = new();
		public readonly Dictionary<string, uint> Enums = new();
		public readonly Dictionary<string, bool> Bools = new();
		public readonly List<Inst> Children = new();
		public string Name => Strings.TryGetValue("Name", out var n) ? Encoding.UTF8.GetString(n) : Class;
	}

	private record Key(byte Interp, float Value, float Left, float Right, uint Tick);

	public static bool HasCurveAnimation(byte[] patched) =>
		AssetPatcher.Detect(patched) == AssetPatcher.Kind.BinaryModel && patched.AsSpan().IndexOf("CurveAnimation"u8) >= 0;

	/// <summary>The KeyframeSequence as rbxmx, or null with the reason.</summary>
	public static byte[]? ToKeyframeSequence(byte[] patched, out string reason, out int keyframes)
	{
		reason = "";
		keyframes = 0;
		Dictionary<int, Inst> all;
		try { all = Read(patched); }
		catch (Exception e) { reason = "can't read the model (" + e.Message + ")"; return null; }
		var root = all.Values.FirstOrDefault(i => i.Class == "CurveAnimation");
		if (root == null) { reason = "no CurveAnimation"; return null; }

		// every key time of every curve: one keyframe each
		var ticks = new SortedSet<uint>();
		var curves = new Dictionary<Inst, List<Key>>();
		foreach (var c in all.Values.Where(i => i.Class == "FloatCurve"))
		{
			if (!c.Strings.TryGetValue("ValuesAndTimes", out var blob)) continue;
			var keys = Decode(blob);
			if (keys == null) { reason = "unknown curve data in " + c.Name; return null; }
			curves[c] = keys;
			foreach (var k in keys) ticks.Add(k.Tick);
		}
		if (ticks.Count == 0) { reason = "the animation has no keys"; return null; }
		if (all.Values.Any(i => i.Class == "RotationCurve")) { reason = "RotationCurve (quaternion keys) isn't supported yet"; return null; }

		var bones = root.Children.Where(i => i.Class == "Folder").ToList();
		var sb = new StringBuilder();
		var refs = 0;
		using (var x = XmlWriter.Create(sb, new XmlWriterSettings { OmitXmlDeclaration = true, Indent = false }))
		{
			x.WriteStartElement("roblox");
			x.WriteAttributeString("xmlns", "xmime", null, "http://www.w3.org/2005/05/xmlmime");
			x.WriteAttributeString("xmlns", "xsi", null, "http://www.w3.org/2001/XMLSchema-instance");
			x.WriteAttributeString("xsi", "noNamespaceSchemaLocation", null, "http://www.roblox.com/roblox.xsd");
			x.WriteAttributeString("version", "4");
			x.WriteElementString("External", "null");
			x.WriteElementString("External", "nil");
			x.WriteStartElement("Item");
			x.WriteAttributeString("class", "KeyframeSequence");
			x.WriteAttributeString("referent", "RBX" + refs++);
			x.WriteStartElement("Properties");
			Prop(x, "bool", "Loop", root.Bools.TryGetValue("Loop", out var loop) && loop ? "true" : "false");
			Prop(x, "token", "Priority", (root.Enums.TryGetValue("Priority", out var pr) ? pr : 2).ToString(CultureInfo.InvariantCulture));
			Prop(x, "string", "Name", root.Name);
			x.WriteEndElement();
			foreach (var tick in ticks)
			{
				x.WriteStartElement("Item");
				x.WriteAttributeString("class", "Keyframe");
				x.WriteAttributeString("referent", "RBX" + refs++);
				x.WriteStartElement("Properties");
				Prop(x, "string", "Name", "Keyframe");
				Prop(x, "float", "Time", F(tick / TicksPerSecond));
				x.WriteEndElement();
				foreach (var b in bones) WritePose(x, b, tick, curves, ref refs);
				x.WriteEndElement();
				keyframes++;
			}
			x.WriteEndElement();
			x.WriteEndElement();
		}
		return Encoding.UTF8.GetBytes(sb.ToString());
	}

	private static void WritePose(XmlWriter x, Inst bone, uint tick, Dictionary<Inst, List<Key>> curves, ref int refs)
	{
		var pos = bone.Children.FirstOrDefault(c => c.Class == "Vector3Curve");
		var rot = bone.Children.FirstOrDefault(c => c.Class == "EulerRotationCurve");
		double Ch(Inst? group, string axis)
		{
			var c = group?.Children.FirstOrDefault(i => i.Class == "FloatCurve" && i.Name == axis);
			return c != null && curves.TryGetValue(c, out var keys) && keys.Count > 0 ? Eval(keys, tick) : 0;
		}
		var m = Rotation(Ch(rot, "X"), Ch(rot, "Y"), Ch(rot, "Z"), rot != null && rot.Enums.TryGetValue("RotationOrder", out var o) ? o : 0);
		x.WriteStartElement("Item");
		x.WriteAttributeString("class", "Pose");
		x.WriteAttributeString("referent", "RBX" + refs++);
		x.WriteStartElement("Properties");
		x.WriteStartElement("CoordinateFrame");
		x.WriteAttributeString("name", "CFrame");
		x.WriteElementString("X", F(Ch(pos, "X")));
		x.WriteElementString("Y", F(Ch(pos, "Y")));
		x.WriteElementString("Z", F(Ch(pos, "Z")));
		var names = new[] { "R00", "R01", "R02", "R10", "R11", "R12", "R20", "R21", "R22" };
		for (var i = 0; i < 9; i++) x.WriteElementString(names[i], F(m[i / 3, i % 3]));
		x.WriteEndElement();
		Prop(x, "token", "EasingDirection", "0");
		Prop(x, "token", "EasingStyle", "0"); // linear: keys are already dense
		Prop(x, "string", "Name", bone.Name);
		// a part that only carries children isn't animated itself, weight 0 so it doesn't pin lower priority animations
		Prop(x, "float", "Weight", pos != null || rot != null ? "1" : "0");
		x.WriteEndElement();
		foreach (var child in bone.Children.Where(c => c.Class == "Folder")) WritePose(x, child, tick, curves, ref refs);
		x.WriteEndElement();
	}

	private static void Prop(XmlWriter x, string type, string name, string value)
	{
		x.WriteStartElement(type);
		x.WriteAttributeString("name", name);
		x.WriteString(value);
		x.WriteEndElement();
	}

	private static string F(double v) => ((float)v).ToString("R", CultureInfo.InvariantCulture);

	// roblox's CFrame.fromEulerAngles: the axis rotations multiplied in the order's letter order
	private static double[,] Rotation(double rx, double ry, double rz, uint order)
	{
		double[,] Rx = { { 1, 0, 0 }, { 0, Math.Cos(rx), -Math.Sin(rx) }, { 0, Math.Sin(rx), Math.Cos(rx) } };
		double[,] Ry = { { Math.Cos(ry), 0, Math.Sin(ry) }, { 0, 1, 0 }, { -Math.Sin(ry), 0, Math.Cos(ry) } };
		double[,] Rz = { { Math.Cos(rz), -Math.Sin(rz), 0 }, { Math.Sin(rz), Math.Cos(rz), 0 }, { 0, 0, 1 } };
		var seq = order switch
		{
			1 => new[] { Rx, Rz, Ry }, // XZY
			2 => new[] { Ry, Rz, Rx }, // YZX
			3 => new[] { Ry, Rx, Rz }, // YXZ
			4 => new[] { Rz, Rx, Ry }, // ZXY
			5 => new[] { Rz, Ry, Rx }, // ZYX
			_ => new[] { Rx, Ry, Rz }  // XYZ
		};
		return Mul(Mul(seq[0], seq[1]), seq[2]);
	}

	private static double[,] Mul(double[,] a, double[,] b)
	{
		var r = new double[3, 3];
		for (var i = 0; i < 3; i++)
			for (var j = 0; j < 3; j++)
				r[i, j] = a[i, 0] * b[0, j] + a[i, 1] * b[1, j] + a[i, 2] * b[2, j];
		return r;
	}

	private static double Eval(List<Key> keys, uint tick)
	{
		if (tick <= keys[0].Tick) return keys[0].Value;
		if (tick >= keys[^1].Tick) return keys[^1].Value;
		var i = keys.FindLastIndex(k => k.Tick <= tick);
		var a = keys[i];
		var b = keys[i + 1];
		if (a.Tick == tick) return a.Value;
		var dt = (b.Tick - a.Tick) / TicksPerSecond;
		var u = (tick - a.Tick) / (double)(b.Tick - a.Tick);
		return a.Interp switch
		{
			0 => a.Value, // constant
			2 => Hermite(a.Value, a.Right * dt, b.Value, b.Left * dt, u), // cubic, tangents are per second
			_ => a.Value + (b.Value - a.Value) * u
		};
	}

	private static double Hermite(double p0, double m0, double p1, double m1, double u)
	{
		double u2 = u * u, u3 = u2 * u;
		return (2 * u3 - 3 * u2 + 1) * p0 + (u3 - 2 * u2 + u) * m0 + (-2 * u3 + 3 * u2) * p1 + (u3 - u2) * m1;
	}

	// FloatCurve.ValuesAndTimes: u32 version (2), u32 keys, keys of (u8 interpolation, u8 flags, f32 value, f32 left
	// tangent, f32 right tangent), u32 (1), u32 times, u32 ticks
	private static List<Key>? Decode(byte[] b)
	{
		try
		{
			using var r = new BinaryReader(new MemoryStream(b));
			if (r.ReadUInt32() != 2) return null;
			var n = r.ReadUInt32();
			var raw = new List<(byte, float, float, float)>();
			for (var i = 0; i < n; i++)
			{
				var interp = r.ReadByte();
				r.ReadByte();
				raw.Add((interp, r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
			}
			r.ReadUInt32();
			if (r.ReadUInt32() != n) return null;
			var keys = new List<Key>();
			for (var i = 0; i < n; i++) keys.Add(new Key(raw[i].Item1, raw[i].Item2, raw[i].Item3, raw[i].Item4, r.ReadUInt32()));
			return keys;
		}
		catch (EndOfStreamException) { return null; }
	}

	// --- just enough of the binary format: instances, parents, string / bool / enum properties

	private static Dictionary<int, Inst> Read(byte[] d)
	{
		var classes = new Dictionary<int, (string name, int[] refs)>();
		var all = new Dictionary<int, Inst>();
		for (var p = 32; p + 16 <= d.Length;)
		{
			var name = Encoding.ASCII.GetString(d, p, 4);
			var comp = BitConverter.ToInt32(d, p + 4);
			var raw = BitConverter.ToInt32(d, p + 8);
			if (comp != 0) throw new InvalidDataException("compressed chunk, patch first");
			var body = d.AsSpan(p + 16, raw);
			p += 16 + raw;
			if (name == "INST")
			{
				var idx = BitConverter.ToInt32(body);
				var ln = BitConverter.ToInt32(body[4..]);
				var cls = Encoding.ASCII.GetString(body.Slice(8, ln));
				var n = BitConverter.ToInt32(body[(9 + ln)..]);
				var ids = Refs(body.Slice(13 + ln, 4 * n), n);
				classes[idx] = (cls, ids);
				foreach (var r in ids) all[r] = new Inst { Class = cls, Ref = r };
			}
			else if (name == "PROP")
			{
				var idx = BitConverter.ToInt32(body);
				var ln = BitConverter.ToInt32(body[4..]);
				var prop = Encoding.ASCII.GetString(body.Slice(8, ln));
				var type = body[8 + ln];
				var v = body[(9 + ln)..];
				if (!classes.TryGetValue(idx, out var c)) continue;
				var n = c.refs.Length;
				switch (type)
				{
					case 0x01:
						for (int i = 0, q = 0; i < n; i++)
						{
							var l = BitConverter.ToInt32(v[q..]);
							all[c.refs[i]].Strings[prop] = v.Slice(q + 4, l).ToArray();
							q += 4 + l;
						}
						break;
					case 0x02:
						for (var i = 0; i < n; i++) all[c.refs[i]].Bools[prop] = v[i] != 0;
						break;
					case 0x12:
						for (var i = 0; i < n; i++) all[c.refs[i]].Enums[prop] = (uint)(v[i] << 24 | v[n + i] << 16 | v[2 * n + i] << 8 | v[3 * n + i]);
						break;
				}
			}
			else if (name == "PRNT")
			{
				var n = BitConverter.ToInt32(body[1..]);
				var kids = Refs(body.Slice(5, 4 * n), n);
				var parents = Refs(body.Slice(5 + 4 * n, 4 * n), n);
				for (var i = 0; i < n; i++)
					if (all.TryGetValue(kids[i], out var k)) k.Parent = parents[i];
			}
			else if (name == "END\0") break;
		}
		foreach (var i in all.Values)
			if (all.TryGetValue(i.Parent, out var par)) par.Children.Add(i);
		return all;
	}

	// referents: interleaved big-endian, zigzag, delta coded
	private static int[] Refs(ReadOnlySpan<byte> b, int n)
	{
		var outp = new int[n];
		var acc = 0;
		for (var i = 0; i < n; i++)
		{
			var v = (uint)(b[i] << 24 | b[n + i] << 16 | b[2 * n + i] << 8 | b[3 * n + i]);
			acc += (int)(v >> 1) ^ -(int)(v & 1);
			outp[i] = acc;
		}
		return outp;
	}
}
