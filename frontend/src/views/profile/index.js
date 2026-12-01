import React, { useCallback, useEffect, useState } from "react";
import ProfileGames from "./games";
import { useParams } from "react-router-dom";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import Thumb3d, { use3dPref, webglOk } from "../../components/common/thumb/three";
import Modal from "../../components/common/modal";
import ConfirmModal from "../../components/common/confirmModal";
import Ad from "../../components/common/ad";
import { slug } from "../catalog/constants";

const ROBLOX_BADGE_ICONS = {
	1: "icon-badge-administrator", 2: "icon-badge-friendship", 3: "icon-badge-combat-initiation", 4: "icon-badge-warrior",
	5: "icon-badge-bloxxer", 6: "icon-badge-homestead", 7: "icon-badge-bricksmith", 8: "icon-badge-inviter",
	11: "icon-badge-builders-club", 12: "icon-badge-veteran", 14: "icon-badge-ambassador", 15: "icon-badge-turbo-builders-club",
	16: "icon-badge-outrageous-builders-club", 17: "icon-badge-official-model-maker", 18: "icon-badge-welcome-to-the-club",
};
import "../../styles/pages/profile/jan2021.css";
import "../../styles/common/peoplelist.css";
import { openTradeWindow } from "../trades/shared";
import { subscribe } from "../../utils/realtime";
import { useLauncher } from "../../components/common/launcher";

import { T, SITE_NAME } from "../../i18n";

function abbreviate(n) {
	n = Number(n) || 0;
	if (n < 1000) return String(n);
	const units = [[1e9, "B"], [1e6, "M"], [1e3, "K"]];
	for (const [v, u] of units) {
		if (n >= v) {
			const x = n / v;
			return (x < 10 ? Math.floor(x * 10) / 10 : Math.floor(x)) + u + "+";
		}
	}
	return String(n);
}

