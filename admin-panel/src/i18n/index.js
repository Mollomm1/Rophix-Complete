// panel strings: the english text is the key, other languages map it (i18n/locales/<code>.json, loaded before the first render).
//   t("User search")                     plain
//   t("Granted asset {id} to {name}.", { id, name })
// tools/i18n-check.js lists every t("...") literal a locale is missing. Keep sentences whole, never glue fragments.

// languages with a tools/tr/<code>.txt translation; add a line here when one is added
export const LOCALES = [
	{ code: "en_us", name: "English", bcp47: "en-US" },
	{ code: "es_es", name: "Español", bcp47: "es-ES" },
	{ code: "fr_fr", name: "Français", bcp47: "fr-FR" },
	{ code: "de_de", name: "Deutsch", bcp47: "de-DE" },
	{ code: "pt_br", name: "Português (Brasil)", bcp47: "pt-BR" },
	{ code: "it_it", name: "Italiano", bcp47: "it-IT" },
	{ code: "ru_ru", name: "Русский", bcp47: "ru-RU" },
];

let current = "en_us";
let strings = {};
let clock = "24h";

export const locale = () => current;
export const bcp47 = () => (LOCALES.find(l => l.code === current) || LOCALES[0]).bcp47;
export function setClock(c) { clock = c === "12h" ? "12h" : "24h"; }

function readCookie(name) {
	const m = document.cookie.match(new RegExp("(?:^|; )" + name + "=([^;]*)"));
	return m ? decodeURIComponent(m[1]) : null;
}

// preference, else the language picked on the site (RBXLocale cookie), else english
export function pickLocale(pref) {
	const want = pref || readCookie("RBXLocale");
	return LOCALES.some(l => l.code === want) ? want : "en_us";
}

export async function loadLocale(code) {
	current = LOCALES.some(l => l.code === code) ? code : "en_us";
	strings = {};
	document.documentElement.lang = bcp47();
	if (current === "en_us") return;
	try {
		const r = await fetch("/i18n/" + current + ".json?v=" + (window.__ADMIN_BUILD__ || ""));
		if (r.ok) strings = await r.json();
	} catch (e) { /* english it is */ }
}

// {name} placeholders; values may be strings, numbers or react nodes
export function t(text, params) {
	const s = strings[text] || text;
	if (!params) return s;
	if (!Object.values(params).some(v => v !== null && typeof v === "object")) {
		return s.replace(/\{(\w+)\}/g, (m, k) => (k in params ? String(params[k]) : m));
	}
	const out = [];
	let last = 0;
	s.replace(/\{(\w+)\}/g, (m, k, at) => {
		out.push(s.slice(last, at));
		out.push(k in params ? params[k] : m);
		last = at + m.length;
		return m;
	});
	out.push(s.slice(last));
	return out;
}

// --- formatting in the panel language

export const num = n => (n === null || n === undefined ? "" : Number(n).toLocaleString(bcp47()));

export function bytes(n) {
	if (n === null || n === undefined) return "";
	const units = ["B", "KB", "MB", "GB", "TB"];
	let i = 0;
	let v = Number(n);
	while (v >= 1024 && i < units.length - 1) { v /= 1024; i++; }
	return v.toLocaleString(bcp47(), { maximumFractionDigits: i ? 1 : 0 }) + " " + units[i];
}

// server times are utc, with or without the Z
function parse(d) {
	if (!d) return null;
	if (d instanceof Date) return d;
	const s = String(d);
	return new Date(/[zZ]|[+-]\d\d:\d\d$/.test(s) ? s : s + "Z");
}

export function date(d) {
	const x = parse(d);
	return x ? x.toLocaleDateString(bcp47(), { year: "numeric", month: "short", day: "numeric" }) : "";
}

export function dateTime(d) {
	const x = parse(d);
	if (!x) return "";
	return x.toLocaleString(bcp47(), { year: "numeric", month: "short", day: "numeric", hour: "2-digit", minute: "2-digit", hour12: clock === "12h" });
}

export function time(d) {
	const x = parse(d);
	return x ? x.toLocaleTimeString(bcp47(), { hour: "2-digit", minute: "2-digit", second: "2-digit", hour12: clock === "12h" }) : "";
}

export function ago(d) {
	const x = parse(d);
	if (!x) return "";
	const s = Math.round((Date.now() - x.getTime()) / 1000);
	const rtf = new Intl.RelativeTimeFormat(bcp47(), { numeric: "auto" });
	if (Math.abs(s) < 60) return rtf.format(-s, "second");
	if (Math.abs(s) < 3600) return rtf.format(-Math.round(s / 60), "minute");
	if (Math.abs(s) < 86400) return rtf.format(-Math.round(s / 3600), "hour");
	if (Math.abs(s) < 86400 * 30) return rtf.format(-Math.round(s / 86400), "day");
	return date(x);
}

export const robux = n => "R$ " + num(n || 0);
// R$ 1.3M for tiles, the full number goes in the tooltip
export const compactRobux = n => "R$ " + Number(n || 0).toLocaleString(bcp47(), { notation: "compact", maximumFractionDigits: 1 });
