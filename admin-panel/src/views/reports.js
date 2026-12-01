import React, { useState } from "react";
import { api } from "../api";
import { t, num, dateTime } from "../i18n";
import { PageHead, Status, Loading, Empty, ErrorBox, Filters, Pager, Tabs, Modal, Thumb, useLoad, useCan, useAction } from "../components/ui";

// abuse reports from the site's report pages and the in-game report menu (usermoderation AbuseReports)
const CATEGORY = {
	Swearing: "Swearing or adult content", PersonalInfo: "Asking for personal info", Bullying: "Bullying or harassment", Dating: "Dating",
	Exploiting: "Exploiting, cheating or scamming", AccountTheft: "Account theft", InappropriateContent: "Inappropriate content",
	RealLifeThreats: "Real life threats", InaccurateMaturity: "Wrong maturity rating", Other: "Other",
};
const TYPE = { User: "User", Asset: "Item or game", Place: "Game", Badge: "Badge", Message: "Message", GameUpdate: "Game update", Group: "Group" };
const STATUS_KIND = { Open: "warn", Resolved: "good", Dismissed: "grey" };

const category = c => CATEGORY[c] ? t(CATEGORY[c]) : c; // in-game reports carry the client's own wording

function Target({ r }) {
	const label = r.targetName || (r.targetType === "Message" ? t("Message {id}", { id: r.targetId }) : String(r.targetId));
	return (
		<span>
			<span className="muted small">{t(TYPE[r.targetType] || r.targetType)} </span>
			{r.targetLink ? <a href={"#" + r.targetLink}>{label}</a> : label}
			{!r.targetFound && <span className="small text-bad"> {t("(gone)")}</span>}
		</span>
	);
}

function Who({ id, name }) {
	if (!id) return <span className="muted">{t("Unknown")}</span>;
	return <a href={"#users/" + id}>{name || id}</a>;
}

export default function Reports({ q }) {
	const can = useCan();
	const status = q.get("status") || "Open";
	const type = q.get("type") || "";
	const userId = q.get("user") || "";
	const [page, setPage] = useState(1);
	const [sel, setSel] = useState([]);
	const [open, setOpen] = useState(null);
	const [d, err, reload] = useLoad(() => api("/reports?status=" + (status === "All" ? "" : status) + "&type=" + type + "&userId=" + userId + "&page=" + page),
		[status, type, userId, page]);
	const [run, busy] = useAction();
	const nav = (k, v) => {
		const n = new URLSearchParams(q.toString());
		if (v) n.set(k, v); else n.delete(k);
		setPage(1); setSel([]);
		window.location.hash = "reports" + (n.toString() ? "?" + n.toString() : "");
	};

	async function handle(ids, st, note) {
		await run(async () => {
			await api("/reports/handle", { method: "POST", body: { ids, status: st, note: note || null } });
			setSel([]); setOpen(null); reload();
		}, st === "Resolved" ? t("Marked resolved.") : st === "Dismissed" ? t("Dismissed.") : t("Opened again."));
	}

	const rows = d ? d.data : [];
	const all = rows.length > 0 && rows.every(r => sel.includes(r.id));
	const toggle = id => setSel(s => s.includes(id) ? s.filter(x => x !== id) : [...s, id]);

	return (
		<>
			<PageHead crumbs={[{ label: t("Moderation") }, { label: t("Abuse reports") }]} title={t("Abuse reports")}
				sub={t("Reports never punish anyone by themselves. Open the user to punish them, then mark the report resolved.")} />
			<Tabs active={status} onChange={v => nav("status", v === "Open" ? "" : v)} tabs={[
				{ key: "Open", label: t("Open"), count: d ? d.counts.Open : null },
				{ key: "Resolved", label: t("Resolved"), count: d ? d.counts.Resolved : null },
				{ key: "Dismissed", label: t("Dismissed"), count: d ? d.counts.Dismissed : null },
				{ key: "All", label: t("All") },
			]} />
			<Filters>
				<select className="input input-auto" value={type} onChange={e => nav("type", e.target.value)} aria-label={t("Type")}>
					<option value="">{t("Everything")}</option>
					{Object.keys(TYPE).map(k => <option key={k} value={k}>{t(TYPE[k])}</option>)}
				</select>
				{userId && <button type="button" className="btn btn-sm" onClick={() => nav("user", "")}>{t("Only user {id}", { id: userId })} ✕</button>}
				{sel.length > 0 && can("moderation.reports") && (
					<>
						<span className="small muted">{t("{n} picked", { n: num(sel.length) })}</span>
						{status !== "Resolved" && <button type="button" className="btn btn-sm" disabled={busy} onClick={() => handle(sel, "Resolved")}>{t("Mark resolved")}</button>}
						{status !== "Dismissed" && <button type="button" className="btn btn-sm" disabled={busy} onClick={() => handle(sel, "Dismissed")}>{t("Dismiss")}</button>}
						{status !== "Open" && <button type="button" className="btn btn-sm" disabled={busy} onClick={() => handle(sel, "Open")}>{t("Open again")}</button>}
					</>
				)}
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : rows.length === 0 ? <Empty>{status === "Open" ? t("No open reports.") : t("Nothing here.")}</Empty> : (
				<>
					<table className="grid">
						<thead><tr>
							<th className="cell-check"><input type="checkbox" checked={all} aria-label={t("Pick all")} onChange={() => setSel(all ? [] : rows.map(r => r.id))} /></th>
							<th className="num">{t("Id")}</th><th>{t("Date")}</th><th>{t("Reason")}</th><th>{t("Reported")}</th><th className="cell-thumb" /><th>{t("About")}</th>
							<th>{t("By")}</th><th>{t("Comment")}</th><th>{t("Status")}</th><th />
						</tr></thead>
						<tbody>
							{rows.map(r => (
								<tr key={r.id}>
									<td className="cell-check"><input type="checkbox" checked={sel.includes(r.id)} aria-label={t("Pick")} onChange={() => toggle(r.id)} /></td>
									<td className="num mono">{r.id}</td>
									<td className="small nowrap">{dateTime(r.created)}{r.source === "InGame" && <div className="muted">{t("In game")}</div>}{r.source === "Launcher" && <div className="muted">{t("Anticheat")}</div>}</td>
									<td>{category(r.category)}</td>
									<td><Target r={r} /></td>
									<td className="cell-thumb">{r.abuserId && <Thumb kind="AvatarHeadshot" id={r.abuserId} size="48x48" px={24} />}</td>
									<td>
										<Who id={r.abuserId} name={r.abuserName} />
										{r.abuserReports > 1 && <div className="small"><a href={"#reports?status=All&user=" + r.abuserId}>{t("{n} reports", { n: num(r.abuserReports) })}</a></div>}
									</td>
									<td>{r.source === "Launcher" ? <span className="muted">{t("Launcher anticheat")}</span> : <Who id={r.reporterId} name={r.reporterName} />}{!r.reporterVerified && <div className="small muted">{t("unverified")}</div>}</td>
									<td className="small">{r.comment ? (r.comment.length > 80 ? r.comment.slice(0, 80) + "…" : r.comment) : r.chatLog ? <span className="muted">{t("Chat log")}</span> : ""}</td>
									<td><Status kind={STATUS_KIND[r.status]}>{t(r.status)}</Status></td>
									<td className="actions"><button type="button" className="btn btn-sm" onClick={() => setOpen(r)}>{t("View")}</button></td>
								</tr>
							))}
						</tbody>
					</table>
					<Pager page={page} total={d.total} size={50} onPage={p => { setPage(p); setSel([]); }} />
				</>
			)}
			{open && <Detail r={open} busy={busy} canHandle={can("moderation.reports")} canPunish={can("users.moderate")} onClose={() => setOpen(null)} onHandle={handle} />}
		</>
	);
}

