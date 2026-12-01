import React, { useCallback, useEffect, useState } from "react";
import { useParams } from "react-router-dom";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import { TooltipTrigger } from "../../components/layout/tooltipTrigger";
import NotFound from "../errors/404";
import "../../styles/pages/friends.css";

import { T, SITE_NAME } from "../../i18n";
const PER_PAGE = 18;
const STATUS_ICONS = { 0: "icon-offline", 1: "icon-online", 2: "icon-game", 3: "icon-studio" };
const TABS = [
	{ key: "friends", label: T("Feature.Friends:Heading.Friends"), tooltip: T("Feature.Friends:Message.FriendsTabTooltip") },
	{ key: "following", label: T("Feature.Friends:Label.Following"), tooltip: T("Feature.Friends:Message.FollowingTabTooltip") },
	{ key: "followers", label: T("Feature.Friends:Label.Followers"), tooltip: T("Feature.Friends:Message.FollowerTabTooltip") },
	{ key: "friend-requests", label: T("Feature.Friends:Label.Requests"), tooltip: T("Feature.Friends:Message.FriendsTabTooltip"), own: true }
];

function readTab(own) {
	const h = (window.location.hash || "").replace(/^#!?\/?/, "");
	const t = TABS.find(x => x.key === h && (own || !x.own));
	return t ? t.key : "friends";
}

export default function Friends() {
	const params = useParams();
	const { user } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const api = useCallback((service, path, method, body) => apiCall(apiUrl(service, path), {
		method: method || "GET",
		body: body === undefined ? undefined : JSON.stringify(body)
	}), [apiUrl]);

	const targetId = params.id ? Number(params.id) : user ? user.id : 0;
	const own = !!user && user.id === targetId;
	const [target, setTarget] = useState(undefined);
	const [tab, setTab] = useState(() => readTab(own));
	const [rows, setRows] = useState(null);
	const [counts, setCounts] = useState({});
	const [presence, setPresence] = useState({});
	const [page, setPage] = useState(0);
	const [menu, setMenu] = useState(null);
	const [unfollowed, setUnfollowed] = useState({});

	useEffect(() => {
		const on = () => setTab(readTab(own));
		window.addEventListener("hashchange", on);
		on();
		return () => window.removeEventListener("hashchange", on);
	}, [own]);

	// deleted or missing users 404
	useEffect(() => {
		if (!targetId) { setTarget(null); return; }
		let dead = false;
		api("users", "/v1/users/" + targetId).then(u => { if (!dead) setTarget(u); }).catch(() => { if (!dead) setTarget(null); });
		return () => { dead = true; };
	}, [targetId]);

	const loadCounts = useCallback(() => {
		if (!targetId) return;
		Promise.all([
			api("friends", "/v1/users/" + targetId + "/friends/count").catch(() => null),
			api("friends", "/v1/users/" + targetId + "/followings/count").catch(() => null),
			api("friends", "/v1/users/" + targetId + "/followers/count").catch(() => null),
			own ? api("friends", "/v1/user/friend-requests/count").catch(() => null) : Promise.resolve(null)
		]).then(([a, b, c, d]) => setCounts({
			friends: a ? a.count : 0, following: b ? b.count : 0, followers: c ? c.count : 0, "friend-requests": d ? d.count : 0
		}));
	}, [targetId, own]);
	useEffect(loadCounts, [loadCounts]);

	const load = useCallback(() => {
		if (!targetId) return;
		setRows(null);
		const path = tab === "friends" ? "/v1/users/" + targetId + "/friends"
			: tab === "following" ? "/v1/users/" + targetId + "/followings"
			: tab === "followers" ? "/v1/users/" + targetId + "/followers"
			: "/v1/my/friends/requests?limit=100";
		api("friends", path)
			.then(r => setRows((r.data || []).map(x => (tab === "friend-requests" ? x.user : x))))
			.catch(() => setRows([]));
	}, [targetId, tab]);
	useEffect(() => { setPage(0); setMenu(null); setUnfollowed({}); load(); }, [load]);

	const list = rows || [];
	const pages = Math.max(1, Math.ceil(list.length / PER_PAGE));
	const shown = list.slice(page * PER_PAGE, page * PER_PAGE + PER_PAGE);
	const ids = shown.filter(u => !u.isDeleted).map(u => u.id).join(",");

	useEffect(() => {
		if (!ids) return;
		let dead = false;
		api("presence", "/v1/presence/users", "POST", { userIds: ids.split(",").map(Number) })
			.then(r => { if (!dead) setPresence(m => { const n = { ...m }; (r.userPresences || []).forEach(x => { n[x.userId] = x; }); return n; }); })
			.catch(() => {});
		return () => { dead = true; };
	}, [ids]);

	useEffect(() => {
		if (!menu) return;
		const close = e => { if (!(e.target.closest && e.target.closest(".avatar-card-menu"))) setMenu(null); };
		document.addEventListener("mousedown", close);
		return () => document.removeEventListener("mousedown", close);
	}, [menu]);

	async function unfriend(u) {
		setMenu(null);
		await api("friends", "/v1/users/" + u.id + "/unfriend", "POST", {}).catch(() => {});
		setRows(r => (r || []).filter(x => x.id !== u.id));
		loadCounts();
	}

	async function toggleFollow(u) {
		setMenu(null);
		const off = !!unfollowed[u.id];
		await api("friends", "/v1/users/" + u.id + (off ? "/follow" : "/unfollow"), "POST", {}).catch(() => {});
		setUnfollowed(m => ({ ...m, [u.id]: !off }));
		loadCounts();
	}

	async function answer(u, accept) {
		await api("friends", "/v1/users/" + u.id + (accept ? "/accept-friend-request" : "/decline-friend-request"), "POST", {}).catch(() => {});
		setRows(r => (r || []).filter(x => x.id !== u.id));
		loadCounts();
	}

	async function ignoreAll() {
		await api("friends", "/v1/user/friend-requests/decline-all", "POST", {}).catch(() => {});
		setRows([]);
		loadCounts();
	}

	useEffect(() => {
		if (target) document.title = "Friends - " + SITE_NAME;
	}, [target]);

	if (target === undefined) return null;
	if (target === null) return <NotFound />;

	const tabs = TABS.filter(t => own || !t.own);
	const cur = tabs.find(t => t.key === tab) || tabs[0];
	const total = counts[tab] || 0;

	return (
		<div id="friends-container">
			<div className="row page-content">
				<div className="page-header section">
					<div className="container-header">
						<h1 className="friends-title">{own ? T("Feature.Friends:Heading.MyConnections") : T("Feature.Friends:Heading.UsersFriends", { username: target.name })}</h1>
					</div>
				</div>
				<div className="rbx-tabs-horizontal rbx-scrollable-tabs-horizontal">
					<ul className="nav nav-tabs" role="tablist">
						{tabs.map(t => (
							<li key={t.key} id={t.key === "friend-requests" ? "requests" : t.key} role="tab" className={"rbx-tab" + (own ? "" : " subtract-item")}>
								<a className={"rbx-tab-heading" + (t.key === tab ? " active" : "")} href={window.location.pathname + "#!/" + t.key} aria-current={t.key === tab ? "page" : undefined}>
									<span className="text-lead">{t.label}</span>
									<span className="rbx-tab-subtitle" />
								</a>
							</li>
						))}
					</ul>
					<div className="tab-content rbx-tab-content">
						<div role="tabpanel" className={"tab-pane active" + (own ? "" : " subtract-item")}>
							<div className="friends-content section">
								<div className="container-header">
									<h3 className="friends-subtitle">{cur.label} ({total})</h3>
									{tab === "friend-requests" && total > 0 && (
										<button type="button" className="btn-control-xs ignore-button see-all-link" onClick={ignoreAll}>{T("CommonUI.Controls:Action.IgnoreAll")}</button>
									)}
									<span className="tooltip-container">
										<TooltipTrigger content={cur.tooltip}><span className="icon-moreinfo" /></TooltipTrigger>
									</span>
								</div>

								{rows === null ? <div className="spinner spinner-default" /> : (
									<ul className="hlist avatar-cards">
										{shown.map(u => {
											const pr = presence[u.id] || { userPresenceType: u.isOnline ? 1 : 0 };
											const type = u.isDeleted ? 0 : pr.userPresenceType || 0;
											const href = "/users/" + u.id + "/profile";
											const showWhere = tab === "friends" || tab === "following";
											const where = type === 0 ? T("Common.Presence:Label.Offline") : pr.lastLocation || T(type === 2 ? "Common.Presence:Label.Playing" : "Common.Presence:Label.Online"); // in game with the server hidden: no place name
											const gameLink = type === 2 && pr.placeId ? "/games/" + pr.placeId : null;
											const followMenu = tab === "following" && own;
											const unfriendMenu = tab === "friends" && own && u.isDeleted;
											const name = u.isDeleted ? T("Feature.NotApproved:Heading.AccountDeleted") : u.name;
											return (
												<li key={u.id} id={u.id} className="list-item avatar-card">
													<div className="avatar-card-container">
														<div className="avatar-card-content">
															<div className="avatar avatar-card-fullbody">
																<a href={u.isDeleted ? undefined : href} className="avatar-card-link">
																	<span className={"thumbnail-2d-container avatar-card-image" + (u.isDeleted ? " icon-broken" : "")}>
																		{!u.isDeleted && <Thumb kind="headshot" id={u.id} size="150x150" alt="" />}
																	</span>
																</a>
																<div className="avatar-status"><span className={STATUS_ICONS[type] || STATUS_ICONS[0]} /></div>
															</div>
															<div className={"avatar-card-caption" + (followMenu || unfriendMenu ? " avatar-card-caption-with-menu" : "")}>
																{u.isDeleted
																	? <span className="text-overflow avatar-name">{name}</span>
																	: <a href={href} className="text-overflow avatar-name">{name}</a>}
																{showWhere && !u.isDeleted && (
																	<div className="avatar-card-label">
																		{gameLink ? <a className="text-link" href={gameLink}>{where}</a> : where}
																	</div>
																)}
																{tab === "following" && unfollowed[u.id] && <div className="avatar-card-label">{T("Feature.Friends:Label.Unfollowed")}</div>}
															</div>
														</div>
														{(followMenu || unfriendMenu) && (
															<div className="avatar-card-menu">
																<span className="icon-more" role="button" tabIndex={0}
																	onClick={() => setMenu(m => (m === u.id ? null : u.id))}
																	onKeyDown={e => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); setMenu(m => (m === u.id ? null : u.id)); } }} />
																{menu === u.id && (
																	<ul className="dropdown-menu" role="menu">
																		{followMenu && (
																			<li className={unfollowed[u.id] ? "friend-follow" : "friend-unfollow"}>
																				<a href="#" role="menuitem" onClick={e => { e.preventDefault(); toggleFollow(u); }}>{unfollowed[u.id] ? T("Feature.Profile:Action.Follow") : T("Feature.Profile:Action.Unfollow")}</a>
																			</li>
																		)}
																		{unfriendMenu && (
																			<li className="friend-unfriend">
																				<a href="#" role="menuitem" onClick={e => { e.preventDefault(); unfriend(u); }}>{T("Feature.Friends:Action.Unfriend")}</a>
																			</li>
																		)}
																	</ul>
																)}
															</div>
														)}
														{tab === "friend-requests" && own && (
															<div className="avatar-card-btns">
																<button type="button" className="btn-secondary-md ignore-friend" onClick={() => answer(u, false)}>{T("Feature.Friends:Action.Ignore")}</button>
																<button type="button" className="btn-cta-md accept-friend" onClick={() => answer(u, true)}>{T("CommonUI.Controls:Action.Accept")}</button>
															</div>
														)}
													</div>
												</li>
											);
										})}
									</ul>
								)}

								{rows && list.length > PER_PAGE && (
									<div className="pager-holder">
										<ul className="pager">
											<li className={"pager-prev" + (page > 0 ? "" : " disabled")}>
												<button type="button" className="pager-btn" disabled={page === 0} onClick={() => setPage(p => p - 1)}><span className="icon-left" /></button>
											</li>
											<li className="pager-cur"><span id="rbx-current-page">{page + 1}</span></li>
											<li className={"pager-next" + (page < pages - 1 ? "" : " disabled")}>
												<button type="button" className="pager-btn" disabled={page >= pages - 1} onClick={() => setPage(p => p + 1)}><span className="icon-right" /></button>
											</li>
										</ul>
									</div>
								)}
							</div>
						</div>
					</div>
				</div>
			</div>
		</div>
	);
}
