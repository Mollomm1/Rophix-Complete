import React, { useCallback, useEffect, useState } from "react";
import { Redirect } from "react-router-dom";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";

import { T, SITE_NAME } from "../../i18n";
export default function Feeds() {
	const { user } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const [rows, setRows] = useState(null);
	const [next, setNext] = useState(null);
	const [text, setText] = useState("");
	const [busy, setBusy] = useState(false);
	const [error, setError] = useState("");

	const load = useCallback(cursor => apiCall(apiUrl("users", "/v1/feed" + (cursor ? "?cursor=" + cursor : "")), { method: "GET" })
		.then(r => { setRows(old => (cursor && old ? old.concat(r.data) : r.data)); setNext(r.nextPageCursor); })
		.catch(() => setRows(old => old || [])), [apiUrl]);

	useEffect(() => { document.title = "My Feed - " + SITE_NAME; if (user) load(null); }, [user && user.id]);

	if (!user) return <Redirect to="/login?ReturnUrl=%2Ffeeds%2F" />;

	async function post() {
		if (!text.trim()) return;
		setBusy(true); setError("");
		try {
			await apiCall(apiUrl("users", "/v1/users/" + user.id + "/status"), { method: "PATCH", body: JSON.stringify({ status: text.trim() }) });
			setText("");
			await load(null);
		} catch (e) { setError(T("Rophix.Common:Label.PleaseWaitAFewSecondsBefore")); }
		finally { setBusy(false); }
	}

	return (
		<div id="feed-page" style={{ maxWidth: 970, margin: "0 auto" }}>
			<h1>{T("CommonUI.Features:Label.Feeds")}</h1>
			<div className="section-content" style={{ padding: 12, marginBottom: 12 }}>
				<div className="form-group" style={{ display: "flex", gap: 8 }}>
					<input className="input-field form-control" maxLength={254} placeholder={T("Feature.Home:ActionWhatAreYouUpto")} value={text}
						onChange={e => setText(e.target.value)} onKeyDown={e => { if (e.key === "Enter") post(); }} />
					<button type="button" className="btn-secondary-md" disabled={busy || !text.trim()} onClick={post}>{T("CommonUI.Controls:Action.Share")}</button>
				</div>
				{error && <p className="text-error">{error}</p>}
			</div>
			<div className="section-content" style={{ padding: 12 }}>
				{rows === null ? <span className="spinner spinner-default" /> : rows.length === 0 ? (
					<div className="section-content-off">{T("Rophix.Common:Label.NothingHereYetPostAStatus")}</div>
				) : rows.map(r => (
					<div key={r.id} style={{ display: "flex", gap: 12, padding: "10px 0", borderBottom: "1px solid rgba(128,128,128,.25)" }}>
						<a href={"/users/" + r.userId + "/profile"} style={{ width: 48, height: 48, borderRadius: "50%", overflow: "hidden", flex: "0 0 auto" }}>
							<Thumb kind="headshot" id={r.userId} size="48x48" />
						</a>
						<div>
							<a className="text-name font-header-2" href={"/users/" + r.userId + "/profile"}>{r.displayName}</a>
							<p style={{ margin: "4px 0" }}>"{r.status}"</p>
							<span className="text-secondary xsmall">{new Date(r.created).toLocaleString()}</span>
						</div>
					</div>
				))}
				{next && <button type="button" className="btn-control-sm" style={{ marginTop: 12 }} onClick={() => load(next)}>{T("Feature.ServerList:Action.LoadMore")}</button>}
			</div>
		</div>
	);
}
