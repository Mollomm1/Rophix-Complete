import React from "react";
import en from "./locales/en_us.json";

//   T("Feature.GameDetails:Label.Playing")
//   T("Feature.Item:Label.ByCreator", { creator: name })        params can be react nodes
//   T("Feature.X:Label.Y", { link: text => <a>{text}</a> })     {linkStart}..{linkEnd} pairs

export const SITE_NAME = "ROPHIX";

export const LOCALES = [
	{ code: "en_us", name: "English", bcp47: "en-US" },
	{ code: "es_es", name: "Español", bcp47: "es-ES" },
	{ code: "fr_fr", name: "Français", bcp47: "fr-FR" },
	{ code: "de_de", name: "Deutsch", bcp47: "de-DE" },
	{ code: "pt_br", name: "Português (Brasil)", bcp47: "pt-BR" },
	{ code: "it_it", name: "Italiano", bcp47: "it-IT" },
	{ code: "ko_kr", name: "한국어", bcp47: "ko-KR" },
	{ code: "ja_jp", name: "日本語", bcp47: "ja-JP" },
	{ code: "zh_cn", name: "简体中文", bcp47: "zh-CN" },
	{ code: "zh_tw", name: "繁體中文", bcp47: "zh-TW" },
	{ code: "id_id", name: "Bahasa Indonesia", bcp47: "id-ID" },
	{ code: "ru_ru", name: "Русский", bcp47: "ru-RU" },
	{ code: "tr_tr", name: "Türkçe", bcp47: "tr-TR" },
	{ code: "th_th", name: "ภาษาไทย", bcp47: "th-TH" },
	{ code: "pl_pl", name: "Polski", bcp47: "pl-PL" },
	{ code: "vi_vn", name: "Tiếng Việt", bcp47: "vi-VN" },
	{ code: "sk_sk", name: "Slovenčina", bcp47: "sk-SK" },
	{ code: "ro_ro", name: "Română", bcp47: "ro-RO" },
	{ code: "mt_mt", name: "Malti", bcp47: "mt-MT" },
	{ code: "hu_hu", name: "Magyar", bcp47: "hu-HU" },
];
const CODES = LOCALES.map(l => l.code);
const STORE = "rophix-locale";

let current = "en_us";
let res = en;

function info() {
	return LOCALES.find(l => l.code === current) || LOCALES[0];
}

function guess() {
	const langs = (typeof navigator !== "undefined" && (navigator.languages || [navigator.language || navigator.userLanguage])) || [];
	for (let i = 0; i < langs.length; i++) {
		const l = (langs[i] || "").toLowerCase();
		if (!l) continue;
		if (l.indexOf("zh") === 0) return /tw|hk|mo|hant/.test(l) ? "zh_tw" : "zh_cn";
		const hit = LOCALES.find(x => x.code.split("_")[0] === l.split("-")[0]);
		if (hit) return hit.code;
	}
	return "en_us";
}

function readCookie(name) {
	const m = document.cookie.match(new RegExp("(?:^|; )" + name + "=([^;]*)"));
	return m ? decodeURIComponent(m[1]) : null;
}

function rootDomain() {
	const h = location.hostname;
	return h.indexOf(".") === -1 ? "" : "; domain=." + h.split(".").slice(-2).join(".");
}

export function pickLocale() {
	let v = null;
	try { v = window.localStorage.getItem(STORE); } catch (e) { /* private mode */ }
	v = v || readCookie("RBXLocale");
	return CODES.indexOf(v) !== -1 ? v : guess();
}

export function loadLocale(code) {
	current = CODES.indexOf(code) !== -1 ? code : pickLocale();
	try { document.documentElement.setAttribute("lang", info().bcp47.split("-")[0]); } catch (e) { /* no dom */ }
	try { if (readCookie("RBXLocale") !== current) document.cookie = "RBXLocale=" + current + "; path=/; max-age=31536000" + rootDomain(); } catch (e) { /* no dom */ }
	if (current === "en_us") { res = en; return Promise.resolve(current); }
	return import(/* webpackChunkName: "i18n-[request]" */ `./locales/${current}.json`)
		.then(m => { res = m.default || m; return current; })
		.catch(() => { current = "en_us"; res = en; return current; });
}

export function setLocale(code, persist) {
	if (CODES.indexOf(code) === -1) return;
	try { window.localStorage.setItem(STORE, code); } catch (e) { /* private mode */ }
	document.cookie = "RBXLocale=" + code + "; path=/; max-age=31536000" + rootDomain();
	Promise.resolve(persist ? persist(code) : null).catch(() => null).then(() => window.location.reload());
}

export function getLocale() {
	return info();
}

