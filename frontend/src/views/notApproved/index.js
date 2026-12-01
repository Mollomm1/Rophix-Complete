import React, { useState } from "react";
import { Redirect } from "react-router-dom";
import { useAuthStore } from "../../stores/AuthStore";
import "../../styles/pages/notApproved.css";

import { T } from "../../i18n";
function ct(iso) {
	if (!iso) return "";
	try {
		return new Date(iso).toLocaleString("en-US", { timeZone: "America/Chicago" }).replace(",", "");
	} catch (e) {
		return new Date(iso).toLocaleString("en-US").replace(",", "");
	}
}

function title(desc) {
	const m = /^Ban (\d+) Days?$/.exec(desc || "");
	if (m) return T("Rophix.NotApproved:Heading.BannedForDays", { days: Number(m[1]) });
	if (desc === "Delete") return T("Feature.NotApproved:Heading.AccountDeleted");
	if (desc === "Warn") return T("Rophix.NotApproved:Heading.Warning");
	return desc || T("Rophix.NotApproved:Heading.Warning");
}

export default function NotApproved() {
	const { moderation, authenticated, reactivate, logout } = useAuthStore();
	const [agree, setAgree] = useState(false);
	const [busy, setBusy] = useState(false);
	const [err, setErr] = useState("");

	if (!moderation) return <Redirect to={authenticated ? "/home" : "/"} />;

	const desc = moderation.punishmentTypeDescription;
	const deleted = desc === "Delete";
	const ban = /^Ban /.test(desc || "");
	const banRunning = ban && moderation.endDate && new Date(moderation.endDate) > new Date();
	const canReactivate = !deleted && !banRunning;
	const bad = (moderation.badUtterances || []).filter(u => u.abuseType || u.utteranceText);

	async function onReactivate() {
		setBusy(true); setErr("");
		try { await reactivate(); window.location.href = "/home"; }
		catch (e) { setErr(e && e.message ? e.message : T("Feature.Friends:Message.ForGeneralError")); setBusy(false); }
	}

	async function onLogout() {
		await logout();
		window.location.href = "/";
	}

	return (
		<div className="not-approved-page section-content">
			<h1>{title(desc)}</h1>
			<p>{T("Rophix.NotApproved:Description.Violation", { link: x => <a className="text-link" href="/info/terms">{x}</a> })}</p>
			<p>{T("Rophix.NotApproved:Label.ReviewedDate", { date: <b>{ct(moderation.beginDate)}</b> })}</p>
			{moderation.messageToUser && <p>{T("Rophix.Layout:Label.ModeratorNote")} <span className="moderator-note">{moderation.messageToUser}</span></p>}

			{!deleted && bad.length > 0 && (
				<div className="bad-utterances">
					{bad.map((u, i) => (
						<div key={i} className="bad-utterance">
							<p>{T("Rophix.Layout:Label.Reason")} <span>{u.abuseType}</span></p>
							{u.utteranceText && <p>{T("Rophix.Layout:Label.OffensiveItem")} <span>{u.utteranceText}</span></p>}
							{u.imageUrl && <img src={u.imageUrl} alt="" />}
						</div>
					))}
				</div>
			)}

			{!deleted && (
				<p>{T("Rophix.NotApproved:Description.CommunityGuidelines", { link: x => <a className="text-link" href="/info/community-guidelines">{x}</a> })}</p>
			)}

			{deleted && <p>{T("Feature.NotApproved:Description.Delete")}</p>}
			{banRunning && <p>{T("Rophix.NotApproved:Description.BanUntil", { date: ct(moderation.endDate) })}</p>}
			{(deleted || banRunning) && <p>{T("Rophix.NotApproved:Description.Appeal", { link: x => <a className="text-link" href="/support">{x}</a> })}</p>}

			{canReactivate && (
				<>
					<p>{T("Rophix.NotApproved:Description.ReactivateAccount", { link: x => <a className="text-link" href="/info/terms">{x}</a> })}</p>
					<div className="agree">
						<input id="not-approved-agree" type="checkbox" checked={agree} onChange={e => setAgree(e.target.checked)} />
						<label htmlFor="not-approved-agree">{T("Feature.NotApproved:Action.UserAgree")}</label>
					</div>
				</>
			)}

			{err && <p className="text-error">{err}</p>}

			<div className="actions">
				{canReactivate && (
					<button className="btn-primary-md" disabled={!agree || busy} onClick={onReactivate}>{T("Feature.NotApproved:Action.ReactivateAccount")}</button>
				)}
				<button className="btn-control-md" onClick={onLogout}>{T("Common.AlertsAndOptions:Label.sLogout")}</button>
			</div>
		</div>
	);
}
