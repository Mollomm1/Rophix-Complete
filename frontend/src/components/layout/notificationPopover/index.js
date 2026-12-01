import React, { useCallback, useEffect, useRef, useState } from "react";
import Popover from "../popover";
import Thumb from "../../common/thumb";
import { apiCall, useAuthStore } from "../../../stores/AuthStore";
import { useConfigStore } from "../../../stores/ConfigStore";
import { subscribe } from "../../../utils/realtime";
import "../../../styles/base/notifications.css";

import { T } from "../../../i18n";
const S = {
	sentSingle: T("Rophix.Notifications:Message.FriendRequestSent"),
	acceptedSingle: T("Rophix.Notifications:Message.FriendRequestAccepted"),
	groupSingle: T("Rophix.Notifications:Message.GroupJoinAccepted"),
	updatesDouble: T("Rophix.Notifications:Message.GameUpdatesDouble"),
	updatesMultiple: T("Rophix.Notifications:Message.GameUpdatesMultiple"),
	unfollowGame: T("Rophix.Notifications:Action.UnfollowGame"),
	unfollowedGame: T("Rophix.Notifications:Message.UnfollowedGame"),
	allNotifications: T("Feature.AccountSettings:Label.AllNotifications"),
};
const GAME_NAME_MAX = 30;
const truncName = n => (n && n.length > GAME_NAME_MAX ? n.substr(0, GAME_NAME_MAX - 3) + "..." : n);

const PAGE = 10;

function fill(text, slots) {
	return text.split(/(\{\w+\})/g).map((p, i) => {
		const m = /^\{(\w+)\}$/.exec(p);
		return m && slots[m[1]] ? <React.Fragment key={i}>{slots[m[1]]}</React.Fragment> : p;
	});
}

function full(s) {
	const d = new Date(s);
	if (isNaN(d)) return "";
	return d.toLocaleDateString("en-US", { month: "short", day: "numeric", year: "numeric" }) + " | " +
		d.toLocaleTimeString("en-US", { hour: "numeric", minute: "2-digit" });
}

function useApi() {
	const { apiUrl } = useConfigStore();
	return useCallback((path, method, body) => apiCall(apiUrl("notifications", path), {
		method: method || "GET", body: body === undefined ? undefined : JSON.stringify(body)
	}), [apiUrl]);
}

export function useUnreadNotifications(user) {
	const api = useApi();
	const [count, setCount] = useState(0);
	const load = useCallback(() => {
		api("/v2/stream-notifications/unread-count").then(r => setCount(r.unreadNotifications || 0)).catch(() => {});
	}, [api]);
	useEffect(() => {
		if (!user) { setCount(0); return; }
		load();
		const t = setInterval(load, 60000); // socket down fallback
		const off = subscribe("NotificationStream", d => {
			if (d && d.Type === "NotificationsRead") setCount(0);
			else load();
		});
		return () => { clearInterval(t); off(); };
	}, [user && user.id, load]);
	return [count, setCount];
}