function Detail({ r, busy, canHandle, canPunish, onClose, onHandle }) {
	const [note, setNote] = useState(r.handledNote || "");
	return (
		<Modal wide title={t("Report {id}", { id: r.id })} onClose={onClose} foot={canHandle && (
			<>
				{canPunish && r.abuserId && <a className="btn" href={"#users/" + r.abuserId + "/moderation"} onClick={onClose}>{t("Punish {name}", { name: r.abuserName || r.abuserId })}</a>}
				{r.status !== "Open" && <button type="button" className="btn" disabled={busy} onClick={() => onHandle([r.id], "Open")}>{t("Open again")}</button>}
				{r.status !== "Dismissed" && <button type="button" className="btn" disabled={busy} onClick={() => onHandle([r.id], "Dismissed", note)}>{t("Dismiss")}</button>}
				{r.status !== "Resolved" && <button type="button" className="btn btn-primary" disabled={busy} onClick={() => onHandle([r.id], "Resolved", note)}>{t("Mark resolved")}</button>}
			</>
		)}>
			<table className="kv">
				<tbody>
					<tr><th>{t("Reason")}</th><td>{category(r.category)}</td></tr>
					<tr><th>{t("Reported")}</th><td><Target r={r} /></td></tr>
					<tr><th>{t("About")}</th><td><Who id={r.abuserId} name={r.abuserName} />{r.abuserReports > 0 && <span className="small muted"> · {t("{n} reports", { n: num(r.abuserReports) })}</span>}</td></tr>
					<tr><th>{t("By")}</th><td>{r.source === "Launcher" ? t("Launcher anticheat") : <Who id={r.reporterId} name={r.reporterName} />}{!r.reporterVerified && <span className="small muted"> · {t("in-game report without a session, the reporter id is what the client sent")}</span>}</td></tr>
					<tr><th>{t("Date")}</th><td>{dateTime(r.created)} · {r.source === "InGame" ? t("In game") : r.source === "Launcher" ? t("Launcher anticheat") : t("Website")}</td></tr>
					{r.placeId && <tr><th>{t("Game")}</th><td>{r.placeName || r.placeId}{r.jobId && <span className="small muted mono"> · {r.jobId}</span>}</td></tr>}
					<tr><th>{t("Status")}</th><td><Status kind={STATUS_KIND[r.status]}>{t(r.status)}</Status>{r.handledAt && <span className="small muted"> · {r.handledByName || r.handledBy}, {dateTime(r.handledAt)}</span>}</td></tr>
				</tbody>
			</table>
			{r.comment && <><h4>{t("Comment")}</h4><p className="prewrap">{r.comment}</p></>}
			{r.targetText && <><h4>{t("Message")}</h4><p className="prewrap"><b>{r.targetName}</b>{"\n"}{r.targetText}</p></>}
			{r.chatLog && <><h4>{t("Chat log")}</h4><pre className="mono small prewrap">{r.chatLog}</pre></>}
			{canHandle && <><h4>{t("Note")}</h4><textarea className="input" rows={2} maxLength={1000} value={note} onChange={e => setNote(e.target.value)} style={{ width: "100%" }} aria-label={t("Note")} /></>}
			{!canHandle && r.handledNote && <><h4>{t("Note")}</h4><p className="prewrap">{r.handledNote}</p></>}
		</Modal>
	);
}
