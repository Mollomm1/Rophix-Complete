//   node tools/i18n/lint.js
const fs = require("fs");
const path = require("path");
const DIR = path.join(__dirname, "rophix");
const en = JSON.parse(fs.readFileSync(path.join(__dirname, "..", "..", "src", "i18n", "locales", "en_us.json"), "utf8"));
const ph = s => (s.match(/\{\w+(?=[},])/g) || []).sort().join(",");
let bad = 0;
for (const f of fs.readdirSync(DIR).filter(x => /\.json$/.test(x))) {
	let j;
	try { j = JSON.parse(fs.readFileSync(path.join(DIR, f), "utf8")); } catch (e) { console.log(f + ": " + e.message); bad++; continue; }
	const single = j._locale;
	const n = single ? 1 : j._locales.length;
	for (const k of Object.keys(j)) {
		if (k === "_locales" || k === "_locale") continue;
		const vals = single ? [j[k]] : j[k];
		const locs = single ? [single] : j._locales;
		const c = k.lastIndexOf(":");
		const e = (en[k.slice(0, c)] || {})[k.slice(c + 1)];
		if (vals.length !== n) { console.log(f + " " + k + ": " + j[k].length + " texts"); bad++; }
		if (e == null) { console.log(f + " " + k + ": not used by the site (or no english)"); continue; }
		vals.forEach((v, i) => { if (v != null && ph(v) !== ph(e)) { console.log(f + " " + k + " [" + locs[i] + "]: placeholders " + ph(v) + " vs " + ph(e)); bad++; } });
	}
}
console.log(bad ? bad + " problems" : "ok");
process.exitCode = bad ? 1 : 0;