export default function NotificationsPopover({ open, anchorRef, onRead }) {
	const api = useApi();
	const { apiUrl } = useConfigStore();
	const { user } = useAuthStore();
	const [items, setItems] = useState(null);
	const [updates, setUpdates] = useState({});
	const [view, setView] = useState("main"); // main | gameUpdates
	const loadUpdatesRef = useRef(null);
	const [more, setMore] = useState(false);
	const [busy, setBusy] = useState(false);
	const scroller = useRef(null);

	const load = useCallback(async (start) => {
		setBusy(true);
		const rows = await api("/v2/stream-notifications/get-recent?startIndex=" + start + "&maxRows=" + PAGE).catch(() => []);
		setItems(old => (start && old ? old.concat(rows) : rows));
		setMore(rows.length === PAGE);
		setBusy(false);
		if (rows.some(r => r.notificationSourceType === "GameUpdate") && loadUpdatesRef.current) loadUpdatesRef.current();
	}, [api]);

	const loadUpdates = useCallback(async () => {
		if (!user) return;
		try {
			const f = await apiCall(apiUrl("followings", "/v1/users/" + user.id + "/universes"));
			const ids = ((f && f.data) || []).map(x => x.universeId);
			if (!ids.length) return;
			const list = await api("/v2/stream-notifications/get-latest-game-updates?" + ids.map(i => "universeIds=" + i).join("&"));
			setUpdates(old => {
				const next = { ...old };
				(list || []).forEach(u => {
					next[u.universeId] = {
						...(old[u.universeId] || {}), universeId: u.universeId, rootPlaceId: u.rootPlaceId, updateMessage: u.content,
						createdOn: new Date(u.createdOn), createdOnKey: u.createdOnKey, gameName: u.universeName, truncatedGameName: truncName(u.universeName)
					};
				});
				return next;
			});
		} catch (e) { /* the cards keep their spinner */ }
	}, [user && user.id, api, apiUrl]);
	loadUpdatesRef.current = loadUpdates;

	const gameInteract = useCallback((m, type) => {
		if (!m || !m.createdOnKey) return;
		api("/v2/stream-notifications/game-update-notification-interacted", "POST", { universeId: m.universeId, createdOnKey: m.createdOnKey, interactionType: type, currentUserId: user ? user.id : 0 }).catch(() => {});
	}, [api, user && user.id]);

	async function setFollow(m, follow) {
		try {
			await apiCall(apiUrl("followings", "/v1/users/" + user.id + "/universes/" + m.universeId), { method: follow ? "POST" : "DELETE" });
			setUpdates(old => ({ ...old, [m.universeId]: { ...old[m.universeId], isUnfollowed: !follow } }));
			if (!follow) gameInteract(m, "Unfollowed");
		} catch (e) { /* stays as is */ }
	}

	useEffect(() => { if (!open) setView("main"); }, [open]);

	useEffect(() => {
		if (!open) return;
		load(0);
		api("/v2/stream-notifications/clear-unread", "POST").then(() => onRead && onRead()).catch(() => {});
	}, [open]);

	useEffect(() => {
		if (!open) return undefined;
		return subscribe("NotificationStream", d => {
			if (d && (d.Type === "NewNotification" || d.Type === "NotificationRevoked")) load(0);
		});
	}, [open, load]);

	function onScroll() {
		const el = scroller.current;
		if (!el || busy || !more) return;
		if (el.scrollTop + el.clientHeight >= el.scrollHeight - 20) load(items.length);
	}

	function interact(n) {
		if (n.isInteracted) return;
		setItems(list => list.map(x => (x.id === n.id ? { ...x, isInteracted: true } : x)));
		api("/v2/stream-notifications/mark-interacted", "POST", { eventId: n.id }).catch(() => {});
	}

	async function friendAction(n, accept) {
		const id = n.metadataCollection[0].SenderUserId;
		interact(n);
		try {
			await apiCall(apiUrl("friends", "/v1/users/" + id + (accept ? "/accept-friend-request" : "/decline-friend-request")), { method: "POST" });
			if (accept) setItems(list => list.map(x => (x.id === n.id ? { ...x, metadataCollection: [{ ...x.metadataCollection[0], IsAccepted: true }] } : x)));
			else setItems(list => list.filter(x => x.id !== n.id));
		} catch (e) { /* card stays as it was */ }
	}

	function chat(userId) {
		window.dispatchEvent(new CustomEvent("rophix:chat-with", { detail: { userId } }));
	}

	return (
		<Popover open={open} anchorRef={anchorRef} className="notification-popover" arrow={false}>
			<div id="notification-stream-base-view" className="notification-stream-base gotham-font">
				<div id="notification-stream-container" className="notification-stream-content">
					<div className="notification-stream-wrap open">
						<div className="notification-stream-container">
								<div className="notification-content-view" id="notification-main-view" style={view === "main" ? undefined : { display: "none" }}>
								<div className="notification-stream-header">
									<span className="text-label font-caption-header">{T("Feature.Chat:Label.ConversationNotifications")}</span>
									<a className="text-link font-caption-header" href="/my/account#!/notifications">{T("Common.AlertsAndOptions:Label.sSettings")}</a>
								</div>
								<div id="notification-stream-body" className={"notification-stream-body" + (items && items.length === 0 ? " notification-stream-body-height" : "")}>
									{items === null ? (
										<div className="notification-stream-loading"><span className="spinner spinner-sm" /></div>
									) : items.length > 0 ? (
										<div className="notification-stream-data">
											<div id="notification-stream-scrollbar" className="rbx-scrollbar notification-stream-scrollbar" ref={scroller} onScroll={onScroll}>
												<ul className="notification-stream-list">
														{withGameUpdates(items).map(n => (
															<li key={n.id} id={"notification-stream-" + n.id} className={"notification-stream-item" + (n.isInteracted ? "" : " unInteracted") + (n.notificationSourceType === "GameUpdate" ? " game-update" : "")}>
																{n.notificationSourceType === "GameUpdate"
																	? <GameUpdate n={n} updates={updates} onInteract={gameInteract} onFollow={setFollow} onViewAll={() => {
																		setView("gameUpdates");
																		Object.values(updates).forEach(m => gameInteract(m, "Seen"));
																	}} />
																	: <Item n={n} onInteract={interact} onFriend={friendAction} onChat={chat} />}
															</li>
														))}
												</ul>
												{busy && <div className="notifications-lazy-loading"><span className="spinner spinner-sm" /></div>}
											</div>
										</div>
									) : (
										<div className="container-empty">
											<div className="notification-stream-empty" />
											<div><span className="text">{T("Rophix.Notifications:Label.NoNotifications")}</span></div>
										</div>
										)}
									</div>
								</div>
								{view === "gameUpdates" && (
									<div className="notification-content-view game-updates">
										<div className="notification-stream-header">
											<a className="back-icon icon-left" onClick={() => setView("main")} />
											<span className="text-label small text game-updates-header" onClick={() => setView("main")}>{S.allNotifications}</span>
										</div>
										<div id="notification-stream-body" className="notification-stream-body game-updates">
											<div className="notification-stream-data">
												<div id="notification-stream-scrollbar" className="rbx-scrollbar notification-stream-scrollbar">
													<ul className="notification-stream-list">
														{Object.values(updates).sort((a, b) => b.createdOn - a.createdOn).map(m => (
															<li key={m.universeId} className="border-bottom notification-stream-item unInteracted game-update">
																<GameUpdate model={m} updates={updates} onInteract={gameInteract} onFollow={setFollow} />
															</li>
														))}
													</ul>
												</div>
											</div>
										</div>
									</div>
								)}
							</div>
						</div>
					</div>
				</div>
			</Popover>
	);
}

