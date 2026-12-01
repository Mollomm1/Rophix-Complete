import React, { useCallback, useEffect, useRef, useState } from "react";
import Thumb from "../../common/thumb";
import ConfirmModal from "../../common/confirmModal";
import { useLauncher } from "../../common/launcher";
import { loadDraft, saveDraft } from "./viewState";

import { T } from "../../../i18n";
const CLUSTER_GAP = 300000;
const TYPING_THROTTLE = 5000; // typingInChatFromSenderThrottleMs

function hint(iso) {
	const d = new Date(iso);
	const today = d.toDateString() === new Date().toDateString();
	return (today ? "" : d.toLocaleDateString("en-US", { month: "short", day: "numeric" }) + " | ")
		+ d.toLocaleTimeString("en-US", { hour: "numeric", minute: "2-digit" });
}

function GameCard({ universeId, game, master, onPlay }) {
	const href = game ? "/games/" + game.rootPlaceId + "/" + encodeURIComponent((game.name || "").replace(/[^A-Za-z0-9]+/g, "-").replace(/^-|-$/g, "")) : null;
	return (
		<div className="link-card-msg-wrap">
			<div className={"link-card-container" + (master ? " dialog-triangle" : "")}>
				<div className="link-card-top-container">
					{href
						? <a className="link-card-title text-name font-caption-header text-overflow" href={href} title={game.name}>{game.name}</a>
						: <span className="link-card-title font-caption-header text-overflow">{T("Rophix.Chat:Label.GameLink")}</span>}
				</div>
				<div className="link-card-details">
					<a href={href || undefined}><Thumb kind="gameicon" id={universeId} size="150x150" className="link-card-thumb" alt="" /></a>
					<p className="link-card-description font-caption-body text">{game ? game.description || "" : ""}</p>
				</div>
				<button type="button" className="btn-primary-xs link-card-btn" disabled={!game} onClick={() => game && onPlay(game.rootPlaceId)}>
					{T("Common.VisitGame:Label.Play")}
				</button>
			</div>
		</div>
	);
}

