import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useAuthStore } from "../../../stores/AuthStore";
import { useConfigStore } from "../../../stores/ConfigStore";
import Thumb from "../../common/thumb";
import Dialog from "./dialog";
import { makeChatApi, briefTime, PRESENCE_ICON } from "./chatApi";
import { startRealtime, stopRealtime, subscribe, onRealtimeState } from "../../../utils/realtime";
import { loadView, saveView } from "./viewState";
import '../../../styles/base/chat.css';

import { T } from "../../../i18n";
const MAX_DIALOGS = 3;
const TYPING_EXPIRE = 8000;
const isPhone = () => typeof window !== "undefined" && window.matchMedia && window.matchMedia("(max-width: 543px)").matches;
const MAIN_WIDTH = 280, DIALOG_WIDTH = 260, COLLAPSED_WIDTH = 160, GAP = 6;

export default function ChatContainer() {
	const { user } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const api = useMemo(() => makeChatApi(apiUrl), [apiUrl]);
	const [collapsed, setCollapsed] = useState(() => {
		if (isPhone()) return true;
		try { return window.localStorage.getItem("rophix.chat.collapsed") === "1"; } // saved state
		catch (e) { return false; }
	});
	const [convs, setConvs] = useState(null);
	const [latest, setLatest] = useState({});
	const [friends, setFriends] = useState([]);
	const [presence, setPresence] = useState({});
	const [unreadCount, setUnreadCount] = useState(0);
	const [search, setSearch] = useState("");
	const [focus, setFocus] = useState(false);
	const [dialogs, setDialogs] = useState(() => (isPhone() ? [] : (loadView().dialogs || []).filter(d => d && d.id)));
	const [creating, setCreating] = useState(() => !!loadView().creating);
	const [picked, setPicked] = useState(() => loadView().picked || []);
	const [groupName, setGroupName] = useState(() => loadView().groupName || "");
	const [error, setError] = useState("");
	const [live, setLive] = useState(false);
	const [ticks, setTicks] = useState({});
	const [typing, setTyping] = useState({});

	function toggleChatContainer() {
		setCollapsed(prev => {
			const next = !prev;
			if (isPhone()) return next;
			try { window.localStorage.setItem("rophix.chat.collapsed", next ? "1" : "0"); } // persist it
			catch (e) { }
			return next;
		});
	}

	const loadConvs = useCallback(async () => {
		try {
			const list = await api.conversations();
			setConvs(list || []);
			const l = await api.latest((list || []).map(c => c.id));
			const map = {};
			(l || []).forEach(x => { map[x.conversationId] = (x.chatMessages || [])[0]; });
			setLatest(map);
		} catch (e) { setConvs(c => c || []); }
		api.unreadCount().then(r => setUnreadCount(r.count || 0)).catch(() => { });
	}, [api]);

	useEffect(() => {
		loadConvs();
		const t = setInterval(() => { if (!document.hidden) loadConvs(); }, live ? 30000 : 5000);
		return () => clearInterval(t);
	}, [loadConvs, live]);

	useEffect(() => {
		if (!user) return;
		startRealtime(apiUrl("realtime", "/notifications"));
		return onRealtimeState(setLive);
	}, [user && user.id, apiUrl]);

	useEffect(() => subscribe("PresenceBulkNotifications", list => {
		setPresence(m => { const n = { ...m }; (Array.isArray(list) ? list : []).forEach(x => { n[x.userId] = x; }); return n; });
	}), []);
	useEffect(() => subscribe("ChatNotifications", d => {
		const id = d.ConversationId;
		switch (d.Type) {
			case "NewMessage":
			case "NewMessageBySelf":
				setTicks(t => ({ ...t, [id]: (t[id] || 0) + 1 }));
				setTyping(t => { const n = { ...t }; if (n[id]) { const m = { ...n[id] }; delete m[d.ActorUserId]; n[id] = m; } return n; });
				if (d.Type === "NewMessage" && !isPhone()) setDialogs(ds => (ds.some(x => x.id === id) ? ds : [{ id, collapsed: false }].concat(ds).slice(0, MAX_DIALOGS)));
				loadConvs();
				break;
			case "ParticipantTyping":
				setTyping(t => {
					const m = { ...(t[id] || {}) };
					if (d.IsTyping) m[d.UserId] = Date.now() + TYPING_EXPIRE; else delete m[d.UserId];
					return { ...t, [id]: m };
				});
				break;
			case "RemovedFromConversation":
				setDialogs(ds => ds.filter(x => x.id !== id));
				loadConvs();
				break;
			default: // read, added, participant added/left, renamed, universe
				loadConvs();
		}
	}), [loadConvs]);

	useEffect(() => { saveView({ dialogs, creating, picked, groupName }); }, [dialogs, creating, picked, groupName]);
	useEffect(() => () => { if (!user) stopRealtime(); }, [user]);

	useEffect(() => {
		if (convs === null) return;
		setDialogs(ds => ds.filter(d => convs.some(c => c.id === d.id)));
	}, [convs]);

	useEffect(() => {
		const t = setInterval(() => setTyping(all => {
			const now = Date.now();
			let changed = false;
			const n = {};
			for (const k in all) {
				const m = {};
				for (const u in all[k]) { if (all[k][u] > now) m[u] = all[k][u]; else changed = true; }
				n[k] = m;
			}
			return changed ? n : all;
		}), 1000);
		return () => clearInterval(t);
	}, []);

	useEffect(() => {
		if (!user) return;
		let dead = false;
		const pull = async () => {
			const r = await api.friends(user.id).catch(() => null);
			if (dead || !r) return;
			const list = r.data || [];
			setFriends(list);
			const p = await api.presence(list.filter(f => !f.isDeleted).map(f => f.id)).catch(() => null);
			if (dead || !p) return;
			const map = {};
			(p.userPresences || []).forEach(x => { map[x.userId] = x; });
			setPresence(map);
		};
		pull();
		const t = setInterval(pull, 30000);
		return () => { dead = true; clearInterval(t); };
	}, [api, user && user.id]);

	function openConversation(id) {
		setDialogs(ds => {
			const rest = ds.filter(d => d.id !== id);
			return [{ id, collapsed: false }].concat(rest).slice(0, isPhone() ? 1 : MAX_DIALOGS);
		});
	}

	async function openFriend(f) {
		setError("");
		const one = (convs || []).find(c => c.conversationType === "OneToOneConversation" && c.participants.some(p => p.targetId === f.id));
		if (one) { openConversation(one.id); return; }
		try {
			const r = await api.startOneToOne(f.id);
			if (!r.conversation) { setError(T("Rophix.Chat:Label.YouCanOnlyChatWithFriends")); return; }
			setConvs(cs => [r.conversation].concat((cs || []).filter(c => c.id !== r.conversation.id)));
			openConversation(r.conversation.id);
		} catch (e) { setError(e.message || T("Rophix.Chat:Label.CouldNotStartTheChat")); }
	}

	const openFriendRef = useRef(openFriend);
	openFriendRef.current = openFriend;
	useEffect(() => {
		const f = e => { if (e.detail && e.detail.userId) openFriendRef.current({ id: Number(e.detail.userId) }); };
		window.addEventListener("rophix:chat-with", f);
		return () => window.removeEventListener("rophix:chat-with", f);
	}, []);

	async function createGroup() {
		setError("");
		try {
			const r = await api.startGroup(picked, groupName.trim());
			if (!r.conversation) { setError(r.statusMessage || T("Rophix.Chat:Label.PickAtLeastTwoFriends")); return; }
			setCreating(false); setPicked([]); setGroupName("");
			setConvs(cs => [r.conversation].concat(cs || []));
			openConversation(r.conversation.id);
		} catch (e) { setError(e.message || T("Rophix.Chat:Label.CouldNotCreateTheGroup")); }
	}

	if (!user) return null;

	const q = search.trim().toLowerCase();
	const match = s => !q || (s || "").toLowerCase().includes(q);
	const inOneToOne = new Set();
	(convs || []).forEach(c => { if (c.conversationType === "OneToOneConversation") c.participants.forEach(p => { if (p.targetId !== user.id) inOneToOne.add(p.targetId); }); });
	const activity = c => Date.parse((latest[c.id] && latest[c.id].sent) || c.lastUpdated || 0) || 0;
	const convRows = (convs || []).filter(c => match(c.conversationTitle ? c.conversationTitle.titleForViewer : c.title))
		.sort((a, b) => activity(b) - activity(a));
	const friendRows = friends.filter(f => !f.isDeleted && !inOneToOne.has(f.id) && match((f.displayName || "") + " " + f.name))
		.sort((a, b) => ((presence[b.id] || {}).userPresenceType || 0) - ((presence[a.id] || {}).userPresenceType || 0) || a.name.localeCompare(b.name));
	const chatEmpty = convs !== null && !convRows.length && !friendRows.length && !q;
	const pickable = friends.filter(f => !f.isDeleted && match((f.displayName || "") + " " + f.name));

	let right = MAIN_WIDTH + GAP * 2;
	const placed = dialogs.map(d => {
		const r = right;
		right += (d.collapsed ? COLLAPSED_WIDTH : DIALOG_WIDTH) + GAP;
		return { ...d, right: r };
	});

	const friendAvatar = (id, isGroup) => {
		const pr = presence[id];
		const icon = !isGroup && pr && PRESENCE_ICON[pr.userPresenceType];
		return (
			<div className="chat-friend-avatar">
				<span className="avatar avatar-headshot-xs">
					{isGroup ? <span className="chat-avatar-groups"><span className="icon-chat-group-label" /></span> : <Thumb kind="headshot" id={id} size="48x48" alt="" />}
					{icon && <span className={"avatar-status " + icon} />}
				</span>
			</div>
		);
	};

	return (
		<>
			<div id="chat-container" className={"chat chat-container" + (collapsed ? " collapsed" : "")}>
				<div id="chat-main" className={"chat-main" + (chatEmpty ? " chat-main-empty" : "")}>
					{!creating ? (
						<div id="chat-header" className="chat-windows-header chat-header">
							<div className="chat-header-label" onClick={toggleChatContainer}>
								<span className="font-caption-header chat-header-title">{T("Feature.Chat:Heading.Chat")}</span>
							</div>
							<div className="chat-header-action">
								{collapsed && unreadCount > 0 && <span className="xsmall notification-red notification">{unreadCount}</span>}
								{!collapsed && <span id="chat-group-create" className="icon-chat-group-create" title={T("Rophix.Chat:Label.CreateChatGroup")} onClick={() => { setCreating(true); setSearch(""); setError(""); }} />}
							</div>
						</div>
					) : (
						<div className="chat-windows-header chat-header group-create-header">
							<span className="icon-chat-back" role="button" title={T("CommonUI.Controls:Action.Back")} onClick={() => { setCreating(false); setPicked([]); setError(""); }} />
							<span className="font-caption-header chat-header-title">{T("Rophix.Chat:Label.CreateChatGroup")}</span>
						</div>
					)}

					{!collapsed && (
						<div className="chat-body">
							<div className={"chat-search" + (focus || search ? " chat-search-focus" : "")}>
								<input className="chat-search-input" placeholder={creating ? T("Feature.Chat:Label.InputPlaceHolder.SearchForFriends") : T("Feature.Chat:Label.InputPlaceHolder.SearchForFriends")} value={search}
									onChange={e => setSearch(e.target.value)} onFocus={() => setFocus(true)} onBlur={() => setFocus(false)} />
								<span className="icon-chat-search" />
								<span className="icon-chat-search-cancel" onMouseDown={e => { e.preventDefault(); setSearch(""); }} />
							</div>
							{error && <div className="text-error xsmall" style={{ padding: "4px 12px" }}>{error}</div>}

							{creating ? (
								<div className="chat-friends-container">
									<input className="form-control input-field group-name-input" maxLength={150} placeholder={T("Rophix.Chat:Label.NameYourChatGroupOptional")}
										value={groupName} onChange={e => setGroupName(e.target.value)} style={{ border: "none", borderBottom: "1px solid #e3e3e3", borderRadius: 0 }} />
									<ul className="chat-friend-list">
										{pickable.map(f => (
											<li key={f.id} className={"chat-friend chat-friend-container chat-friend-select" + (picked.includes(f.id) ? " selected" : "")}
												onClick={() => setPicked(p => (p.includes(f.id) ? p.filter(x => x !== f.id) : p.concat([f.id])))}>
												{friendAvatar(f.id)}
												<div className="chat-friend-info">
													<span className={"text-overflow chat-friend-name" + (picked.includes(f.id) ? " font-bold" : "")}>{f.displayName || f.name}</span>
												</div>
												<span className={"group-pick" + (picked.includes(f.id) ? " checked" : "")} aria-checked={picked.includes(f.id)} role="checkbox" />
											</li>
										))}
									</ul>
									<div className="group-create-footer">
										<span className="xsmall text-label">{picked.length < 2 ? T("Rophix.Chat:Label.PickAtLeast2Friends") : T("Rophix.Chat:Label.FriendsPicked", { count: picked.length })}</span>
										<button type="button" className="btn-secondary-sm" disabled={picked.length < 2} onClick={createGroup}>{T("Feature.Groups:Action.CreateGroup")}</button>
									</div>
								</div>
							) : chatEmpty ? (
								<div className="chat-disconnect">
									<span className="icon-chat-friends" />
									<p className="text-info">{T("Feature.Chat:Message.MakeFriendsToChatNPlay")}</p>
								</div>
							) : (
								<ul id="chat-friend-list" className="chat-friend-list">
									{convRows.map(c => {
										const isGroup = c.conversationType === "MultiUserConversation";
										const other = !isGroup && c.participants.find(p => p.targetId !== user.id);
										const last = latest[c.id];
										const unread = c.hasUnreadMessages;
										const preview = last ? (last.senderTargetId === user.id ? T("Feature.AccountSettings:Label.FastTrack.You") + ": " : "") + (last.messageType === "Link" ? T("Rophix.Chat:Label.GameLink") : last.content) : "";
										return (
											<li key={"c" + c.id} className="chat-friend chat-friend-container" onClick={() => openConversation(c.id)}>
												{friendAvatar(other ? other.targetId : 0, isGroup)}
												<div className="chat-friend-info">
													<div className="chat-friend-info-top">
														<span className={"text-overflow chat-friend-name" + (unread ? " font-bold" : "")}>{c.conversationTitle ? c.conversationTitle.titleForViewer : c.title}</span>
														<span className={"xsmall text-label chat-brief-timestamp" + (unread ? " unread font-bold" : "")}>{last ? briefTime(last.sent) : ""}</span>
													</div>
													<span className={"xsmall text-overflow chat-friend-message" + (unread ? " unread font-bold" : "")}>{preview}</span>
												</div>
											</li>
										);
									})}
									{friendRows.map(f => {
										const pr = presence[f.id];
										const where = !pr ? "" : pr.userPresenceType === 2 ? pr.lastLocation || T("Common.Presence:Label.Playing") : pr.userPresenceType === 3 ? "Studio" : pr.userPresenceType === 1 ? T("Common.Presence:Label.Online") : "";
										return (
											<li key={"f" + f.id} className="chat-friend chat-friend-container" onClick={() => openFriend(f)}>
												{friendAvatar(f.id)}
												<div className="chat-friend-info">
													<span className="text-overflow chat-friend-name">{f.displayName || f.name}</span>
													<span className="xsmall text-overflow chat-friend-message">{where}</span>
												</div>
											</li>
										);
									})}
								</ul>
							)}
						</div>
					)}
				</div>
			</div>

			<div className="dialogs">
				{placed.map(d => {
					const c = (convs || []).find(x => x.id === d.id);
					if (!c) return null;
					return (
						<Dialog key={d.id} api={api} me={user} conversation={c} friends={friends} right={d.right} collapsed={d.collapsed}
							live={live} tick={ticks[d.id] || 0} typingIds={Object.keys(typing[d.id] || {}).map(Number)}
							onToggle={() => { if (!isPhone()) setDialogs(ds => ds.map(x => (x.id === d.id ? { ...x, collapsed: !x.collapsed } : x))); }}
							onClose={() => setDialogs(ds => ds.filter(x => x.id !== d.id))}
							details={!!d.details} onDetails={v => setDialogs(ds => ds.map(x => (x.id === d.id ? { ...x, details: v } : x)))}
							onChanged={loadConvs} />
					);
				})}
			</div>
		</>
	);
}
