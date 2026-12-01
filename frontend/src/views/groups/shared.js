import React, { useCallback } from "react";
import { apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import { raw, pluralRule, SITE_NAME } from "../../i18n";

// Feature.Groups strings (2021 english in tools/i18n/site_en.json), "Feature.Groups:*" keeps the namespace in the locale files.
export function t(key, vars) {
	let s = raw("Feature.Groups:" + key);
	if (s == null) return key;
	vars = Object.assign({ SiteName: SITE_NAME }, vars || {});
	s = s.replace(/\{(\w+),\s*plural,((?:[^{}]|\{[^{}]*\})*)\}/g, (all, name, body) => {
		const n = Number(vars[name]);
		const forms = {};
		body.replace(/(=\d+|zero|one|two|few|many|other)\s*\{([^{}]*)\}/g, (m, k, v) => { forms[k] = v; return m; });
		const rule = pluralRule(n);
		const pick = forms["=" + n] != null ? forms["=" + n] : forms[rule] != null ? forms[rule] : forms.other || "";
		return pick.split("#").join(abbreviate(n));
	});
	for (const k in vars) s = s.split("{" + k + "}").join(vars[k]);
	return s;
}

export function abbreviate(n) {
	n = Number(n) || 0;
	if (n < 1000) return String(n);
	for (const [v, u] of [[1e9, "B"], [1e6, "M"], [1e3, "K"]]) {
		if (n >= v) {
			const x = n / v;
			return (x < 10 ? Math.floor(x * 10) / 10 : Math.floor(x)) + u + "+";
		}
	}
	return String(n);
}

export function linkify(text) {
	const parts = (text || "").split(/(https?:\/\/(?:[\w-]+\.)*rophix\.lol[^\s]*)/g);
	return parts.map((p, i) => i % 2
		? <a key={i} className="text-link" href={p} target="_blank" rel="noopener noreferrer">{p.replace(/^https?:\/\//, "")}</a>
		: p);
}

export function fullDate(s) {
	const d = new Date(s);
	if (isNaN(d)) return "";
	return d.toLocaleDateString("en-US", { month: "short", day: "numeric", year: "numeric" }) + " | " +
		d.toLocaleTimeString("en-US", { hour: "numeric", minute: "2-digit" });
}

export function slug(name) {
	return (name || "group").replace(/[^a-zA-Z0-9]+/g, "-").replace(/^-+|-+$/g, "") || "group";
}

export const groupUrl = g => "/groups/" + g.id + "/" + slug(g.name);
export const profileUrl = id => "/users/" + id + "/profile";

export function useApi() {
	const { apiUrl } = useConfigStore();
	return useCallback((service, path, method, body) => apiCall(apiUrl(service, path), {
		method: method || "GET",
		body: body === undefined ? undefined : JSON.stringify(body)
	}), [apiUrl]);
}

export const errText = (e, key) => (e && e.body && e.body.errors && e.body.errors[0] && e.body.errors[0].message) || t(key || "Message.DefaultError");