function Item({ n, onInteract, onFriend, onChat }) {
	const m = (n.metadataCollection && n.metadataCollection[0]) || {};
	const date = <div className="text-date-hint">{full(n.eventDate)}</div>;

	if (n.notificationSourceType === "GroupJoinRequestAccepted") {
		const link = "/groups/" + m.AccepterGroupId + "/" + String(m.AccepterGroupName || "group").replace(/[^a-zA-Z0-9]+/g, "-").replace(/^-+|-+$/g, "");
		const name = <a className="text-name small font-caption-header" href={link} onClick={() => onInteract(n)}>{m.AccepterGroupName}</a>;
		return (
			<div className="notification-item">
				<div className="notification-content-container">
					<div className="notification-image-container">
						<div title={m.AccepterGroupName}>
							<a href={link} onClick={() => onInteract(n)}><Thumb kind="group" id={m.AccepterGroupId} size="150x150" className="notification-icon" /></a>
						</div>
					</div>
					<div className="notification-item-content">
						<div className="notification-data-container">
							<span className="font-caption-body text notification-display-text">{fill(S.groupSingle, { groupOne: name })}</span>
							{date}
						</div>
					</div>
				</div>
			</div>
		);
	}

	const received = n.notificationSourceType === "FriendRequestReceived";
	const userId = received ? m.SenderUserId : m.AccepterUserId;
	const userName = received ? m.SenderUserName : m.AccepterUserName;
	const profile = "/users/" + userId + "/profile";
	const nameLink = <a className="text-name small font-caption-header" href={profile} onClick={() => onInteract(n)}>{userName}</a>;
	const text = fill(received && m.IsAccepted ? "{userOne}" : received ? S.sentSingle : S.acceptedSingle, { userOne: nameLink });
	const showAccept = received && !m.IsAccepted;
	const showChat = (received && m.IsAccepted) || !received;

	return (
		<div className="notification-item">
			<div className="notification-item-front">
				<div className="notification-content-container">
					<div className="notification-image-container">
						<div className="avatar avatar-headshot-sm" title={userName}>
							<a href={profile} onClick={() => onInteract(n)}><Thumb kind="headshot" id={userId} size="48x48" className="avatar-card-image" /></a>
						</div>
					</div>
					<div className="notification-item-content">
						<div className="notification-data-container font-caption-body">
							<span className="small text notification-display-text">{text}</span>
							{date}
						</div>
					</div>
				</div>
				{(showAccept || showChat) && (
					<div className="notification-action-container">
						{showAccept && <button className="btn-control-xs font-caption-header btn-min-width" id="ignore-fr-btn" onClick={() => onFriend(n, false)}>{T("Feature.Friends:Action.Ignore")}</button>}
						{showAccept && <button className="btn-primary-xs font-caption-header btn-min-width" id="accept-fr-btn" onClick={() => onFriend(n, true)}>{T("CommonUI.Controls:Action.Accept")}</button>}
						{showChat && <button className="btn-primary-xs roblox-popover-close font-caption-header btn-min-width" id="chat-btn" onClick={() => { onInteract(n); onChat(userId); }}>{T("Feature.Chat:Heading.Chat")}</button>}
					</div>
				)}
			</div>
		</div>
	);
}