function linkify(text) {
	const parts = text.split(/(https?:\/\/(?:[\w-]+\.)*rophix\.lol[^\s]*)/g);
	return parts.map((p, i) => i % 2
		? <a key={i} className="text-link" href={p} target="_blank" rel="noopener noreferrer">{p.replace(/^https?:\/\//, "")}</a>
		: p);
}

const PER_PAGE = 8; // accoutrements per slider page

export default function Profile() {
	const { id } = useParams();
	const userId = Number(id);
	const { user } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const api = useCallback((service, path, method, body) => apiCall(apiUrl(service, path), {
		method: method || "GET",
		body: body === undefined ? undefined : JSON.stringify(body)
	}), [apiUrl]);

	const [info, setInfo] = useState(null);
	const [missing, setMissing] = useState(false);
	const [status, setStatus] = useState("");
	const [counts, setCounts] = useState({ friends: 0, followers: 0, followings: 0 });
	const [premium, setPremium] = useState(false);
	const [rel, setRel] = useState("NotFriends");
	const [following, setFollowing] = useState(false);
	const [wearing, setWearing] = useState([]);
	const [avatarState, setAvatarState] = useState("Pending");
	const [wearPage, setWearPage] = useState(0);
	const [collections, setCollections] = useState([]);
	const [groups, setGroups] = useState([]);
	const [groupsGrid, setGroupsGrid] = useState(false);
	const [groupIdx, setGroupIdx] = useState(0);
	const [robloxBadges, setRobloxBadges] = useState([]);
	const [badgesMore, setBadgesMore] = useState(false);
	const [badges, setBadges] = useState([]);
	const [tab, setTab] = useState("about");
	const [games, setGames] = useState(null);
	const [moreOpen, setMoreOpen] = useState(false);
	const [blocked, setBlocked] = useState(false);
	const [blockAsk, setBlockAsk] = useState(false);
	const [statusForm, setStatusForm] = useState(false);
	const [statusInput, setStatusInput] = useState("");
	const [statusBusy, setStatusBusy] = useState(false);
	const [statusError, setStatusError] = useState("");
	const [error, setError] = useState("");
	const [compose, setCompose] = useState(null);
	const [pref, setPref] = use3dPref();
	const [gl] = useState(webglOk);
	const is3d = gl && pref;

	const me = user && user.id;
	const own = me === userId;

	// public data
	useEffect(() => {
		let dead = false;
		const get = (s, p) => api(s, p).catch(() => null);
		setInfo(null);
		setMissing(false);
		setTab("about");
		setWearPage(0);
		setGroupIdx(0);
		api("users", "/v1/users/" + userId).then(u => { if (!dead) setInfo(u); }).catch(() => { if (!dead) setMissing(true); });
		get("users", "/v1/users/" + userId + "/status").then(s => { if (!dead && s) setStatus(s.status || ""); });
		Promise.all([
			get("friends", "/v1/users/" + userId + "/friends/count"),
			get("friends", "/v1/users/" + userId + "/followers/count"),
			get("friends", "/v1/users/" + userId + "/followings/count"),
		]).then(([a, b, c]) => {
			if (!dead) setCounts({ friends: (a && a.count) || 0, followers: (b && b.count) || 0, followings: (c && c.count) || 0 });
		});
		get("avatar", "/v1/users/" + userId + "/currently-wearing").then(async w => {
			const ids = (w && w.assetIds) || [];
			let names = {};
			if (ids.length) {
				const d = await api("catalog", "/v1/catalog/items/details", "POST", { items: ids.map(x => ({ itemType: "Asset", id: x })) }).catch(() => null);
				((d && d.data) || []).forEach(x => { names[x.id] = x.name; });
			}
			if (!dead) setWearing(ids.map(x => ({ id: x, name: names[x] || "" })));
		});
		get("inventory", "/v1/users/" + userId + "/profile-collections").then(c => { if (!dead) setCollections((c && c.data) || []); });
		get("groups", "/v1/users/" + userId + "/groups/roles").then(g => { if (!dead) setGroups((g && g.data) || []); });
		get("accountinformation", "/v1/users/" + userId + "/roblox-badges").then(b => { if (!dead) setRobloxBadges(Array.isArray(b) ? b : []); });
		get("badges", "/v1/users/" + userId + "/badges?limit=10&sortOrder=Desc").then(b => { if (!dead) setBadges((b && b.data) || []); });
		return () => { dead = true; };
	}, [userId]);

	// viewer relationship
	useEffect(() => {
		if (!me || own) return;
		let dead = false;
		api("friends", "/v1/users/" + me + "/friends/statuses?userIds=" + userId)
			.then(r => { if (!dead) setRel((r && r.data && r.data[0] && r.data[0].status) || "NotFriends"); }).catch(() => {});
		api("friends", "/v1/user/following-exists?userId=" + userId + "&followerUserId=" + me)
			.then(r => { if (!dead) setFollowing(!!(r && r.isFollowing)); }).catch(() => {});
		api("premiumfeatures", "/v1/users/" + userId + "/validate-membership")
			.then(r => { if (!dead) setPremium(r === true); }).catch(() => {});
		return () => { dead = true; };
	}, [me, userId]);

	useEffect(() => {
		if (!own) return;
		api("premiumfeatures", "/v1/users/" + userId + "/validate-membership").then(r => setPremium(r === true)).catch(() => {});
	}, [own, userId]);

	useEffect(() => {
		if (info) document.title = info.name + " - " + SITE_NAME;
	}, [info]);

	async function act(fn) {
		setError("");
		try {
			await fn();
		} catch (e) {
			setError((e && e.message) || T("CommonUI.Messages:Response.SomethingWentWrong"));
		}
	}

	const addFriend = () => act(async () => { await api("friends", "/v1/users/" + userId + "/request-friendship", "POST", {}); setRel("RequestSent"); });
	const accept = () => act(async () => { await api("friends", "/v1/users/" + userId + "/accept-friend-request", "POST", {}); setRel("Friends"); setCounts(c => ({ ...c, friends: c.friends + 1 })); });
	const unfriend = () => act(async () => { await api("friends", "/v1/users/" + userId + "/unfriend", "POST", {}); setRel("NotFriends"); setCounts(c => ({ ...c, friends: Math.max(0, c.friends - 1) })); });
	useEffect(() => {
		if (!me || String(me) === String(userId)) return;
		api("accountsettings", "/v1/users/get-blocked-users").then(r => setBlocked((r.blockedUserIds || []).map(String).includes(String(userId)))).catch(() => { });
	}, [me, userId]);
	const [friendList, setFriendList] = useState(null);
	const [presence, setPresence] = useState({});
	useEffect(() => {
		let dead = false;
		setFriendList(null); setPresence({});
		api("friends", "/v1/users/" + userId + "/friends").then(async r => {
			const list = ((r && r.data) || []).filter(f => !f.isDeleted);
			if (dead) return;
			setFriendList(list);
			const p = await api("presence", "/v1/presence/users", "POST", { userIds: [Number(userId), ...list.slice(0, 9).map(f => f.id)] }).catch(() => null);
			if (dead || !p) return;
			const m = {}; (p.userPresences || []).forEach(x => { m[x.userId] = x; }); setPresence(m);
		}).catch(() => { if (!dead) setFriendList([]); });
		return () => { dead = true; };
	}, [userId]);
	useEffect(() => subscribe("PresenceBulkNotifications", list => {
		setPresence(m => { const n = { ...m }; (Array.isArray(list) ? list : []).forEach(x => { n[x.userId] = x; }); return n; });
	}), []);
	const STATUS_ICON = { 1: "icon-online", 2: "icon-game", 3: "icon-studio" };
	const statusOf = id => STATUS_ICON[(presence[id] || {}).userPresenceType];
	// like the ProfileHeader bundle: in game and the place came back (presence only names it when their "who can join me" lets you in)
	const here = presence[Number(userId)] || {};
	const canFollow = !!me && String(me) !== String(userId) && here.userPresenceType === 2 && here.rootPlaceId != null;
	const [launch, launcher] = useLauncher(msg => setError(msg));
	const joinGame = () => launch("play", { placeId: here.placeId || here.rootPlaceId, request: "RequestFollowUser&userId=" + userId });

	const [social, setSocial] = useState([]);
	useEffect(() => {
		setSocial([]);
		api("accountinformation", "/v1/users/" + userId + "/promotion-channels").then(r => setSocial(
			[["Facebook", r.facebook], ["Twitter", r.twitter], ["YouTube", r.youtube], ["Twitch", r.twitch]].filter(x => x[1])
		)).catch(() => { });
	}, [userId]);
	const toggleBlock = () => act(async () => {
		await api("accountsettings", "/v1/users/" + userId + (blocked ? "/unblock" : "/block"), "POST", {});
		setBlocked(!blocked);
		setBlockAsk(false);
	});

	const follow = () => act(async () => {
		setMoreOpen(false);
		await api("friends", "/v1/users/" + userId + (following ? "/unfollow" : "/follow"), "POST", {});
		setCounts(c => ({ ...c, followers: Math.max(0, c.followers + (following ? -1 : 1)) }));
		setFollowing(!following);
	});

	async function saveStatus() {
		const text = statusInput.trim();
		if (!text) { setStatusForm(false); return; }
		setStatusBusy(true);
		setStatusError("");
		try {
			const r = await api("users", "/v1/users/" + userId + "/status", "PATCH", { status: text });
			setStatus((r && r.status) || text);
			setStatusForm(false);
		} catch (e) {
			setStatusError(e && e.status === 429 ? T("Rophix.Profile:Label.YouAreChangingYourStatusToo") : T("Rophix.Profile:Label.AnErrorOccurredWhileUpdatingYour"));
		}
		setStatusBusy(false);
	}

	async function sendMessage() {
		if (!compose.subject.trim() || !compose.body.trim()) return;
		setCompose({ ...compose, busy: true, error: "" });
		try {
			await api("privatemessages", "/v1/messages/send", "POST", { recipientId: userId, subject: compose.subject, body: compose.body });
			setCompose(null);
		} catch (e) {
			setCompose(c => ({ ...c, busy: false, error: (e && e.message) || T("Rophix.Profile:Label.MessageCouldNotBeSent") }));
		}
	}

	if (missing) {
		return (
			<div className="content">
				<div className="section-content-off">{T("Rophix.Inventory:Label.ThisUserDoesNotExist")}</div>
			</div>
		);
	}

	const name = info ? info.name : "";
	const display = info ? info.displayName || info.name : "";
	const pages = Math.ceil(wearing.length / PER_PAGE);
	const shownWear = wearing.slice(wearPage * PER_PAGE, wearPage * PER_PAGE + PER_PAGE);
	const description = info ? info.description || "" : "";
	const joined = info ? new Date(info.created).toLocaleDateString("en-US") : "";

	return (
		<div className="profile-page">
			<div id="Leaderboard-Abp" className="abp leaderboard-abp">
				<Ad slot={1} title="Roblox_Profile_Top_728x90" name="Roblox_Profile_Top_728x90" adSlot="Roblox_Profile_Top_728x90" />
			</div>

			<div className="profile-container">
				<div>
					<div className="section profile-header">
						<div className="section-content profile-header-content">
							<div className="profile-header-top">
								<div className="avatar avatar-headshot-lg card-plain profile-avatar-image">
									<span className="avatar-card-link avatar-image-link">
										<span className="thumbnail-2d-container avatar-card-image profile-avatar-thumb">
											<Thumb kind="headshot" id={userId} size="150x150" alt={name} />
										</span>
									</span>
									{statusOf(Number(userId)) && (here.userPresenceType === 2 && here.rootPlaceId != null
										? <a href={"/games/" + here.rootPlaceId + "/"} className={"avatar-status profile-avatar-status " + statusOf(Number(userId))} title={here.lastLocation || ""} />
										: <span className={"avatar-status profile-avatar-status " + statusOf(Number(userId))} title={here.lastLocation || ""} />)}
								</div>
								<div className="header-caption">
									<div className="header-names">
										<div className="header-title">
											{premium && <span className="icon-premium-medium" />}
											{premium && <span className="icon-premium-small" />}
											<h2 className="profile-name text-overflow">{display}</h2>
											<h3 className="profile-name text-overflow">{display}</h3>
										</div>
										{/* later 2021: @username under the display name */}
										{info && <div className="profile-display-name font-caption-body text text-overflow">@{name}</div>}
									</div>

									{/* user-status template */}
									<div>
										<div className={"header-userstatus" + (statusForm ? " display-form" : "")}>
											{status && !statusForm && (
												<div className="text header-userstatus-text">
													<span
														id="userStatusText"
														title={status}
														className={own ? "userstatus-editable" : ""}
														onClick={() => { if (own) { setStatusInput(status); setStatusForm(true); } }}
													>
														{"\"" + status + "\""}
													</span>
												</div>
											)}
											{own && statusForm && (
												<div className="form-horizontal" id="statusForm" role="form">
													<div className={"form-group form-has-feedback" + (statusError ? " form-has-error" : "")}>
														<textarea
															className="form-control input-field"
															id="txtStatusMessage"
															maxLength={254}
															placeholder={T("Feature.Profile:Message.ChangeStatus")}
															value={statusInput}
															autoFocus
															onChange={e => setStatusInput(e.target.value)}
															onKeyDown={e => {
																if (e.key === "Enter") { e.preventDefault(); saveStatus(); }
																if (e.key === "Escape") setStatusForm(false);
															}}
														/>
														<p className="form-control-label">{statusError || (statusInput.length + "/254")}</p>
													</div>
													{!statusBusy && <button className="btn-fixed-width btn-control-xs header-userstatus-share-button" onClick={saveStatus}>{T("CommonUI.Controls:Action.Save")}</button>}
													{statusBusy && <span className="spinner spinner-sm header-userstatus-share-progress" id="loadingImage" title={T("Feature.Profile:Message.Sharing")} />}
												</div>
											)}
										</div>
									</div>

									<div className="header-details">
										<ul className="details-info">
											<li>
												<div className="text-label font-caption-header">{T("Feature.PeopleList:Heading.Friends")}</div>
												<a className="text-name" href={"/users/" + userId + "/friends#!/friends"}>
													<span className="font-header-2" title={counts.friends.toLocaleString()}>{abbreviate(counts.friends)}</span>
												</a>
											</li>
											<li>
												<div className="text-label font-caption-header">{T("Feature.Profile:Label.Followers")}</div>
												<a className="text-name" href={"/users/" + userId + "/friends#!/followers"}>
													<span className="font-header-2" title={counts.followers.toLocaleString()}>{abbreviate(counts.followers)}</span>
												</a>
											</li>
											<li>
												<div className="text-label font-caption-header">{T("Feature.Profile:Label.Following")}</div>
												<a className="text-name" href={"/users/" + userId + "/friends#!/following"}>
													<span className="font-header-2" title={counts.followings.toLocaleString()}>{abbreviate(counts.followings)}</span>
												</a>
											</li>
										</ul>

										{me && !own && (
											<ul className="details-actions desktop-action">
												{rel !== "Friends" && (
													<li className="btn-friends">
														{rel === "RequestReceived" && <button className="btn-control-md" onClick={accept}>{T("CommonUI.Controls:Action.Accept")}</button>}
														{rel === "NotFriends" && <button className="btn-control-md" onClick={addFriend}>{T("CommonUI.Features:Label.AddFriend")}</button>}
														{rel === "RequestSent" && <button className="btn-control-md disabled">{T("Feature.Groups:Description.PendingTransaction")}</button>}
													</li>
												)}
												{rel === "Friends" && (
													<li className="btn-friends">
														<button className="btn-alert-md" id="unfriend-btn" onClick={unfriend}>{T("Feature.Profile:Action.Unfriend")}</button>
													</li>
												)}
												<li className="btn-messages" id="profile-message-btn">
													<button className="btn-control-md" onClick={() => setCompose({ subject: "", body: "", busy: false, error: "" })}>{T("Feature.Profile:Action.Message")}</button>
												</li>
												{canFollow && (
													<li className="btn-join-game" id="profile-join-game-btn">
														<button className="btn-primary-md" title={here.lastLocation || ""} onClick={joinGame}>{T("Feature.Profile:Action.JoinGame")}</button>
													</li>
												)}
											</ul>
										)}
										{!me && (
											<ul className="details-actions desktop-action">
												<li className="btn-friends"><button className="btn-control-md disabled" disabled>{T("CommonUI.Features:Label.AddFriend")}</button></li>
												<li className="btn-messages" id="profile-message-btn"><button className="btn-control-md" disabled>{T("Feature.Profile:Action.Message")}</button></li>
											</ul>
										)}
									</div>
								</div>
							</div>

							{error && <p className="text-error header-details-error">{error}</p>}

							{me && (
								<div id="profile-header-more" className="profile-header-more">
									<a id="popover-link" className="rbx-menu-item" onClick={() => setMoreOpen(!moreOpen)}>
										<span className="icon-more" />
									</a>
									{moreOpen && (
										<div className="popover bottom" style={{ display: "block", top: 24, right: 0, left: "auto" }}>
											<div className="arrow" style={{ left: "auto", right: 8 }} />
											<div className="popover-content">
												<ul className="dropdown-menu" role="menu">
													{own && (
														<>
															<li>
																<a tabIndex="0" role="button" id="profile-header-update-status" onClick={() => { setMoreOpen(false); setStatusInput(status); setStatusError(""); setStatusForm(true); }}>{T("Feature.Profile:Action.UpdateStatus")}</a>
															</li>
															<li>
																<a tabIndex="0" role="button" href={"/users/" + userId + "/inventory"}>{T("Feature.Item:Action.Inventory")}</a>
															</li>
															<li>
																<a tabIndex="0" role="button" href={"/users/" + userId + "/favorites"}>{T("Feature.GameDetails:Label.Favorites")}</a>
															</li>
														</>
													)}
													{!own && (
														<>
															<li id="profile-message-in-menu">
																<a tabIndex="0" role="button" id="profile-message" onClick={() => { setMoreOpen(false); setCompose({ subject: "", body: "", busy: false, error: "" }); }}>{T("Feature.Profile:Action.Message")}</a>
															</li>
															<li>
																<a tabIndex="0" role="button" id="profile-follow-user" onClick={follow}>{following ? T("Feature.Profile:Action.Unfollow") : T("Feature.Profile:Action.Follow")}</a>
															</li>
															<li>
																<a tabIndex="0" role="button" id="profile-trade-items" onClick={() => { setMoreOpen(false); openTradeWindow(userId); }}>{T("Rophix.Profile:Label.TradeItems")}</a>
															</li>
															<li>
																<a tabIndex="0" role="button" id="profile-block-user" onClick={() => { setMoreOpen(false); if (blocked) toggleBlock(); else setBlockAsk(true); }}>{blocked ? T("Feature.Profile:Action.UnblockUser") : T("Rophix.Profile:Label.BlockUser")}</a>
															</li>
														</>
													)}
												</ul>
											</div>
										</div>
									)}
								</div>
							)}
						</div>
					</div>

					<div className="rbx-tabs-horizontal">
						<ul id="horizontal-tabs" className="nav nav-tabs" role="tablist">
							{[["about", T("Feature.GameDetails:Label.About")], ["creations", T("Feature.Profile:Label.Creations")]].map(([k, label]) => (
								<li key={k} className={"rbx-tab" + (tab === k ? " active" : "")}>
									<a className="rbx-tab-heading" href={"#" + k} id={"tab-" + k} onClick={e => { e.preventDefault(); setTab(k); }}>
										<span className="text-lead">{label}</span>
										<span className="rbx-tab-subtitle" />
									</a>
								</li>
							))}
						</ul>

						<div className="tab-content rbx-tab-content">
							<div className={"tab-pane" + (tab === "about" ? " active" : "")} id="about">
								<div className="section profile-about">
									<div className="container-header">
										<h3>{T("Feature.GameDetails:Label.About")}</h3>
										{social.length > 0 && (
											<ul className="profile-social-networks">
												{social.map(([name, url]) => (
													<li key={name}>
														<a href={url} target="_blank" rel="noopener noreferrer nofollow" title={name} className={"profile-social " + name} />
													</li>
												))}
											</ul>
										)}
									</div>
									{description && (
										<div className="section-content remove-panel">
											<div className="profile-about-content toggle-target">
												<pre id="profile-about-text" className="text profile-about-text">
													<span className="profile-about-content-text linkify">{linkify(description)}</span>
												</pre>
											</div>
										</div>
									)}
									<div className="section-content remove-panel">
										<div className="border-top profile-about-footer">
											<a href={"/abusereport/UserProfile?id=" + userId} className="abuse-report-link abuse-report-modal">
												<span className="text-error">{T("Feature.GameDetails:Label.ReportAbuse")}</span>
											</a>
										</div>
									</div>
								</div>

								<div className="section profile-avatar">
									<div id="use-dynamic-thumbnail-lighting" className="hidden" />
									<div className="container-header">
										<h3>{T("Feature.Profile:Heading.CurrentlyWearing")}</h3>
									</div>
									<div className={"col-sm-6 section-content profile-avatar-left" + (avatarState === "Pending" ? " shimmer" : "")}>
										<div id="UserAvatar" className="thumbnail-holder" style={{ width: 300, height: 300 }}>
											{is3d
												? <Thumb3d kind="avatar" id={userId} className="thumbnail-span" onState={setAvatarState} />
												: (
													<span className="thumbnail-span">
														<Thumb kind="avatar" id={userId} size="352x352" alt={name} onState={setAvatarState} />
													</span>
												)}
											{gl && <span className="enable-three-dee btn-control btn-control-lg" onClick={() => setPref(!is3d)}>{is3d ? "2D" : "3D"}</span>}
										</div>
									</div>
									<div className="col-sm-6 section-content profile-avatar-right">
										<div className="profile-avatar-mask">
											<div className="profile-accoutrements-container">
												<div id="accoutrements-slider" className="profile-accoutrements-slider">
													<ul className="accoutrement-items-container">
														{shownWear.map(a => (
															<li key={a.id} className="accoutrement-item">
																<a href={"/catalog/" + a.id + "/" + slug(a.name || "item")}>
																	<Thumb kind="asset" id={a.id} size="110x110" alt={a.name} className="accoutrement-image" />
																</a>
															</li>
														))}
													</ul>
												</div>
												<div id="accoutrements-page" className="profile-accoutrements-page-container">
													{pages > 1 && Array.from({ length: pages }).map((_, i) => (
														<span
															key={i}
															className={"profile-accoutrements-page" + (i === wearPage ? " page-active" : "")}
															onClick={() => setWearPage(i)}
														/>
													))}
												</div>
											</div>
										</div>
									</div>
								</div>

								{friendList && friendList.length > 0 && (
									<div className="section profile-friends">
										<div className="container-header">
											<h3>{T("Feature.Profile:Heading.FriendsNum", { friendsCount: friendList.length })}</h3>
											<a href={"/users/" + userId + "/friends#!/friends"} className="btn-secondary-xs btn-more see-all-link-icon">{T("Feature.PeopleList:Heading.SeeAll")}</a>
										</div>
										<div className="section-content remove-panel">
											<ul className="hlist friend-list">
												{friendList.slice(0, 9).map(f => (
													<li key={f.id} className="list-item friend">
														<div className="avatar-container">
															<a href={"/users/" + f.id + "/profile"} className="avatar avatar-card-fullbody friend-link" title={f.displayName || f.name}>
																<span className="avatar-card-link friend-avatar">
																	<Thumb kind="headshot" id={f.id} size="150x150" alt={f.name} className="avatar-card-image" />
																</span>
																{statusOf(f.id) && <span className={"avatar-status friend-status " + statusOf(f.id)} title={(presence[f.id] || {}).lastLocation || ""} />}
																<span className="text-overflow friend-name font-caption-header">{f.displayName || f.name}</span>
															</a>
														</div>
													</li>
												))}
											</ul>
										</div>
									</div>
								)}

								{collections.length > 0 && (
									<div className="section layer profile-collections">
										<div className="container-header">
											<h3>{T("Feature.Profile:Heading.Collections")}</h3>
											<div className="collection-btns" />
										</div>
										<div className="section-content remove-panel">
											<ul className="hlist collections-list item-list">
												{collections.map(c => (
													<li key={c.assetId} className="list-item asset-item collections-item">
														<a href={"/catalog/" + c.assetId + "/" + slug(c.name)} className="collections-link" title={c.name}>
															<div className="img-container">
																<Thumb kind="asset" id={c.assetId} size="150x150" alt={c.name} className="asset-thumb-container" />
																<div className="asset-restriction-icon">
																	{c.isLimited && <span className="icon-label icon-limited-label" />}
																</div>
															</div>
															<span className="font-header-2 text-overflow item-name">
																<span>{c.name}</span>
															</span>
														</a>
													</li>
												))}
											</ul>
										</div>
									</div>
								)}

								{groups.length > 0 && (
									<div className={groupsGrid ? "container-list" : "section"}>
										<div className="container-header">
											<h3>{T("Feature.Groups:Heading.Groups")}</h3>
											<div className="container-buttons">
												<button
													className={"profile-view-selector " + (!groupsGrid ? "btn-secondary-xs" : "btn-control-xs") + " btn-generic-slideshow-xs"}
													title={T("Feature.Profile:Action.SlideshowView")}
													type="button"
													onClick={() => setGroupsGrid(false)}
												>
													<span className={"icon-slideshow" + (!groupsGrid ? " selected" : "")} />
												</button>
												<button
													className={"profile-view-selector " + (groupsGrid ? "btn-secondary-xs" : "btn-control-xs") + " btn-generic-grid-xs"}
													title={T("Feature.Profile:Action.GridView")}
													type="button"
													onClick={() => setGroupsGrid(true)}
												>
													<span className={"icon-grid" + (groupsGrid ? " selected" : "")} />
												</button>
											</div>
										</div>
										<div className="profile-slide-container section-content remove-panel">
											{groupsGrid && (
												<ul className="hlist game-cards group-list">
													{groups.map(g => (
														<li key={g.group.id} className="list-item group-container shown">
															<div className="game-card">
																<a href={"/groups/" + g.group.id + "/" + slug(g.group.name)} className="card-item game-card-container">
																	<div className="game-card-thumb-container">
																		<Thumb kind="group" id={g.group.id} size="150x150" alt={g.group.name} className="game-card-thumb" />
																	</div>
																	<div className="text-overflow game-card-name" title={g.group.name}>{g.group.name}</div>
																	<div className="text-overflow game-card-name-secondary">{abbreviate(g.group.memberCount)} {T("Feature.Chat:Label.Members")}</div>
																	<div className="text-overflow game-card-name-secondary">{g.role && g.role.name}</div>
																</a>
															</div>
														</li>
													))}
												</ul>
											)}
											{!groupsGrid && (
												<div id="groups-switcher" className="switcher slide-switcher groups">
													<ul className="slide-items-container switcher-items hlist">
														{groups.map((g, i) => (
															<li key={g.group.id} className={"switcher-item slide-item-container" + (i === groupIdx ? " active" : "")}>
																<div className="col-sm-6 slide-item-container-left">
																	<div className="slide-item-emblem-container">
																		<a href={"/groups/" + g.group.id + "/" + slug(g.group.name)}>
																			<Thumb kind="group" id={g.group.id} size="420x420" alt={g.group.name} className="slide-item-image" />
																		</a>
																	</div>
																</div>
																<div className="col-sm-6 text-overflow slide-item-container-right groups">
																	<div className="slide-item-info">
																		<h2 className="slide-item-name text-overflow groups">{g.group.name}</h2>
																		<p className="text-description slide-item-description groups">{g.group.description}</p>
																	</div>
																	<div className="slide-item-stats">
																		<ul className="hlist">
																			<li className="list-item">
																				<div className="text-label slide-item-stat-title">{T("Feature.Chat:Label.Members")}</div>
																				<div className="text-lead group-members-count">{abbreviate(g.group.memberCount)}</div>
																			</li>
																			<li className="list-item">
																				<div className="text-label slide-item-stat-title">{T("Feature.Groups:Heading.Rank")}</div>
																				<div className="text-lead text-overflow group-rank groups">{g.role && g.role.name}</div>
																			</li>
																		</ul>
																	</div>
																</div>
															</li>
														))}
													</ul>
													{groups.length > 1 && (
														<>
															<a className="carousel-control left" onClick={() => setGroupIdx(i => (i > 0 ? i - 1 : groups.length - 1))}>
																<span className="icon-carousel-left" />
															</a>
															<a className="carousel-control right" onClick={() => setGroupIdx(i => (i + 1 < groups.length ? i + 1 : 0))}>
																<span className="icon-carousel-right" />
															</a>
														</>
													)}
												</div>
											)}
										</div>
									</div>
								)}

								{robloxBadges.length > 0 && (
									<div className="section" id="roblox-badges-container">
										<div className="container-header">
											<h3>{T("Feature.Profile:Heading.RobloxBadge")}</h3>
											{robloxBadges.length > 6 && (
												<a className="btn-fixed-width btn-secondary-xs btn-more see-all-link" onClick={() => setBadgesMore(!badgesMore)}>
													{badgesMore ? T("CommonUI.Controls:Action.SeeLess") : T("CommonUI.Controls:Action.SeeMore")}
												</a>
											)}
										</div>
										<div className="section-content remove-panel">
											<ul className={"hlist badge-list" + (badgesMore ? " badge-list-more" : "")}>
												{robloxBadges.map(b => (
													<li key={b.id} className="list-item asset-item">
														<a href={"/info/roblox-badges#Badge" + b.id} title={b.description}>
															<span className={"border asset-thumb-container " + (ROBLOX_BADGE_ICONS[b.id] || "icon-default-badges")} title={b.name} />
															<span className="font-header-2 text-overflow item-name">{b.name}</span>
														</a>
													</li>
												))}
											</ul>
										</div>
									</div>
								)}

								{badges.length > 0 && (
									<div className="section" id="player-badges-container">
										<div className="container-header">
											<h3>{T("Rophix.Profile:Label.PlayerBadges")}</h3>
											<a href={"/users/" + userId + "/inventory/#!/badges"} className="btn-fixed-width btn-secondary-xs btn-more see-all-link-icon">{T("Feature.PeopleList:Heading.SeeAll")}</a>
										</div>
										<div className="section-content remove-panel">
											<ul className="hlist badge-list">
												{badges.map(b => (
													<li key={b.id} className="list-item asset-item">
														<a href={"/badges/" + b.id + "/" + slug(b.name)} title={b.description}>
															<Thumb kind="badge" id={b.id} size="150x150" alt={b.description} className="asset-thumb-container" />
															<span className="font-header-2 text-overflow item-name">{b.name}</span>
														</a>
													</li>
												))}
											</ul>
										</div>
									</div>
								)}

								<div className="section profile-statistics" id="profile-statistics-container">
									<div className="container-header">
										<h3>{T("Feature.Profile:Heading.Statistics")}</h3>
									</div>
									<div className="section-content">
										<ul className="profile-stats-container">
											<li className="profile-stat">
												<p className="text-label">{T("Feature.Profile:Label.JoinDate")}</p>
												<p className="text-lead">{joined}</p>
											</li>
											<li className="profile-stat">
												<p className="text-label">{T("Feature.Profile:Label.PlaceVisits")}</p>
												<p className="text-lead">{(games || []).reduce((n, g) => n + (g.placeVisits || 0), 0).toLocaleString("en-US")}</p>
											</li>
										</ul>
									</div>
								</div>
							</div>

							<div className={"tab-pane" + (tab === "creations" ? " active" : "")} id="creations">
								<ProfileGames userId={userId} onLoaded={setGames} />
								{games && games.length === 0 && (
									<div className="col-xs-12 section-content-off section-content">
										<span>{T("Feature.Profile:Message.NoCreation", { username: name })}</span>
									</div>
								)}
							</div>
						</div>
					</div>
				</div>

				<div>
					<div className="profile-ads-container">
						<div id="ProfilePageAdDiv1" className="profile-ad">
							<Ad slot={3} height={270} title="Roblox_Profile_Left_300x250" name="Roblox_Profile_Left_300x250" adSlot="Roblox_Profile_Left_300x250" />
						</div>
						<div id="ProfilePageAdDiv2" className="profile-ad">
							<Ad slot={3} height={270} title="Roblox_Profile_Right_300x250" name="Roblox_Profile_Right_300x250" adSlot="Roblox_Profile_Right_300x250" />
						</div>
					</div>
				</div>
			</div>

			{blockAsk && (
				<ConfirmModal title={T("Rophix.Profile:Label.BlockUser")} danger confirmText={T("Feature.Profile:Action.Block")}
					body={T("Rophix.Profile:Description.BlockUser", { username: info ? info.name : T("Rophix.Profile:Label.ThisUser") })}
					onConfirm={toggleBlock} onClose={() => setBlockAsk(false)} />
			)}
			{launcher}
			{compose && (
				<Modal
					title={T("Rophix.Profile:Heading.SendMessageTo", { username: name })}
					onClose={() => setCompose(null)}
					footer={(
						<>
							<button className="btn-primary-md" disabled={compose.busy} onClick={sendMessage}>{T("Feature.Chat:Action.Send")}</button>{" "}
							<button className="btn-control-md" onClick={() => setCompose(null)}>{T("CommonUI.Controls:Action.Cancel")}</button>
						</>
					)}
				>
					<div className="form-group">
						<input className="form-control input-field" placeholder={T("Rophix.Profile:Label.Subject")} maxLength={64} value={compose.subject} onChange={e => setCompose({ ...compose, subject: e.target.value })} />
					</div>
					<div className="form-group">
						<textarea className="form-control input-field" rows={6} placeholder={T("Feature.Profile:Action.Message")} maxLength={1000} value={compose.body} onChange={e => setCompose({ ...compose, body: e.target.value })} />
					</div>
					{compose.error && <p className="text-error">{compose.error}</p>}
				</Modal>
			)}
		</div>
	);
}
