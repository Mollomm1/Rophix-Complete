import React, { createContext, useContext, useState, useCallback } from "react";
import appConfig from "../../../app.config";

const ConfigContext = createContext(null);

function buildUrl(template, service, path) {
	let t = template || defaultApiTemplate();
	let p = path || "";

	if (!service) t = t.split("{0}.").join("").split("{0}").join(""); // strip dot
	else t = t.split("{0}").join(service);

	return t.split("{1}").join(p);
}

// the api lives on <service>.<the domain this page was loaded from>, so one build works on any domain (prod, a staging
// instance on a local domain). www.rophix.lol / m.rophix.lol / rophix.lol -> https://{0}.rophix.lol{1}. a host that
// isn't a domain (localhost, an ip, a dev server) keeps app.config.js
export function siteDomain() {
	if (typeof window === "undefined" || !window.location) return null;
	const host = window.location.hostname.toLowerCase();
	if (!host.includes(".") || /^[\d.]+$/.test(host) || host.includes(":")) return null;
	const labels = host.split(".");
	if (/^(www|m|web)$/.test(labels[0]) || labels.length > 2) return labels.slice(1).join(".");
	return host;
}

function defaultApiTemplate() {
	if (typeof window !== "undefined" && window.__ROPHIX_API__) return window.__ROPHIX_API__;
	const d = siteDomain();
	return d ? "https://{0}." + d + "{1}" : (appConfig && appConfig.apiUrl) || "";
}

export function ConfigStore({ children }) {

	const [apiTemplate, setApiTemplate] = useState(defaultApiTemplate);

	const apiUrl = useCallback((service, path) => buildUrl(apiTemplate, service, path), [apiTemplate]); // make url

	const setBase = useCallback((v) => setApiTemplate(v), []);

	return (
		<ConfigContext.Provider value={{ apiTemplate, setApiTemplate, setBase, apiUrl, config: { apiUrl: apiTemplate } }}>{children}</ConfigContext.Provider>
	);
}

export function useConfigStore() {
	return useContext(ConfigContext);
}
