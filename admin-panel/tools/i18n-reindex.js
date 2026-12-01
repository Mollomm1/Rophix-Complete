// after `node tools/i18n-check.js --dump` changed tools/strings.json, rewrite tools/tr/<locale>.txt with the new indices
// from the current src/i18n/locales/<locale>.json, and list the strings each locale still needs (tools/missing/<locale>.txt,
// "index|english"). Translate those lines, append them to tools/tr/<locale>.txt, then run tools/i18n-import.js.
const fs = require("fs");
const path = require("path");

const strings = require("./strings.json");
const loc = path.join(__dirname, "..", "src", "i18n", "locales");
const tr = path.join(__dirname, "tr");
const miss = path.join(__dirname, "missing");
fs.mkdirSync(miss, { recursive: true });

for (const f of fs.readdirSync(loc).filter(f => f.endsWith(".json"))) {
	const code = f.slice(0, -5);
	const map = JSON.parse(fs.readFileSync(path.join(loc, f), "utf8"));
	const have = [], need = [];
	strings.forEach((s, i) => (s in map ? have.push(i + "|" + map[s]) : need.push(i + "|" + s)));
	fs.writeFileSync(path.join(tr, code + ".txt"), have.join("\n") + "\n");
	fs.writeFileSync(path.join(miss, code + ".txt"), need.join("\n") + (need.length ? "\n" : ""));
	console.log(code + ": " + have.length + " kept, " + need.length + " to translate");
}