// ---- formatting ----
export function formatNumber(n) {
	try { return Number(n).toLocaleString(info().bcp47); } catch (e) { return String(n); }
}

export function formatDate(d, opts) {
	const x = new Date(d);
	if (isNaN(x)) return "";
	try { return x.toLocaleDateString(info().bcp47, opts || { month: "short", day: "numeric", year: "numeric" }); } catch (e) { return x.toDateString(); }
}

// "5 minutes ago" in the site language, older than a week falls back to the date
export function formatRelative(d) {
	const x = new Date(d);
	if (isNaN(x)) return "";
	const sec = Math.round((x.getTime() - Date.now()) / 1000);
	const abs = Math.abs(sec);
	if (abs >= 7 * 86400 || typeof Intl === "undefined" || !Intl.RelativeTimeFormat) return formatDate(x);
	try {
		const rtf = new Intl.RelativeTimeFormat(info().bcp47, { numeric: "auto" });
		if (abs < 60) return rtf.format(0, "second");
		if (abs < 3600) return rtf.format(Math.round(sec / 60), "minute");
		if (abs < 86400) return rtf.format(Math.round(sec / 3600), "hour");
		return rtf.format(Math.round(sec / 86400), "day");
	} catch (e) { return formatDate(x); }
}

export function formatTime(d, opts) {
	const x = new Date(d);
	if (isNaN(x)) return "";
	try { return x.toLocaleTimeString(info().bcp47, opts || { hour: "numeric", minute: "2-digit" }); } catch (e) { return x.toTimeString(); }
}

function plural(text, params) {
	return text.replace(/\{(\w+),\s*plural,((?:[^{}]|\{[^{}]*\})*)\}/g, (all, name, body) => {
		const n = Number(params[name]);
		const forms = {};
		body.replace(/(=\d+|zero|one|two|few|many|other)\s*\{([^{}]*)\}/g, (m, k, v) => { forms[k] = v; return m; });
		let rule = n === 1 ? "one" : "other";
		try { rule = new Intl.PluralRules(info().bcp47).select(n); } catch (e) { /* ie11 */ }
		const pick = forms["=" + n] != null ? forms["=" + n] : forms[rule] != null ? forms[rule] : forms.other || "";
		return pick.replace(/#/g, formatNumber(n));
	});
}

function format(text, params) {
	const p = Object.assign({ SiteName: SITE_NAME, siteName: SITE_NAME }, params || {});
	text = plural(text, p);
	const out = [];
	let rich = false;
	const parts = text.split(/(\{\w+Start\}[\s\S]*?\{\w+End\}|\{start\w+\}[\s\S]*?\{end\w+\}|\{\w+\})/g);
	for (let i = 0; i < parts.length; i++) {
		const part = parts[i];
		const pair = /^\{(\w+)Start\}([\s\S]*?)\{\1End\}$/.exec(part);
		const pre = !pair && /^\{start(\w+)\}([\s\S]*?)\{end\1\}$/.exec(part);
		if (pair || pre) {
			const fn = pair ? p[pair[1]] : p["start" + pre[1]];
			const inner = format((pair || pre)[2], params);
			if (typeof fn === "function") { rich = true; out.push(<React.Fragment key={i}>{fn(inner)}</React.Fragment>); }
			else out.push(inner);
			continue;
		}
		const slot = /^\{(\w+)\}$/.exec(part);
		if (slot && p[slot[1]] !== undefined && p[slot[1]] !== null) {
			const v = p[slot[1]];
			if (typeof v === "object") { rich = true; out.push(<React.Fragment key={i}>{v}</React.Fragment>); }
			else out.push(typeof v === "number" ? formatNumber(v) : String(v));
			continue;
		}
		out.push(part);
	}
	return rich ? out : out.join("");
}

function lookup(r, ns, key) {
	const a = r[ns];
	if (a && a[key] != null) return a[key];
	const b = en[ns];
	return b && b[key] != null ? b[key] : null;
}

export function raw(full) {
	const c = full.lastIndexOf(":");
	return lookup(res, full.slice(0, c), full.slice(c + 1));
}

export function pluralRule(n) {
	try { return new Intl.PluralRules(info().bcp47).select(n); } catch (e) { return n === 1 ? "one" : "other"; } // ie11
}

// T("Namespace:Key", params)  (capital T: t is a common local variable in this codebase)
export function T(full, params) {
	const c = full.lastIndexOf(":");
	const ns = c === -1 ? "" : full.slice(0, c);
	const key = c === -1 ? full : full.slice(c + 1);
	const text = lookup(res, ns, key);
	if (text == null) return key; // build.js reports these
	return format(text, params);
}
