import React, { createContext, useContext, useState, useEffect, useCallback } from "react";
import { useConfigStore } from "../ConfigStore";
import { T } from "../../i18n";

const AuthContext = createContext(null);

let csrf = null;

async function call(url, opts) {
	opts = opts || {};
	let headers = { "Content-Type": "application/json" };
	if (csrf) headers["X-CSRF-TOKEN"] = csrf;
	if (opts.headers) Object.assign(headers, opts.headers);

	let res = await fetch(url, { method: opts.method || "GET",
		credentials: "include", headers, body: opts.body });
	let tok = res.headers.get("x-csrf-token");
	if (tok) csrf = tok; // make token

	if (res.status === 403) {
		let txt = await res.clone().text().catch(() => "");
		if (txt.indexOf("Token Validation Failed") !== -1 && tok) {
			headers["X-CSRF-TOKEN"] = tok;
			res = await fetch(url, { method: opts.method || "GET", credentials: "include", headers, body: opts.body }); // retry once
		}
	}

	if (res.status === 401) throw { status: 401, message: "unauthorized" };

	if (!res.ok) {
		let b = await res.json().catch(() => null);
		throw { status: res.status, message: b && b.errors && b.errors[0] ? b.errors[0].message : T("Feature.Friends:Message.ForGeneralError"), body: b };
	}

	if (res.status === 204) return null;
	return res.json().catch(() => null);
}

function bracket(bd) {
	if (!bd || !bd.birthYear || !bd.birthMonth || !bd.birthDay) return null;
	var at13 = new Date(bd.birthYear + 13, bd.birthMonth - 1, bd.birthDay);
	return at13 <= new Date() ? "13+" : "<13"; // make bracket
}

function mapUser(me, robux, premium, ageBracket) {
	return { id: me.id, username: me.name,
		displayName: me.displayName || me.name, ageBracket: ageBracket || null,
		robux: typeof robux === "number" ? robux : 0, premium: !!premium };
}

export function AuthStore({ children }) {

	const { apiUrl } = useConfigStore();

	const [user, setUser] = useState(null);
	const [moderation, setModeration] = useState(null);
	const [loading, setLoading] = useState(true);
	const [error, setError] = useState(null);

	const loaded = React.useRef(false);

	const refresh = useCallback(async () => {
		if (!loaded.current) setLoading(true);
		setError(null);
		try {
			let [me, np] = await Promise.all([
				call(apiUrl("users", "/v1/users/authenticated"), { method: "GET" }), // 401s out when logged out
				call(apiUrl("usermoderation", "/v1/not-approved"), { method: "GET" }).catch(() => null)
			]);
			if (np && np.punishmentId) {
				let u = mapUser(me, 0, false, null);
				setUser(u); setModeration(np);
				return u;
			}

			let [bd, rb, pr] = await Promise.all([
				call(apiUrl("accountinformation", "/v1/birthdate"), { method: "GET" }).catch(() => null),
				call(apiUrl("economy", "/v1/users/" + me.id + "/currency"), { method: "GET" }).catch(() => ({ robux: 0 })),
				call(apiUrl("premiumfeatures", "/v1/users/" + me.id + "/validate-membership"), { method: "GET" }).catch(() => false)
			]);

			let u = mapUser(me, rb && rb.robux, typeof pr === "boolean" ? pr : pr && pr.isPremium, bracket(bd));
			setUser(u); setModeration(null);
			return u;
		} catch (e) {
			if (e && e.status === 401) { setUser(null); setModeration(null); return null; } // clear on 401
			setError(e); setUser(null); return null;
		} finally { loaded.current = true; setLoading(false); }
	}, [apiUrl]);

	useEffect(() => { refresh(); }, [refresh]);

	const login = useCallback(async (cvalue, password, ctype) => {
		setError(null);
		await call(apiUrl("auth", "/v1/login"), { method: "POST", body: JSON.stringify({ ctype: ctype || "Username", cvalue, password }) });
		return refresh();
	}, [apiUrl, refresh]);

	const logout = useCallback(async () => {
		try { await call(apiUrl("auth", "/v1/logout"), { method: "POST" }); } catch (e) {}
		setUser(null); setModeration(null);
	}, [apiUrl]);

	const signup = useCallback(async (d) => {
		setError(null);
		let r = await call(apiUrl("auth", "/v1/signup"), { method: "POST", body: JSON.stringify({
			username: d.username, password: d.password, gender: d.gender || "Unknown",
			birthday: d.birthday, isTosAgreementBoxChecked: true, locale: d.locale || "en_us", agreementIds: d.agreementIds || [] }) });
		return r; // no session yet: the account is made after Discord, the page goes to r.discordUrl
	}, [apiUrl]);

	const reactivate = useCallback(async () => {
		await call(apiUrl("usermoderation", "/v1/not-approved/reactivate"), { method: "POST" });
		return refresh();
	}, [apiUrl, refresh]);

	const validateUsername = useCallback(async (username, birthdayIso) => {
		const q = "request.username=" + encodeURIComponent(username)
			+ "&request.birthday=" + encodeURIComponent(birthdayIso || "")
			+ "&request.context=Signup";
		return call(apiUrl("auth", "/v1/usernames/validate?" + q), { method: "GET" }); // server check
	}, [apiUrl]);

	const validatePassword = useCallback(async (username, password) => {
		const q = "request.username=" + encodeURIComponent(username || "")
			+ "&request.password=" + encodeURIComponent(password || "");
		return call(apiUrl("auth", "/v1/passwords/validate?" + q), { method: "GET" }); // server check
	}, [apiUrl]);

	return (
		<AuthContext.Provider value={{ authenticated: !!user, user, moderation, loading, error, login, logout, refresh, reactivate, signup, validateUsername, validatePassword }}>{children}</AuthContext.Provider>
	);
}

export { call as apiCall };

export function useAuthStore() {
	return useContext(AuthContext);
}