export default function Dialog({ api, me, conversation, friends, right, collapsed, onToggle, onClose, onChanged, live, tick, typingIds: pushedTyping, details: detailsOpen, onDetails }) {
	const [messages, setMessages] = useState([]); // oldest first
	const [hasOlder, setHasOlder] = useState(true);
	const [text, setTextState] = useState(() => loadDraft(conversation.id));
	const setText = v => { setTextState(v); saveDraft(conversation.id, v); };
	const [sending, setSending] = useState(false);
	const [polledTyping, setPolledTyping] = useState([]);
	const typingIds = live ? (pushedTyping || []) : polledTyping;
	const details = !!detailsOpen;
	const setDetails = v => onDetails(typeof v === "function" ? v(details) : v);
	const [title, setTitle] = useState(() => (conversation.conversationTitle && !conversation.conversationTitle.isDefaultTitle ? conversation.conversationTitle.titleForViewer : ""));
	const [adding, setAdding] = useState([]);
	const [pickOpen, setPickOpen] = useState(false);
	const [games, setGames] = useState({});
	const asked = useRef(new Set());
	const [launch, launcher] = useLauncher();
	const bodyRef = useRef(null);
	const lastTyping = useRef(0);
	const stick = useRef(true);
	const id = conversation.id;
	const group = conversation.conversationType === "MultiUserConversation";
	const others = conversation.participants.filter(p => p.targetId !== me.id);
	const other = !group ? others[0] : null;
	const names = {};
	conversation.participants.forEach(p => { names[p.targetId] = p.displayName || p.name; });

	const merge = useCallback(list => {
		setMessages(old => {
			const seen = new Set(old.map(m => m.id));
			const add = list.filter(m => !seen.has(m.id));
			if (!add.length) return old;
			return old.concat(add).sort((a, b) => new Date(a.sent) - new Date(b.sent));
		});
	}, []);

	// first page once
	useEffect(() => {
		let dead = false;
		api.messages(id).then(r => { if (dead) return; setMessages((r || []).slice().reverse()); setHasOlder((r || []).length >= 30); }).catch(() => { });
		return () => { dead = true; };
	}, [id]);

	const pullNewest = useCallback(() => api.messages(id).then(r => merge(r || [])).catch(() => { }), [id, merge]);
	useEffect(() => { if (tick) pullNewest(); }, [tick]);
	useEffect(() => {
		const want = [...new Set(messages.filter(m => m.messageType === "Link" && m.link && m.link.game && m.link.game.universeId > 0)
			.map(m => m.link.game.universeId))].filter(u => !asked.current.has(u));
		if (!want.length) return;
		want.forEach(u => asked.current.add(u));
		api.games(want.slice(0, 50)).then(r => {
			const got = {};
			for (const g of (r && r.data) || []) got[g.id] = g;
			setGames(old => ({ ...old, ...got }));
		}).catch(() => want.forEach(u => asked.current.delete(u)));
	}, [messages]);
	useEffect(() => {
		const t = setInterval(pullNewest, live ? 30000 : 3000);
		return () => clearInterval(t);
	}, [live, pullNewest]);

	const newest = messages.length ? messages[messages.length - 1] : null;
	useEffect(() => {
		if (collapsed || !newest || newest.read) return;
		api.markRead(id, newest.id).then(() => { setMessages(ms => ms.map(m => ({ ...m, read: true }))); onChanged(); }).catch(() => { });
	}, [collapsed, newest && newest.id]);

	useEffect(() => {
		if (collapsed || live) return;
		let dead = false;
		const pull = () => api.typingStatus([id]).then(r => { if (!dead) setPolledTyping(((r || [])[0] || {}).userIds || []); }).catch(() => { });
		pull();
		const t = setInterval(pull, 3000);
		return () => { dead = true; clearInterval(t); };
	}, [id, collapsed, live]);

	useEffect(() => {
		const b = bodyRef.current;
		if (b && stick.current) b.scrollTop = b.scrollHeight;
	}, [messages.length, typingIds.length, collapsed, details]);

	function onScroll() {
		const b = bodyRef.current;
		if (!b) return;
		stick.current = b.scrollHeight - b.scrollTop - b.clientHeight < 40;
		if (b.scrollTop === 0 && hasOlder && messages.length) {
			const before = b.scrollHeight;
			api.messages(id, messages[0].id).then(r => {
				const list = r || [];
				setHasOlder(list.length >= 30);
				merge(list);
				requestAnimationFrame(() => { if (bodyRef.current) bodyRef.current.scrollTop = bodyRef.current.scrollHeight - before; });
			}).catch(() => { });
		}
	}

	async function send() {
		const msg = text.trim();
		if (!msg || sending) return;
		setSending(true);
		setText("");
		lastTyping.current = 0; // the send clears it server side
		stick.current = true;
		const temp = { id: "pending-" + Date.now(), senderTargetId: me.id, content: msg, sent: new Date().toISOString(), read: true, pending: true };
		setMessages(ms => ms.concat([temp]));
		try {
			const r = await api.send(id, msg);
			setMessages(ms => ms.map(m => (m.id === temp.id ? { ...m, id: r.messageId, sent: r.sent, content: r.content, pending: false } : m)));
			onChanged();
		} catch (e) {
			setMessages(ms => ms.map(m => (m.id === temp.id ? { ...m, pending: false, failed: true } : m)));
		} finally { setSending(false); }
	}

	function stopTyping() {
		if (lastTyping.current) { lastTyping.current = 0; api.typing(id, false).catch(() => { }); }
	}

	function onKey(e) {
		if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); send(); return; }
		const now = Date.now();
		if (now - lastTyping.current > TYPING_THROTTLE) { lastTyping.current = now; api.typing(id, true).catch(() => { }); }
	}

	async function saveTitle() {
		await api.rename(id, title).catch(() => { });
		onChanged();
	}

	const [leaving, setLeaving] = useState(false);
	async function leave() {
		await api.removeUser(id, me.id).catch(() => { });
		onClose();
		onChanged();
	}

	async function addPicked() {
		if (!adding.length) return;
		await api.addUsers(id, adding).catch(() => { });
		setAdding([]);
		onChanged();
	}

	const unread = messages.some(m => !m.read && m.senderTargetId !== me.id);
	const titleText = conversation.conversationTitle ? conversation.conversationTitle.titleForViewer : conversation.title;
	const memberIds = new Set(conversation.participants.map(p => p.targetId));
	const addable = friends.filter(f => !memberIds.has(f.id) && !f.isDeleted);

	return (
		<div className={"dialog-container dialog-visible" + (collapsed ? " collapsed" : "") + (group ? " group-dialog" : "") + (collapsed && unread ? " active" : "")}
			style={{ right: right + "px" }}>
			<div className="dialog-main">
				<div className="chat-windows-header dialog-header">
					{/* phones: full screen window, back goes to the list */}
					<span className="icon-chat-back chat-header-back mobile-only" onClick={onClose} />
					<div className="chat-header-label" onClick={onToggle}>
						<span className="font-caption-header dialog-header-title text-overflow">
							{!group && other
								? <a href={"/users/" + other.targetId + "/profile"} onClick={e => e.stopPropagation()}>{titleText}</a>
								: titleText}
						</span>
					</div>
					<div className="chat-header-action">
						{group && !collapsed && <span className="icon-chat-info-black" title={T("Feature.Groups:Label.SupportTicketDetails")} onClick={() => { setDetails(d => !d); setPickOpen(false); setAdding([]); setTitle(conversation.conversationTitle && !conversation.conversationTitle.isDefaultTitle ? titleText : ""); }} />}
						<span className="icon-chat-close-black" title={T("Feature.Chat:Label.Close")} onClick={onClose} />
					</div>
				</div>

				{!collapsed && details && group && (
					<div className="dialog-body details-container">
						{/* 2021 details view: name row, members, add friends, leave pinned at the bottom */}
						<div className="details-header-container">
							<div className="details-label"><span className="icon-chat-group-name" /></div>
							<div className="details-input-container">
								<input className="details-input" maxLength={150} placeholder={titleText}
									value={title} onChange={e => setTitle(e.target.value)} onKeyDown={e => { if (e.key === "Enter") saveTitle(); }} />
							</div>
							{title.trim() !== (conversation.conversationTitle && !conversation.conversationTitle.isDefaultTitle ? titleText : "") && (
								<button type="button" className="btn-secondary-xs set-game-save" onClick={saveTitle}>{T("Feature.Chat:Action.Save")}</button>
							)}
						</div>
						<div className="xsmall text-label details-members-label">{T("Rophix.Chat:Label.MembersCount", { count: conversation.participants.length })}</div>
						<div className="details-members-container">
							<ul className="chat-friend-list">
								{conversation.participants.map(p => (
									<li key={p.targetId} className="chat-friend chat-friend-container">
										<div className="chat-friend-avatar"><span className="avatar avatar-headshot-xs"><Thumb kind="headshot" id={p.targetId} size="48x48" alt="" /></span></div>
										<div className="chat-friend-info">
											<span className="text-overflow chat-friend-name">{p.displayName || p.name}</span>
											<span className="xsmall text-overflow chat-friend-message">{p.targetId === conversation.initiator.targetId ? T("Feature.Catalog:Label.Filter.Creator") : p.targetId === me.id ? T("Feature.AccountSettings:Label.FastTrack.You") : ""}</span>
										</div>
									</li>
								))}
							</ul>
							{addable.length > 0 && !pickOpen && (
								<div className="add-friends-option" onClick={() => setPickOpen(true)}>
									<div className="add-friends-icon"><div className="add-friends-cirle-container"><span className="icon-chat-add-friends" /></div></div>
									<div className="add-friends-label">{T("Feature.Chat:Label.AddFriends")}</div>
								</div>
							)}
							{pickOpen && (
								<ul className="chat-friend-list">
									{addable.map(f => (
										<li key={f.id} className={"chat-friend chat-friend-container chat-friend-select" + (adding.includes(f.id) ? " selected" : "")}
											onClick={() => setAdding(a => (a.includes(f.id) ? a.filter(x => x !== f.id) : a.concat([f.id])))}>
											<div className="chat-friend-avatar"><span className="avatar avatar-headshot-xs"><Thumb kind="headshot" id={f.id} size="48x48" alt="" /></span></div>
											<div className="chat-friend-info"><span className={"text-overflow chat-friend-name" + (adding.includes(f.id) ? " font-bold" : "")}>{f.displayName || f.name}</span></div>
											<span className={"group-pick" + (adding.includes(f.id) ? " checked" : "")} role="checkbox" aria-checked={adding.includes(f.id)} />
										</li>
									))}
								</ul>
							)}
						</div>
						<div className="details-btns-fixed">
							{pickOpen ? (
								<>
									<button type="button" className="btn-control-sm" onClick={() => { setPickOpen(false); setAdding([]); }}>{T("Feature.Chat:Action.Cancel")}</button>
									<button type="button" className="btn-secondary-sm" disabled={!adding.length} onClick={async () => { await addPicked(); setPickOpen(false); }}>{T("Feature.Chat:Action.Add")}{adding.length ? " (" + adding.length + ")" : ""}</button>
								</>
							) : (
								<button type="button" className="btn-control-sm btn-full-width" onClick={() => setLeaving(true)}>{T("Feature.Chat:Heading.LeaveChatGroup")}</button>
							)}
						</div>
					</div>
				)}

				{!collapsed && !details && (
					<>
						<div className="dialog-body" ref={bodyRef} onScroll={onScroll}>
							<ol className="dialog-messages">
								{messages.map((m, i) => {
									const prev = messages[i - 1];
									const inbound = m.senderTargetId !== me.id;
									const gap = !prev || new Date(m.sent) - new Date(prev.sent) > CLUSTER_GAP;
									const master = gap || prev.senderTargetId !== m.senderTargetId;
									return (
										<li key={m.id} className={"dialog-message-container" + (inbound ? " message-inbound" : "") + (master ? " message-cluster-master" : "") + (m.pending ? " message-is-sending" : "")}>
											{gap && <p className="text-date-hint">{hint(m.sent)}</p>}
											{/* every inbound row keeps the avatar slot, css only shows it on the cluster master */}
											{inbound && (
												<a className="dialog-message-avatar-link" href={"/users/" + m.senderTargetId + "/profile"}>
													{master && <Thumb kind="headshot" id={m.senderTargetId} size="48x48" alt="" />}
												</a>
											)}
											<div className="dialog-message-body">
												{group && inbound && master && <div className="dialog-message-author"><span className="text-overflow">{names[m.senderTargetId] || T("Feature.NotApproved:Heading.AccountDeleted")}</span></div>}
												{m.messageType === "Link" && m.link && m.link.game ? (
													<GameCard universeId={m.link.game.universeId} game={games[m.link.game.universeId]} master={master}
														onPlay={placeId => launch("play", { placeId })} />
												) : (
													<div className="dialog-message">
														{master && <div className="dialog-triangle" />}
														<span className="dialog-message-content message-piece">
															{m.messageType === "Link" ? T("Rophix.Chat:Label.SharedAGame") : m.content}
														</span>
														{m.failed && <span className="icon-chat-resend" title={T("Rophix.Chat:Label.NotSent")} />}
													</div>
												)}
											</div>
										</li>
									);
								})}
								{typingIds.length > 0 && (
									<li className="dialog-message-container message-inbound message-cluster-master typing-indicator">
										<span className="dialog-message-avatar-link"><Thumb kind="headshot" id={typingIds[0]} size="48x48" alt="" /></span>
										<div className="dialog-message-body">
											{group && <div className="dialog-message-author"><span className="text-overflow">{names[typingIds[0]] || ""}</span></div>}
											<div className="dialog-message" aria-label={T("Rophix.Chat:Label.Typing")}><div className="dialog-triangle" /><span className="typing-dots"><i /><i /><i /></span></div>
										</div>
									</li>
								)}
							</ol>
						</div>
						<div className="dialog-input-container">
							<textarea className="dialog-input" placeholder={T("Feature.Chat:Label.InputPlaceHolder.SendMessage")} maxLength={160} rows={1}
								value={text} onChange={e => { setText(e.target.value); if (!e.target.value) stopTyping(); }} onKeyDown={onKey} onBlur={() => { if (!text) stopTyping(); }} />
							<span className="icon-chat-enter" onClick={send} />
						</div>
					</>
				)}
			</div>
			{leaving && (
				<ConfirmModal title={T("Feature.Chat:Heading.LeaveChatGroup")} danger confirmText={T("Feature.Chat:Action.Leave")}
					body={T("Rophix.Chat:Description.LeaveGroupChat", { groupName: titleText })}
					onConfirm={() => { setLeaving(false); leave(); }} onClose={() => setLeaving(false)} />
			)}
			{launcher}
		</div>
	);
}
