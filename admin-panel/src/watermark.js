// Screenshot watermark for the admin panel.
//
// A P x P tile (P = cells * cell px, in device pixels) repeats over the whole viewport and
// every tile carries the complete payload, the Rophix user id of the admin. Any crop that is
// at least P px on each side (30x50 / 50x30 and up) therefore holds one full period at some
// cyclic shift. Nothing is looked up to decode: the id comes straight out of the pixels.
//
// Payload: 32 bit user id + CRC-24, tail-biting convolutional code (K=7, rate 1/2, soft Viterbi),
// whitened and spread over the cells in a scrambled order, so text covering part of a crop
// only costs scattered bits. Each cell is a cell x cell block drawn white or black at alpha
// alpha/255, which puts the two states about `alpha` levels apart on any background:
// invisible on screen, but it survives JPEG once the crop is folded onto one tile and averaged.
//
// Decoding: luma, residual against the local background with content (text, borders) masked,
// fold mod P, pick the sub-cell phase by energy, then try every cyclic cell shift; the CRC picks
// the right one. Rescaled screenshots: the period comes from a 2D autocorrelation, refined by
// fold energy. Measured: crops of 150x100 and up decode through JPEG q60; 30x50 crops decode
// unless text leaves too little flat background in them.

const K = 7, G0 = 0o171, G1 = 0o133;
const UID_BITS = 32, CRC_BITS = 24, MSG_BITS = UID_BITS + CRC_BITS;
const CODED = MSG_BITS * 2; // tail-biting, no flush bits

function parity(x) { x ^= x >>> 16; x ^= x >>> 8; x ^= x >>> 4; x ^= x >>> 2; x ^= x >>> 1; return x & 1; }

// CRC-24/OpenPGP
function crc24(bits) {
	let c = 0xb704ce;
	for (const b of bits) { const top = ((c >>> 23) & 1) ^ b; c = (c << 1) & 0xffffff; if (top) c ^= 0x864cfb; }
	return c;
}

function toBits(v, n) { const out = []; for (let i = n - 1; i >= 0; i--) out.push(Math.floor(v / 2 ** i) % 2); return out; }
function fromBits(b) { let v = 0; for (const x of b) v = v * 2 + x; return v; }

function rng(seed) {
	let s = seed >>> 0;
	return () => { s = (s + 0x6d2b79f5) >>> 0; let t = s; t = Math.imul(t ^ (t >>> 15), t | 1); t ^= t + Math.imul(t ^ (t >>> 7), t | 61); return ((t ^ (t >>> 14)) >>> 0) / 4294967296; };
}

function encode(uid) {
	const data = toBits(uid >>> 0, UID_BITS);
	const msg = data.concat(toBits(crc24(data), CRC_BITS));
	// tail-biting: the register starts out holding the last K-1 message bits
	let sr = 0;
	for (let i = MSG_BITS - (K - 1); i < MSG_BITS; i++) sr = (sr << 1) | msg[i];
	const out = [];
	for (const b of msg) { sr = ((sr << 1) | b) & 0x7f; out.push(parity(sr & G0), parity(sr & G1)); }
	return out;
}

// wrap-around soft Viterbi for the tail-biting code: run three laps from an unknown start,
// keep the middle lap. llr[i] > 0 means coded bit i is likely 0.
const VS = 1 << (K - 1), LAPS = 3, V_STEPS = MSG_BITS * LAPS;
const OUT0 = new Uint8Array(128), OUT1 = new Uint8Array(128);
for (let reg = 0; reg < 128; reg++) { OUT0[reg] = parity(reg & G0); OUT1[reg] = parity(reg & G1); }
const V_PREV = new Uint8Array(V_STEPS * VS);
const V_A = new Float64Array(VS), V_B = new Float64Array(VS);
function viterbi(llr) {
	let pm = V_A, nm = V_B;
	pm.fill(0);
	for (let t = 0; t < V_STEPS; t++) {
		const k = (t % MSG_BITS) * 2, a = llr[k], b = llr[k + 1];
		nm.fill(-1e18);
		for (let s = 0; s < VS; s++) {
			const p = pm[s];
			for (let bit = 0; bit < 2; bit++) {
				const reg = ((s << 1) | bit) & 0x7f, ns = reg & (VS - 1);
				const m = p + (OUT0[reg] ? -a : a) + (OUT1[reg] ? -b : b);
				if (m > nm[ns]) { nm[ns] = m; V_PREV[t * VS + ns] = s; }
			}
		}
		const x = pm; pm = nm; nm = x;
	}
	let s = 0;
	for (let i = 1; i < VS; i++) if (pm[i] > pm[s]) s = i;
	const bits = new Array(MSG_BITS);
	for (let t = V_STEPS - 1; t >= MSG_BITS; t--) {
		if (t < MSG_BITS * 2) bits[t - MSG_BITS] = s & 1;
		s = V_PREV[t * VS + s];
	}
	return bits;
}

