// builds src/i18n/locales/<locale>.json with only the keys the site uses (any "Namespace.Name:Key" string literal in src)
//   node tools/i18n/build.js        (runs before every npm run build)
const fs = require("fs");
const path = require("path");

const ROOT = path.join(__dirname, "..", "..");
const SRC = path.join(ROOT, "src");
const OUT = path.join(SRC, "i18n", "locales");
const DATA = __dirname;
const LOCALES = ["en_us", "es_es", "fr_fr", "de_de", "pt_br", "it_it", "ko_kr", "ja_jp", "zh_cn", "zh_tw", "id_id", "ru_ru", "tr_tr", "th_th", "pl_pl", "vi_vn", "sk_sk", "ro_ro", "mt_mt", "hu_hu"];

function readJson(p, fallback) {
	try { return JSON.parse(fs.readFileSync(p, "utf8")); } catch (e) { return fallback; }
}

function walk(dir, out) {
	for (const f of fs.readdirSync(dir)) {
		const p = path.join(dir, f);
		if (fs.statSync(p).isDirectory()) { if (p !== OUT && f !== "assets") walk(p, out); }
		else if (/\.jsx?$/.test(f)) out.push(p);
	}
	return out;
}

// every "Feature.GameDetails:Label.Playing" style literal
const KEY = /["'`]([A-Z][A-Za-z0-9]*(?:\.[A-Za-z0-9]+)+):([A-Za-z0-9_.]+)["'`]/g;
// "Feature.Avatar:*" (code builds the key at runtime): the whole namespace from site_en.json / rophix.json
const WHOLE = /["'`]([A-Z][A-Za-z0-9]*(?:\.[A-Za-z0-9]+)+):\*["'`]/g;
const siteEn = readJson(path.join(DATA, "site_en.json"), {});
const used = {};
for (const f of walk(SRC, [])) {
	// i18n/index.js documents T("Feature.X:Label.Y") with made-up keys: drop comment lines there only. elsewhere
	// comments carry the "Feature.Avatar:*" style namespace markers
	let text = fs.readFileSync(f, "utf8");
	if (path.dirname(f) === path.join(SRC, "i18n")) text = text.replace(/^\s*\/\/.*$/gm, "");
	let m;
	while ((m = KEY.exec(text))) if (!/\.$/.test(m[2])) (used[m[1]] = used[m[1]] || {})[m[2]] = true; // "Ns:Label.Type." + k prefixes are covered by "Ns:*"
	while ((m = WHOLE.exec(text))) for (const k of Object.keys(siteEn[m[1]] || {})) (used[m[1]] = used[m[1]] || {})[k] = true;
}

const rophix = {};
const OWN = path.join(DATA, "rophix");
for (const f of fs.existsSync(OWN) ? fs.readdirSync(OWN).filter(x => /\.json$/.test(x)).sort() : []) {
	const j = readJson(path.join(OWN, f), {});
	const order = j._locales || [];
	const single = j._locale;
	for (const full of Object.keys(j)) {
		if (full === "_locales" || full === "_locale") continue;
		const c = full.lastIndexOf(":");
		const ns = full.slice(0, c), k = full.slice(c + 1);
		const row = ((rophix[ns] = rophix[ns] || {})[k] = rophix[ns][k] || {});
		if (single) { if (j[full] != null) row[single] = j[full]; continue; }
		j[full].forEach((v, i) => { if (v != null && order[i]) row[order[i]] = v; });
	}
}
const en2021 = readJson(path.join(DATA, "roblox", "en_2021.json"), {});
const live = {};
for (const l of LOCALES) live[l] = readJson(path.join(DATA, "roblox", l + ".json"), {});

const get = (o, ns, k) => (o[ns] && o[ns][k] != null ? o[ns][k] : null);
// visible text says Rophix / Rophux. keys and {placeholders} keep their names. disclaimers ("not affiliated with
// Roblox", "never asks for your real Roblox login", trademark notices) name the real company on purpose: a key whose
// english text reads like one keeps Roblox in every language
const DISCLAIMER = /Roblox Corporation|affiliat|phishing|trademark|real Roblox|not Roblox/i;
const enText = (ns, k) => get(siteEn, ns, k) || (rophix[ns] && rophix[ns][k] ? rophix[ns][k].en_us : null) || get(en2021, ns, k) || get(live.en_us, ns, k);
function rebrand(v, ns, k) {
	if (typeof v !== "string" || DISCLAIMER.test(v) || DISCLAIMER.test(enText(ns, k) || "")) return v;
	return v
		.replace(/RobloxPlayer(Beta)?\.exe/g, "RophixPlayerLauncher.exe")
		.replace(/(^|[^{A-Za-z])ROBLOX/g, "$1ROPHIX").replace(/(^|[^{A-Za-z])Roblo(x|k)/g, "$1Rophix")
		.replace(/(^|[^{A-Za-z])ROBUX/g, "$1ROPHUX").replace(/(^|[^{A-Za-z])Robux/g, "$1Rophux");
}
const missing = {};
const noEnglish = [];
fs.mkdirSync(OUT, { recursive: true });
for (const l of LOCALES) {
	const out = {};
	let count = 0;
	for (const ns of Object.keys(used).sort()) {
		for (const k of Object.keys(used[ns]).sort()) {
			const own = rophix[ns] && rophix[ns][k] ? rophix[ns][k][l] : undefined;
			const v = l === "en_us"
				? get(siteEn, ns, k) || own || get(en2021, ns, k) || get(live.en_us, ns, k)
				: own != null ? own : get(live[l], ns, k);
			if (v == null) {
				if (l === "en_us") noEnglish.push(ns + ":" + k);
				else (missing[l] = missing[l] || []).push(ns + ":" + k);
				continue;
			}
			(out[ns] = out[ns] || {})[k] = rebrand(v, ns, k);
			count++;
		}
	}
	fs.writeFileSync(path.join(OUT, l + ".json"), JSON.stringify(out));
	console.log("i18n " + l + ": " + count + " strings" + (missing[l] ? ", " + missing[l].length + " missing (english fallback)" : ""));
}
fs.writeFileSync(path.join(DATA, "missing.json"), JSON.stringify(missing, null, 1));
if (noEnglish.length) {
	console.error("i18n: no english for " + noEnglish.length + " keys:\n  " + noEnglish.join("\n  "));
	process.exitCode = 1;
}
