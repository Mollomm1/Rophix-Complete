// lists every english string the panel shows and which locales miss them.
//   node tools/i18n-check.js            summary per locale
//   node tools/i18n-check.js --dump     writes tools/strings.json (all english strings)
//   node tools/i18n-check.js --missing  writes tools/missing/<locale>.json (untranslated, english as value)
// strings = t("...") literals + label tables (NAV, TOTALS, PERM ...) + server messages from the Admin controllers.
const fs = require("fs");
const path = require("path");

const root = path.join(__dirname, "..");
const src = path.join(root, "src");
const loc = path.join(src, "i18n", "locales");
const files = [];
(function walk(d) {
	for (const f of fs.readdirSync(d)) {
		const p = path.join(d, f);
		if (fs.statSync(p).isDirectory()) { if (f !== "locales") walk(p); }
		else if (f.endsWith(".js")) files.push(p);
	}
})(src);

const unq = s => JSON.parse('"' + s + '"');
const set = new Set();
const STR = String.raw`"((?:[^"\\\n]|\\.)*)"`;
const lit = new RegExp(STR, "g");
// tables that hold data, not ui text
const SKIP_TABLES = /^(export )?const (LOCALES|LOG_NAMES|ACCENTS|METRO_ACCENTS) /;
const uiText = s => /^[A-Z{(][\s\S]*[a-z]/.test(s) && !/^(F|DF|SF)(Flag|String|Int|Log)/.test(s) && !/^[A-Z][a-z]+[A-Z]\w*$/.test(s)
	&& !s.includes("://") && !/^Roblox\./.test(s) && !/^\w+:\w+$/.test(s) && !/[\s(:]$/.test(s);
for (const f of files) {
	const text = fs.readFileSync(f, "utf8");
	// t("...")
	for (const m of text.matchAll(new RegExp(String.raw`\bt\(\s*` + STR, "g"))) set.add(unq(m[1]));
	// label tables: every string literal on lines marked as ui text (label:, name:, title: or array rows of a // ui table)
	const lines = text.split("\n");
	let inTable = false;
	for (const line of lines) {
		if (/^(export )?const [A-Z_]+ = [\[{]/.test(line)) inTable = !SKIP_TABLES.test(line);
		else if (/^[}\]];/.test(line)) inTable = false;
		if (!inTable) continue;
		for (const m of line.matchAll(lit)) {
			const s = unq(m[1]);
			if (uiText(s)) set.add(s);
		}
	}
}
// server messages the panel passes through t()
const ctl = path.join(root, "..", "Roblox", "src", "services", "Roblox.Admin", "Controllers"); // panel lives in the backend repo now
for (const f of fs.readdirSync(ctl)) {
	const text = fs.readFileSync(path.join(ctl, f), "utf8");
	for (const m of text.matchAll(new RegExp(String.raw`(?:Bad|Missing|Forbidden|Err)\(\s*(?:\d+,\s*)?` + STR, "g"))) if (uiText(unq(m[1]))) set.add(unq(m[1]));
	for (const m of text.matchAll(new RegExp("message = " + STR, "g"))) if (uiText(unq(m[1]))) set.add(unq(m[1]));
}
["Owner", "Administrator", "Moderator", "Support", "Content"].forEach(r => set.add(r));

const all = [...set].filter(s => s.trim()).sort();
const locales = fs.existsSync(loc) ? fs.readdirSync(loc).filter(f => f.endsWith(".json")) : [];
if (process.argv.includes("--dump")) {
	fs.writeFileSync(path.join(__dirname, "strings.json"), JSON.stringify(all, null, 1));
	console.log(all.length + " strings -> tools/strings.json");
}
const placeholders = s => (s.match(/\{\w+\}/g) || []).sort().join();
let bad = 0;
for (const f of locales) {
	const d = JSON.parse(fs.readFileSync(path.join(loc, f), "utf8"));
	const missing = all.filter(s => !(s in d));
	const extra = Object.keys(d).filter(k => !set.has(k));
	const wrong = Object.keys(d).filter(k => set.has(k) && placeholders(k) !== placeholders(d[k]));
	bad += missing.length + wrong.length;
	console.log(f.padEnd(12) + " missing " + missing.length + "  unused " + extra.length + "  placeholder mismatch " + wrong.length + (wrong.length ? " (" + wrong.slice(0, 3).join(" | ") + ")" : ""));
	if (process.argv.includes("--missing")) {
		fs.mkdirSync(path.join(__dirname, "missing"), { recursive: true });
		fs.writeFileSync(path.join(__dirname, "missing", f), JSON.stringify(Object.fromEntries(missing.map(s => [s, s])), null, 1));
	}
}
console.log(all.length + " strings, " + locales.length + " locales");
process.exitCode = bad ? 1 : 0;