function luma(img) {
	const { width: w, height: h, data } = img, g = new Float32Array(w * h);
	for (let i = 0, j = 0; i < g.length; i++, j += 4) g[i] = 0.299 * data[j] + 0.587 * data[j + 1] + 0.114 * data[j + 2];
	return g;
}

export function makeCodec({ cell = 3, cells = 10, alpha = 4, seed = 0x52504858 } = {}) {
	const P = cell * cells, N = cells * cells;
	const R = rng(seed);
	const WHITEN = Array.from({ length: N }, () => (R() < 0.5 ? 1 : 0));
	// cell i carries coded bit MAP[i]; with fewer cells than coded bits the code gets punctured evenly
	const order = Array.from({ length: N }, (_, i) => i);
	for (let i = N - 1; i > 0; i--) { const j = Math.floor(R() * (i + 1)); [order[i], order[j]] = [order[j], order[i]]; }
	const MAP = new Array(N);
	order.forEach((c, k) => { MAP[c] = N >= CODED ? k % CODED : Math.floor(k * CODED / N); });

	// P*P array of 0/1, row major: 1 = white overlay, 0 = black overlay
	function tileBits(uid) {
		const coded = encode(uid), tile = new Uint8Array(P * P);
		for (let cy = 0; cy < cells; cy++) for (let cx = 0; cx < cells; cx++) {
			const i = cy * cells + cx, v = coded[MAP[i]] ^ WHITEN[i];
			for (let y = 0; y < cell; y++) for (let x = 0; x < cell; x++) tile[(cy * cell + y) * P + cx * cell + x] = v;
		}
		return tile;
	}

	// residual against the local background. Content (text, icons, borders) is masked out with a
	// margin and left out of the background estimate too, so only the flat parts of the
	// screenshot, where the pattern sits on its own, are counted.
	function residual(g, w, h, r = 3) {
		const lim = alpha * 2 + 4;
		const integ = (val) => {
			const W = w + 1, I = new Float64Array(W * (h + 1));
			for (let y = 0; y < h; y++) { let row = 0; for (let x = 0; x < w; x++) { row += val(y * w + x); I[(y + 1) * W + x + 1] = I[y * W + x + 1] + row; } }
			return (x, y, r) => { const x0 = Math.max(0, x - r), y0 = Math.max(0, y - r), x1 = Math.min(w, x + r + 1), y1 = Math.min(h, y + r + 1); return [I[y1 * W + x1] - I[y0 * W + x1] - I[y1 * W + x0] + I[y0 * W + x0], (x1 - x0) * (y1 - y0)]; };
		};
		// pass 1: anything far from its local mean is content (window ~2 cells wide)
		const G = integ(i => g[i]), hit = new Uint8Array(w * h);
		for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
			const [s, n] = G(x, y, r), d = g[y * w + x] - s / n;
			if (d > lim || d < -lim) hit[y * w + x] = 1;
		}
		// grow the mask by 2px (antialiasing, JPEG ringing around glyphs)
		const Hm = integ(i => hit[i]), mask = new Uint8Array(w * h);
		for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) if (Hm(x, y, 2)[0] > 0) mask[y * w + x] = 1;
		// pass 2: background = mean of the unmasked pixels in the window
		const GS = integ(i => (mask[i] ? 0 : g[i])), GN = integ(i => (mask[i] ? 0 : 1));
		const d = new Float32Array(w * h), ok = new Uint8Array(w * h);
		for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
			const i = y * w + x;
			if (mask[i]) continue;
			const [n, area] = GN(x, y, r);
			if (n < area * 0.4) continue;
			d[i] = g[i] - GS(x, y, r)[0] / n; ok[i] = 1;
		}
		return { d, ok, w, h };
	}

	// fold the residual onto one P x P tile, with the pattern drawn at s screenshot px per tile px
	function fold({ d, ok, w, h }, s) {
		const acc = new Float64Array(P * P), cnt = new Float64Array(P * P), Ps = P * s;
		const col = new Int32Array(w);
		for (let x = 0; x < w; x++) col[x] = Math.min(P - 1, Math.floor(((x + 0.5) % Ps) / s));
		for (let y = 0; y < h; y++) {
			const row = Math.min(P - 1, Math.floor(((y + 0.5) % Ps) / s)) * P;
			for (let x = 0, i = y * w; x < w; x++, i++) if (ok[i]) { acc[row + col[x]] += d[i]; cnt[row + col[x]]++; }
		}
		let used = 0;
		for (let k = 0; k < acc.length; k++) if (cnt[k]) { acc[k] /= cnt[k]; used++; }
		return { f: acc, coverage: used / (P * P) };
	}

	// cell sums at the sub-cell phase that collects the most energy (= the one lined up with the cells)
	function cellsOf(f) {
		let S = null, E = -1;
		for (let oy = 0; oy < cell; oy++) for (let ox = 0; ox < cell; ox++) {
			const T = new Float64Array(N);
			let e = 0;
			for (let cy = 0; cy < cells; cy++) for (let cx = 0; cx < cells; cx++) {
				let v = 0;
				for (let y = 0; y < cell; y++) for (let x = 0; x < cell; x++) v += f[((cy * cell + y + oy) % P) * P + (cx * cell + x + ox) % P];
				T[cy * cells + cx] = v; e += v * v;
			}
			if (e > E) { E = e; S = T; }
		}
		return { S, E };
	}

	function tryShift(S, dx, dy) {
		const llr = new Float64Array(CODED);
		for (let cy = 0; cy < cells; cy++) for (let cx = 0; cx < cells; cx++) {
			const i = cy * cells + cx, v = S[((cy + dy) % cells) * cells + (cx + dx) % cells];
			llr[MAP[i]] += WHITEN[i] ? v : -v; // white (1) means a negative llr
		}
		const bits = viterbi(llr);
		const data = bits.slice(0, UID_BITS);
		if (crc24(data) !== fromBits(bits.slice(UID_BITS))) return null;
		const uid = fromBits(data), re = encode(uid);
		let agree = 0, abs = 0;
		for (let cy = 0; cy < cells; cy++) for (let cx = 0; cx < cells; cx++) {
			const i = cy * cells + cx, v = S[((cy + dy) % cells) * cells + (cx + dx) % cells];
			agree += (re[MAP[i]] ^ WHITEN[i]) ? v : -v; abs += Math.abs(v);
		}
		// share of the received cell energy that agrees with the decoded codeword, 1 = perfect
		return { uid, confidence: abs ? agree / abs : 0 };
	}

	// every cyclic cell shift is tried once; the CRC picks the right one (false match odds cells^2 / 2^24)
	function decodeAt(res, s) {
		const { f, coverage } = fold(res, s);
		if (coverage < 0.5) return null;
		const { S } = cellsOf(f);
		let best = null;
		for (let dy = 0; dy < cells; dy++) for (let dx = 0; dx < cells; dx++) {
			const r = tryShift(S, dx, dy);
			if (r && (!best || r.confidence > best.confidence)) best = r;
		}
		return best && { ...best, coverage, scale: Math.round(s * 1000) / 1000 };
	}

	// rescaled screenshot: the tile period from a 2D autocorrelation (both axes must agree, which
	// ignores row/column rhythm of the page itself), then refined by fold energy
	function estimateScales(res) {
		const { d, ok, w, h } = res;
		const ox = Math.max(0, (w >> 1) - 256), oy = Math.max(0, (h >> 1) - 256), ww = Math.min(w, 512), hh = Math.min(h, 512);
		const v = (x, y) => (ok[(oy + y) * w + ox + x] ? d[(oy + y) * w + ox + x] : 0);
		const score = [];
		for (let L = Math.floor(P * 0.45); L <= Math.min(Math.floor(Math.min(ww, hh) / 2), P * 3.2); L++) {
			let sx = 0, sy = 0;
			for (let y = 0; y < hh; y += 2) for (let x = 0; x + L < ww; x++) sx += v(x, y) * v(x + L, y);
			for (let y = 0; y + L < hh; y++) for (let x = 0; x < ww; x += 2) sy += v(x, y) * v(x, y + L);
			score.push([L, Math.min(sx / (ww - L), sy / (hh - L))]);
		}
		if (!score.length) return [];
		const top = Math.max(...score.map(x => x[1]));
		if (top <= 0) return [];
		// the fundamental is the smallest strong lag; its multiples peak as well
		const peaks = score.filter(([, s], i) => s > top * 0.5 && (i === 0 || s >= score[i - 1][1]) && (i === score.length - 1 || s >= score[i + 1][1]));
		return peaks.slice(0, 2).map(([L]) => L / P).filter(s => Math.abs(s - 1) > 0.01);
	}

	// img: ImageData-like { width, height, data: RGBA }. Returns { uid, confidence, coverage, scale } or null.
	function decode(img) {
		if (img.width < P || img.height < P) return null;
		const g1 = luma(img), res = residual(g1, img.width, img.height);
		const r = decodeAt(res, 1);
		if (r || Math.min(img.width, img.height) < P * 3) return r;
		const g = g1;
		for (const coarse of estimateScales(res)) {
			// residual window follows the cell size; then refine the scale by fold energy
			const rs = residual(g, img.width, img.height, Math.max(2, Math.round(3 * coarse)));
			let bs = coarse, bE = -1;
			for (let s = coarse - 1 / P; s <= coarse + 1 / P; s += 0.0015) {
				const { E } = cellsOf(fold(rs, s).f);
				if (E > bE) { bE = E; bs = s; }
			}
			const x = decodeAt(rs, bs);
			if (x) return x;
		}
		return null;
	}

	return { P, cell, cells, alpha, tileBits, decode };
}

export const watermark = makeCodec();
