import React, { useCallback, useEffect, useRef, useState } from "react";
import { useAuthStore, apiCall } from "../../../stores/AuthStore";
import { useConfigStore } from "../../../stores/ConfigStore";
import Thumb from "../../../components/common/thumb";
import SystemFeedback, { useSystemFeedback } from "../../../components/common/systemFeedback";
import "../../../styles/pages/messages/index.css";

import { T, SITE_NAME } from "../../../i18n";
const TABS = [
	{ key: "inbox", label: T("Rophix.Messages:Label.Inbox"), api: "Inbox" },
	{ key: "sent", label: T("Feature.Trades:Label.Sent"), api: "Sent" },
	{ key: "news", label: T("Rophix.Messages:Label.News") },
	{ key: "archive", label: T("Rophix.Messages:Label.Archive"), api: "Archive" }
];
const PAGE_SIZE = 20;

function readTab() {
	const h = (window.location.hash || "").replace(/^#!?\/?/, "");
	return TABS.some(t => t.key === h) ? h : "inbox";
}

function when(s) {
	if (!s) return "";
	const d = new Date(/Z|[+-]\d\d:?\d\d$/.test(s) ? s : s + "Z");
	return d.toLocaleDateString("en-US", { month: "short", day: "numeric", year: "numeric" }) + " | " + d.toLocaleTimeString("en-US", { hour: "numeric", minute: "2-digit" });
}

export default function Messages() {
	const { user } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const api = useCallback((service, path, method, body) => apiCall(apiUrl(service, path), {
		method: method || "GET",
		body: body === undefined ? undefined : JSON.stringify(body)
	}), [apiUrl]);
	const [tab, setTab] = useState(readTab);
	const [page, setPage] = useState(1);
	const [data, setData] = useState(null); // { rows, totalPages }
	const [selected, setSelected] = useState([]);
	const [open, setOpen] = useState(null);
	const [reply, setReply] = useState("");
	const [busy, setBusy] = useState(false);
	const [unread, setUnread] = useState(0);
	const [news, setNews] = useState(0);
	const [alert, flash] = useSystemFeedback();

	useEffect(() => {
		const on = () => { setTab(readTab()); setPage(1); };
		window.addEventListener("hashchange", on);
		return () => window.removeEventListener("hashchange", on);
	}, []);

	useEffect(() => {
		document.title = "Messages - " + SITE_NAME;
		const main = document.getElementById("container-main");
		if (main) main.classList.add("messages-mode");
		return () => { if (main) main.classList.remove("messages-mode"); };
	}, []);

	const counts = useCallback(() => {
		api("privatemessages", "/v1/messages/unread/count").then(r => setUnread((r && r.count) || 0)).catch(() => { });
		api("privatemessages", "/v1/announcements/metadata").then(r => setNews((r && r.numOfAnnouncements) || 0)).catch(() => { });
		window.dispatchEvent(new Event("rophix:messages")); // left nav badge
	}, [api]);

	const reqId = useRef(0);
	const load = useCallback(() => {
		const mine = ++reqId.current;
		setData(null);
		const t = TABS.find(x => x.key === tab);
		const req = tab === "news"
			? api("privatemessages", "/v1/announcements").then(r => ({ rows: (r.collection || []).map(n => ({ ...n, isNews: true, isRead: !!n.isRead })), totalPages: 1 }))
			: api("privatemessages", "/v1/messages?pageNumber=" + page + "&pageSize=" + PAGE_SIZE + "&messageTab=" + t.api).then(r => ({ rows: r.collection || [], totalPages: r.totalPages || 1 }));
		req.then(d => { if (mine === reqId.current) setData(d); })
			.catch(e => { if (mine !== reqId.current) return; setData({ rows: [], totalPages: 1 }); flash(e.message || T("Feature.Friends:Message.ForGeneralError"), "warning"); });
	}, [api, tab, page]);

	useEffect(() => { setOpen(null); setSelected([]); }, [tab]);
	useEffect(() => { if (!open) load(); }, [load]); // eslint-disable-line react-hooks/exhaustive-deps
	useEffect(() => { counts(); }, [counts]);

	const rows = data ? data.rows : [];
	const totalPages = data ? Math.max(1, data.totalPages) : 1;

	async function batch(path, ids, done) {
		if (!ids.length) return;
		setBusy(true);
		try {
			await api("privatemessages", path, "POST", { messageIds: ids });
			setSelected([]);
			if (done) flash(done);
			load(); counts();
		} catch (e) { flash(e.message || T("Feature.Friends:Message.ForGeneralError"), "warning"); }
		finally { setBusy(false); }
	}

	async function openMessage(m) {
		if (m.isNews) {
			setOpen(m);
			if (!m.isRead) {
				api("privatemessages", "/v1/announcements/" + m.id + "/mark-read", "POST").then(() => {
					setData(d => d && { ...d, rows: d.rows.map(r => (r.isNews && r.id === m.id ? { ...r, isRead: true } : r)) });
					counts();
				}).catch(() => { });
			}
			return;
		}
		try {
			const full = await api("privatemessages", "/v1/messages/" + m.id);
			setOpen(full);
			setReply("");
			if (!full.isRead && tab !== "sent") {
				api("privatemessages", "/v1/messages/mark-read", "POST", { messageIds: [m.id] }).then(counts).catch(() => { });
			}
		} catch (e) { flash(e.message || T("Feature.Friends:Message.ForGeneralError"), "warning"); }
	}

	async function sendReply() {
		const other = tab === "sent" ? open.recipient : open.sender;
		setBusy(true);
		try {
			await api("privatemessages", "/v1/messages/send", "POST", {
				recipientId: other.id,
				subject: /^re:/i.test(open.subject) ? open.subject : "RE: " + open.subject,
				body: reply,
				replyMessageId: open.id
			});
			setReply("");
			flash(T("Rophix.Messages:Label.YourMessageHasBeenSent"));
		} catch (e) { flash(e.message || T("Feature.Friends:Message.ForGeneralError"), "warning"); }
		finally { setBusy(false); }
	}

	const toggle = id => setSelected(s => (s.includes(id) ? s.filter(x => x !== id) : [...s, id]));
	const allOn = rows.length > 0 && selected.length === rows.length;
	const href = k => window.location.pathname + "#!/" + k;
	const other = m => (tab === "sent" ? m.recipient : m.sender);
	const archiveLabel = tab === "archive" ? T("Feature.Groups:Action.Unarchive") : T("Rophix.Messages:Label.Archive");
	const archivePath = tab === "archive" ? "/v1/messages/unarchive" : "/v1/messages/archive";

	return (
		<div className="messages-page">
			<SystemFeedback alert={alert} />
			<div id="private-message" className="messages-container">
				<h1>{T("CommonUI.Features:Label.sMessages")}</h1>
				<div className="rbx-tabs-horizontal">
					<ul id="horizontal-tabs" className="nav nav-tabs" role="tablist">
						{TABS.map(t => (
							<li key={t.key} className={"rbx-tab" + (t.key === tab ? " active" : "")}>
								<a className="rbx-tab-heading" href={href(t.key)}>
									<span className="text-lead">{t.label}</span>
									{t.key === "inbox" && unread > 0 && <span className="notification-blue">{unread}</span>}
									{t.key === "news" && news > 0 && <span className="notification-blue">{news}</span>}
								</a>
							</li>
						))}
					</ul>

					<div className="tab-content rbx-tab-content">
						{!open && (
							<>
								{tab !== "news" && (
									<div className="messages-header-actions">
										<div className="checkbox messageCheckbox">
											<input id="messages-select-all" type="checkbox" checked={allOn} disabled={!rows.length} onChange={() => setSelected(allOn ? [] : rows.map(m => m.id))} />
											<label htmlFor="messages-select-all" />
										</div>
										<span className="action-buttons">
											{tab !== "sent" && <button type="button" className="btn-control-sm" disabled={busy || !selected.length} onClick={() => batch(archivePath, selected)}>{archiveLabel}</button>}
											{tab !== "sent" && <button type="button" className="btn-control-sm" disabled={busy || !selected.length} onClick={() => batch("/v1/messages/mark-read", selected)}>{T("Rophix.Messages:Label.MarkAsRead")}</button>}
											{tab !== "sent" && <button type="button" className="btn-control-sm" disabled={busy || !selected.length} onClick={() => batch("/v1/messages/mark-unread", selected)}>{T("Rophix.Messages:Label.MarkAsUnread")}</button>}
										</span>
										{totalPages > 1 && (
											<div className="pager-holder">
												<ul className="pager">
													<li className={"pager-prev" + (page > 1 ? "" : " disabled")}>
														<button type="button" className="pager-btn" disabled={page <= 1} onClick={() => setPage(p => p - 1)}><span className="icon-left" /></button>
													</li>
													<li className="pager-cur"><span>{T("CommonUI.Controls:Label.CurrentPage", { currentPage: T("Rophix.Common:Label.XOfY", { current: page, total: totalPages }) })}</span></li>
													<li className={"pager-next" + (page < totalPages ? "" : " disabled")}>
														<button type="button" className="pager-btn" disabled={page >= totalPages} onClick={() => setPage(p => p + 1)}><span className="icon-right" /></button>
													</li>
												</ul>
											</div>
										)}
									</div>
								)}

								{data === null && <span className="spinner spinner-default" />}
								{data && rows.length === 0 && (
									<div className="section-content-off">{tab === "news" ? T("Rophix.Messages:Label.NoNewsRightNow") : T("Rophix.Messages:Message.NoMessagesIn", { folder: TABS.find(t => t.key === tab).label })}</div>
								)}

								{rows.length > 0 && (
									<div className="messages">
										{rows.map(m => (
											<div key={m.id} className={"messageDivider" + (m.isRead ? " read" : " unread")} onClick={() => openMessage(m)}>
												{!m.isNews && (
													<div className="checkbox messageCheckbox" onClick={e => e.stopPropagation()}>
														<input id={"message-" + m.id} type="checkbox" checked={selected.includes(m.id)} onChange={() => toggle(m.id)} />
														<label htmlFor={"message-" + m.id} />
													</div>
												)}
												{m.isNews || m.isSystemMessage
													? <div className="roblox-system-image"><span className="icon-logo-r" /></div>
													: <span className="avatar avatar-headshot-sm"><Thumb kind="headshot" id={other(m).id} size="48x48" alt="" className="avatar-card-image" /></span>}
												<div className="roblox-message-summary">
													<div className="message-summary-body">
														<span className="font-header-2 message-summary-username">{m.isNews ? "Rophix" : (tab === "sent" ? T("Rophix.Messages:Label.ToUser", { username: other(m).displayName }) : other(m).displayName)}</span>
														<span className="text-date-hint message-summary-date">{when(m.created)}</span>
													</div>
													<div className="text-overflow message-summary-content">
														<span className="font-header-2 subject">{m.subject}</span>
														<span className="text-preview">{m.body}</span>
													</div>
												</div>
											</div>
										))}
									</div>
								)}
							</>
						)}

						{open && (
							<div>
								<div className="inbox-buttons">
									<button type="button" className="btn-generic-left-sm roblox-message-back-btn" title={T("CommonUI.Controls:Action.Back")} onClick={() => { setOpen(null); load(); }}><span className="icon-left" /></button>
									{!open.isNews && tab !== "sent" && (
										<button type="button" className="btn-control-sm message-detail-mark-archive" disabled={busy}
											onClick={() => batch(archivePath, [open.id], tab === "archive" ? T("Rophix.Messages:Label.MessageMovedToYourInbox") : T("Rophix.Messages:Label.MessageArchived")).then(() => setOpen(null))}>{archiveLabel}</button>
									)}
								</div>
								<div className="message-detail">
									<div className="roblox-message-title">
										{open.isNews || open.isSystemMessage
											? <div className="roblox-system-image"><span className="icon-logo-r system-card-image" /></div>
											: <a className="avatar avatar-headshot-sm" href={"/users/" + other(open).id + "/profile"}><Thumb kind="headshot" id={other(open).id} size="48x48" alt="" className="avatar-card-image" /></a>}
										<div className="message-detail-heading">
											<span className="message-detail-date text-date-hint">{when(open.created)}</span>
											{open.isNews
												? <span className="message-detail-sender">{T("CommonUI.Messages:Message.EssentialCookiesItem1")}</span>
												: <a className="text-name message-detail-sender" href={"/users/" + other(open).id + "/profile"}>{tab === "sent" ? T("Rophix.Messages:Label.ToUser", { username: other(open).displayName }) : other(open).displayName}</a>}
											<span className="font-header-2 roblox-message-subject">{open.subject}</span>
										</div>
									</div>
									<div className={"message-detail-body" + (open.isNews ? " news-body" : "")}>{open.body}</div>
									{!open.isNews && open.isReportAbuseDisplayed && tab !== "sent" && (
										<a className="abuse-report-link text-error" href={"/abusereport/message?id=" + open.id}>{T("Feature.GameDetails:Label.ReportAbuse")}</a>
									)}
									{!open.isNews && !open.isSystemMessage && (
										<div className="message-reply">
											<textarea className="form-control input-field messages-reply-box" maxLength={1000} placeholder={T("Rophix.Messages:Label.WriteAReply")} value={reply} onChange={e => setReply(e.target.value)} />
											<div className="message-reply-footer">
												<button type="button" className="btn-secondary-md roblox-sendMessage-action" disabled={busy || !reply.trim()} onClick={sendReply}>{T("Feature.Chat:Action.Send")}</button>
											</div>
										</div>
									)}
								</div>
							</div>
						)}
					</div>
				</div>
			</div>
		</div>
	);
}
