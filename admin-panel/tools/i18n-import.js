// tools/tr/<locale>.txt ("index|translation" per line, index into tools/strings.json) -> src/i18n/locales/<locale>.json
// fails on a missing index, a duplicate, or a translation whose {placeholders} differ from the english.
//   node tools/i18n-import.js            all locales
//   node tools/i18n-import.js de_de      one
const fs = require("fs");
const path = require("path");

const strings = require("./strings.json");
const dir = path.join(__dirname, "tr");
const out = path.join(__dirname, "..", "src", "i18n", "locales");
fs.mkdirSync(out, { recursive: true });
const only = process.argv[2];
const ph = s => (s.match(/\{\w+\}/g) || []).sort().join();
let failed = false;

for (const f of fs.readdirSync(dir).filter(f => f.endsWith(".txt"))) {
	const code = f.slice(0, -4);
	if (only && code !== only) continue;
	const map = {};
	const seen = new Set();
	const errors = [];
	fs.readFileSync(path.join(dir, f), "utf8").split(/\r?\n/).forEach((line, n) => {
		if (!line.trim()) return;
		const m = /^(\d+)\|(.*)$/.exec(line);
		if (!m) { errors.push("line " + (n + 1) + ": no index"); return; }
		const i = Number(m[1]);
		const en = strings[i];
		if (en === undefined) { errors.push("line " + (n + 1) + ": index " + i + " out of range"); return; }
		if (seen.has(i)) errors.push("index " + i + " twice");
		seen.add(i);
		const tr = m[2].trim();
		if (ph(tr) !== ph(en)) errors.push(i + " placeholders: \"" + en + "\" -> \"" + tr + "\"");
		map[en] = tr;
	});
	const missing = strings.map((s, i) => i).filter(i => !seen.has(i));
	if (missing.length) errors.push("missing " + missing.length + ": " + missing.slice(0, 20).join(","));
	if (errors.length) { failed = true; console.log(code + ":\n  " + errors.slice(0, 30).join("\n  ")); continue; }
	fs.writeFileSync(path.join(out, code + ".json"), JSON.stringify(map));
	console.log(code + ": " + Object.keys(map).length + " ok");
}
process.exitCode = failed ? 1 : 0;