function withGameUpdates(items) {
	const games = items.filter(n => n.notificationSourceType === "GameUpdate");
	if (!games.length) return items;
	const seen = {};
	const collection = [];
	let newest = games[0];
	games.forEach(n => {
		if (new Date(n.eventDate) > new Date(newest.eventDate)) newest = n;
		(n.metadataCollection || []).forEach(m => {
			if (!seen[m.UniverseId]) { seen[m.UniverseId] = true; collection.push(m); }
		});
	});
	const merged = { ...newest, metadataCollection: collection, eventCount: collection.length, isInteracted: games.every(n => n.isInteracted) };
	const out = [];
	items.forEach(n => {
		if (n.notificationSourceType !== "GameUpdate") out.push(n);
		else if (n === newest) out.push(merged);
	});
	return out;
}

function GameUpdate({ n, model, updates, onInteract, onFollow, onViewAll }) {
	const [menu, setMenu] = useState(false);
	const coll = n ? n.metadataCollection || [] : [];
	const aggregated = !model && coll.length > 1;
	const first = coll[0];
	const m = model || (first && (updates[first.UniverseId] ||
		{ universeId: first.UniverseId, rootPlaceId: first.RootPlaceId, gameName: first.GameName, truncatedGameName: truncName(first.GameName) }));
	const seenKey = !aggregated && !model && m ? m.createdOnKey : null;
	useEffect(() => { if (seenKey) onInteract(m, "Seen"); }, [seenKey]);
	useEffect(() => {
		if (!menu) return undefined;
		const close = () => setMenu(false);
		document.addEventListener("click", close);
		return () => document.removeEventListener("click", close);
	}, [menu]);
	if (!m) return null;
	const link = "/games/" + m.rootPlaceId + "?originatorType=GameUpdateNotification&originatorId=" + (m.createdOn ? m.createdOn.getTime() : "");
	const go = () => { onInteract(m, "Played"); window.location.href = link; };
	const icon = (
		<div className="notification-image-container">
			<div className="card-plain" title={m.gameName}>
				<a onClick={go}><Thumb kind="gameicon" id={m.universeId} size="150x150" className="game-icon placeholder-asset-icon" /></a>
			</div>
		</div>
	);
	const bold = t => <span className="font-bold font-caption-header">{t}</span>;

	if (aggregated) {
		const a = updates[coll[0].UniverseId] || {}, b = updates[coll[1].UniverseId] || {};
		const others = n.eventCount - 2;
		const slots = { gameOne: bold(a.gameName || coll[0].GameName), gameTwo: bold(b.gameName || coll[1].GameName), otherCount: others === 1 ? "1 other game" : others + " other games" };
		const text = fill(others === 0 ? S.updatesDouble : S.updatesMultiple, slots);
		const newest = Object.values(updates).reduce((x, y) => (!x || y.createdOn > x.createdOn ? y : x), null);
		return (
			<div className="notification-item">
				<div className="game-update-notification-container">
					{icon}
					<div className="notification-item-content aggregated" onClick={onViewAll}>
						<div className="notification-data-container">
							<span className="small text notification-display-text">{text}</span>
							<div className="text-secondary text-date-hint">{newest ? full(newest.createdOn) : full(n.eventDate)}</div>
							<span className="icon-right" />
						</div>
					</div>
				</div>
			</div>
		);
	}

	return (
		<div className="notification-item">
			<div className={"game-update-notification-container" + (menu ? " active" : "")}>
				{!m.isUnfollowed && icon}
				{!m.isUnfollowed && (
					<div className="notification-item-content">
						<a className="more-link" onClick={e => { e.stopPropagation(); setMenu(!menu); }}><span className="icon-more-gray-vertical" /></a>
						{menu && (
							<div className="popover bottom game-update-action-menu" style={{ display: "block", right: 0, left: "auto", top: 24 }} onClick={e => e.stopPropagation()}>
								<div className="popover-content">
									<ul className="dropdown-menu" role="menu">
										<li><a className="unfollow-link" onClick={() => { setMenu(false); onFollow(m, false); }}><span className="action-icon icon-follow-game-gray" /><span>{fill(S.unfollowGame, { gameName: m.truncatedGameName })}</span></a></li>
										<li><a className="report-abuse-link" href={"/abusereport/gameupdate?id=" + m.universeId + "&redirectUrl=" + encodeURIComponent(window.location.href)}><span className="action-icon icon-report-darkgray" /><span>{T("Feature.GameDetails:Label.ReportAbuse")}</span></a></li>
										<li className="li-cancel-link"><a className="cancel-link" onClick={() => setMenu(false)}><span className="action-icon icon-close" /><span>{T("CommonUI.Controls:Action.Cancel")}</span></a></li>
									</ul>
								</div>
							</div>
						)}
						<div className="notification-data-container single-game-update">
							<span className="small text notification-display-text">
								<a className="text-name small font-caption-header" onClick={go}> {m.truncatedGameName} </a> : {m.updateMessage}
							</span>
							{!m.updateMessage && <span className="spinner spinner-sm" />}
							<div className="text-secondary text-date-hint">{m.createdOn ? full(m.createdOn) : n ? full(n.eventDate) : ""}</div>
						</div>
					</div>
				)}
				{m.isUnfollowed && (
					<div>
						<div className="unfollowed-game-update-notification small text">
							<span>{fill(S.unfollowedGame, { gameName: m.truncatedGameName })}</span><a className="undo-unfollow-link text-link small" onClick={() => onFollow(m, true)}>{T("Feature.GameDetails:Action.Undo")}</a>
						</div>
					</div>
				)}
			</div>
		</div>
	);
}
