import { useEffect, useState } from "react";
import { useConfigStore } from "./ConfigStore";

let cache = null;
let pending = null;

export function loadSiteFlags(apiUrl) { return load(apiUrl); }

// the bootstrapper protocol suffix of this site: "" on prod, "-staging" on a second stack (ClientSettings adds
// FStringClientChannel there), so Play / Edit start that stack's launcher (rophix-player-staging:) and not prod's
export function clientChannelSuffix(flags) {
	const c = String((flags && flags.FStringClientChannel) || "").toLowerCase();
	return /^[a-z0-9][a-z0-9-]{0,30}$/.test(c) ? "-" + c : "";
}

function load(apiUrl) {
	if (cache) return Promise.resolve(cache);
	if (!pending) {
		pending = fetch(apiUrl("clientsettings", "/v2/settings/application/Site"))
			.then(r => (r.ok ? r.json() : null))
			.then(d => (cache = (d && d.applicationSettings) || {}))
			.catch(() => (cache = {}));
	}
	return pending;
}

export function useSiteFlags() {
	const { apiUrl } = useConfigStore();
	const [flags, setFlags] = useState(cache);
	useEffect(() => {
		let dead = false;
		if (!cache) load(apiUrl).then(f => { if (!dead) setFlags(f); });
		return () => { dead = true; };
	}, []);
	const on = name => !flags || String(flags[name]).toLowerCase() !== "false";
	return { flags, ready: !!flags, on };
}
