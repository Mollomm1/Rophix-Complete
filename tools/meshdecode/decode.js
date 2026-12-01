// draco (roblox COREMESH v2) -> raw arrays for the importer's MeshConverter
// usage: node decode.js in.drc out.bin   out: u32 verts, u32 faces, then per vertex pos3 nrm3 uv2 (f32) rgba (u32), then faces u32*3
const fs = require("fs");
const draco3d = require("draco3d");

(async () => {
	const [inp, out] = process.argv.slice(2);
	const buf = new Uint8Array(fs.readFileSync(inp));
	const m = await draco3d.createDecoderModule({});
	const decoder = new m.Decoder();
	const db = new m.DecoderBuffer();
	db.Init(buf, buf.length);
	if (decoder.GetEncodedGeometryType(db) !== m.TRIANGULAR_MESH) throw new Error("not a triangular mesh");
	const mesh = new m.Mesh();
	const st = decoder.DecodeBufferToMesh(db, mesh);
	if (!st.ok() || mesh.ptr === 0) throw new Error("decode failed: " + st.error_msg());

	const nv = mesh.num_points(), nf = mesh.num_faces();
	// roblox keeps normals in a generic 3 float attribute, not NORMAL
	const genericFloat3 = () => {
		for (let i = 0; i < mesh.num_attributes(); i++) {
			const a = decoder.GetAttribute(mesh, i);
			if (a.attribute_type() === m.GENERIC && a.num_components() === 3 && a.data_type() === m.DT_FLOAT32) return i;
		}
		return -1;
	};
	const read = (type, comps) => {
		let id = decoder.GetAttributeId(mesh, type);
		if (id < 0 && type === m.NORMAL) id = genericFloat3();
		if (id < 0) return null;
		const attr = decoder.GetAttribute(mesh, id);
		const arr = new m.DracoFloat32Array();
		decoder.GetAttributeFloatForAllPoints(mesh, attr, arr);
		const n = attr.num_components();
		const outArr = new Float32Array(nv * comps);
		for (let i = 0; i < nv; i++) for (let c = 0; c < comps; c++) outArr[i * comps + c] = c < n ? arr.GetValue(i * n + c) : 0;
		m.destroy(arr);
		return outArr;
	};
	if (process.env.MESH_INFO) {
		for (let i = 0; i < mesh.num_attributes(); i++) {
			const a = decoder.GetAttribute(mesh, i);
			console.error("attr", i, "type", a.attribute_type(), "comps", a.num_components(), "dt", a.data_type());
		}
	}
	const pos = read(m.POSITION, 3), nrm = read(m.NORMAL, 3), uv = read(m.TEX_COORD, 2), col = read(m.COLOR, 4);
	if (!pos) throw new Error("no positions");

	const outBuf = Buffer.alloc(8 + nv * 36 + nf * 12);
	let o = 0;
	outBuf.writeUInt32LE(nv, o); o += 4;
	outBuf.writeUInt32LE(nf, o); o += 4;
	for (let i = 0; i < nv; i++) {
		for (let c = 0; c < 3; c++) { outBuf.writeFloatLE(pos[i * 3 + c], o); o += 4; }
		for (let c = 0; c < 3; c++) { outBuf.writeFloatLE(nrm ? nrm[i * 3 + c] : 0, o); o += 4; }
		for (let c = 0; c < 2; c++) { outBuf.writeFloatLE(uv ? uv[i * 2 + c] : 0, o); o += 4; }
		// colors come back 0-255 (u8 attr read as float) or 0-1, default opaque white
		let rgba = 0xFFFFFFFF;
		if (col) {
			const k = col[i * 4] > 1 || col[i * 4 + 1] > 1 || col[i * 4 + 2] > 1 ? 1 : 255;
			const b = j => Math.max(0, Math.min(255, Math.round(col[i * 4 + j] * k)));
			rgba = ((b(3) << 24) | (b(2) << 16) | (b(1) << 8) | b(0)) >>> 0;
		}
		outBuf.writeUInt32LE(rgba, o); o += 4;
	}
	const ia = new m.DracoInt32Array();
	for (let f = 0; f < nf; f++) {
		decoder.GetFaceFromMesh(mesh, f, ia);
		for (let c = 0; c < 3; c++) { outBuf.writeUInt32LE(ia.GetValue(c), o); o += 4; }
	}
	m.destroy(ia); m.destroy(mesh); m.destroy(db); m.destroy(decoder);
	fs.writeFileSync(out, outBuf);
	console.log(nv + " " + nf);
})().catch(e => { console.error(e.message); process.exit(1); });
