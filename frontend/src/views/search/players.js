import React, { useCallback, useEffect, useState } from "react";
import { useHistory, useLocation } from "react-router-dom";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import Ad from "../../components/common/ad";
import "../../styles/pages/search/players.css";

import { T, SITE_NAME } from "../../i18n";

const PER_PAGE = 12;
const MIN = 3;
const STATUS = { 1: "online", 2: "game", 3: "studio" };

export default function PlayerSearch() {
	const location = useLocation();
	const history = useHistory();
	const { user } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const api = useCallback((service, path, method, body) => apiCall(apiUrl(service, path), {
		method: method || "GET",
		body: body === undefined ? undefined : JSON.stringify(body)
	}), [apiUrl]);

	const keyword = (new URLSearchParams(location.search).get("keyword") || "").trim();
	const [input, setInput] = useState(keyword);
	const [results, setResults] = useState(null);
	const [page, setPage] = useState(0);
	const [rel, setRel] = useState({});
	const [presence, setPresence] = useState({});

	useEffect(() => { document.title = "Search Players - " + SITE_NAME; }, []);

	useEffect(() => {
		setInput(keyword);
		setPage(0);
		if (keyword.length < MIN) { setResults([]); return; }
		let dead = false;
		setResults(null);
		api("users", "/v1/users/search?keyword=" + encodeURIComponent(keyword) + "&limit=100")
			.then(r => { if (!dead) setResults(r.data || []); })
			.catch(() => { if (!dead) setResults([]); });
		return () => { dead = true; };
	}, [keyword]);

	const shown = results ? results.slice(page * PER_PAGE, page * PER_PAGE + PER_PAGE) : [];
	const ids = shown.map(u => u.id).join(",");

	useEffect(() => {
		if (!ids) return;
		let dead = false;
		const list = ids.split(",").map(Number);
		if (user) {
			api("friends", "/v1/users/" + user.id + "/friends/statuses?userIds=" + ids)
				.then(r => { if (!dead) setRel(m => { const n = { ...m }; (r.data || []).forEach(x => { n[x.id] = x.status; }); return n; }); })
				.catch(() => {});
		}
		api("presence", "/v1/presence/users", "POST", { userIds: list })
			.then(r => { if (!dead) setPresence(m => { const n = { ...m }; (r.userPresences || []).forEach(x => { n[x.userId] = x; }); return n; }); })
			.catch(() => {});
		return () => { dead = true; };
	}, [ids, user && user.id]);

	function search() {
		const k = input.trim();
		history.push("/search/users?keyword=" + encodeURIComponent(k));
	}

	async function addFriend(id) {
		await api("friends", "/v1/users/" + id + "/request-friendship", "POST", {}).catch(() => {});
		setRel(m => ({ ...m, [id]: "RequestSent" }));
	}

	async function accept(id) {
		await api("friends", "/v1/users/" + id + "/accept-friend-request", "POST", {}).catch(() => {});
		setRel(m => ({ ...m, [id]: "Friends" }));
	}

	const total = results ? results.length : 0;
	const pages = Math.max(1, Math.ceil(total / PER_PAGE));
	const start = page * PER_PAGE + 1;
	const end = Math.min(total, start + PER_PAGE - 1);

	return (
		<>
			<div id="Leaderboard-Abp" className="abp leaderboard-abp">
				<Ad slot={1} title="Roblox Browse Top 728x90" name="Roblox_Browse_Top_728x90" adSlot="Roblox_Browse_Top_728x90" />
			</div>
			<div id="player-search-container" className="player-search-container">
				<div id="player-search-page" className="player-search-page">
					<div>
						<div className="top-row">
							<h3 className="header">
								<span>{T("Rophix.Search:Label.PlayerResultsFor")} <span className="keyword">{keyword}</span></span>
							</h3>
							<div className="search-container">
								<div className="input-group">
									<input className="form-control input-field" type="text" placeholder={T("CommonUI.Controls:Action.Search")} value={input}
										onChange={e => setInput(e.target.value)} onKeyUp={e => { if (e.key === "Enter") search(); }} />
									<div className="input-group-btn">
										<button className="input-addon-btn" onClick={search}><span className="icon-search" /></button>
									</div>
								</div>
							</div>
							{total > 0 && (
								<div className="row results-count">
									<span><span className="text-secondary">{T("Rophix.Search:Label.ResultRange", { from: start, to: end, total: total })}</span></span>
								</div>
							)}
						</div>
						{results && keyword.length >= MIN && total === 0 && (
							<div className="col-xs-12 section-content-off no-results">
								<span>{T("Feature.PlayerSearchResults:Label.NoMatchesAvailable", { keyword: keyword })}</span>
							</div>
						)}
						{keyword.length < MIN && (
							<div className="col-xs-12 section-content-off no-results">
								<span>{T("Rophix.Search:Label.PleaseEnterAtLeast")} {MIN} {T("Rophix.Search:Label.Characters")}</span>
							</div>
						)}
						{results && total > 0 && (
							<ul className="search-result avatar-cards">
								{shown.map(u => {
									const me = user && user.id === u.id;
									const pr = presence[u.id];
									const status = pr && STATUS[pr.userPresenceType];
									const friend = rel[u.id];
									return (
										<li key={u.id} className="player-item avatar-card responsive-card">
											<div className="avatar-card-container">
												<div className="avatar-card-content" onClick={() => history.push("/users/" + u.id + "/profile")}>
													<div className="avatar-card-fullbody">
														<a href={"/users/" + u.id + "/profile"} onClick={e => e.stopPropagation()} className="avatar-card-link">
															<span className="thumbnail-2d-container avatar-card-image"><Thumb kind="headshot" id={u.id} size="150x150" alt={u.name} /></span>
														</a>
														{status && <a className={"avatar-status " + status} onClick={e => e.stopPropagation()}><span className={"icon-" + status} title={pr.lastLocation || ""} /></a>}
													</div>
													<div className="avatar-card-caption">
														<div className="text-overflow avatar-name">{u.displayName || u.name}</div>
														<div className="text-overflow avatar-card-label">@{u.name}</div>
														<div className="text-overflow avatar-card-label">
															{me ? <span className="yourself"><span>{T("Feature.PlayerSearchResults:Label.ThisIsYou")}</span></span>
																: friend === "Friends" ? <span className="friends"><span className="icon-nav-friends" /><span className="icon-text">{T("Feature.PlayerSearchResults:Label.YouAreFriends")}</span></span>
																: <span className="online"><span>{status ? T("Common.Presence:Label.Online") : T("Common.Presence:Label.Offline")}</span></span>}
														</div>
														{(status === "game" || status === "studio") && pr.lastLocation && (
															<div className="avatar-status-container text-overflow"><div className="avatar-card-label">{pr.lastLocation}</div></div>
														)}
													</div>
												</div>
												{me && <div className="avatar-card-btns"><button className="btn-control-md disabled full-size" type="button" disabled><span>{T("Feature.PlayerSearchResults:Label.ThisIsYou")}</span></button></div>}
												{user && !me && friend === "Friends" && (
													<div className="avatar-card-btns">
														<button className="btn-control-md full-size" type="button">{T("Feature.Chat:Heading.Chat")}</button>
													</div>
												)}
												{user && !me && friend !== "Friends" && (
													<div className="avatar-card-btns">
														{friend === "RequestSent" && <button className="btn-control-md disabled full-size" type="button" disabled><span>{T("Feature.PlayerSearchResults:Action.RequestSent")}</span></button>}
														{friend === "RequestReceived" && <button className="btn-control-md full-size" type="button" onClick={() => accept(u.id)}><span>{T("Feature.PlayerSearchResults:Action.AcceptRequest")}</span></button>}
														{(!friend || friend === "NotFriends") && <button className="btn-control-md full-size" type="button" onClick={() => addFriend(u.id)}><span>{T("CommonUI.Features:Label.AddFriend")}</span></button>}
													</div>
												)}
											</div>
										</li>
									);
								})}
							</ul>
						)}
						{results === null && <div className="results-loading"><span className="spinner spinner-default load-image" /></div>}
						{pages > 1 && (
							<div className="pager-holder">
								<ul className="pager">
									<li className={"pager-prev" + (page > 0 ? "" : " disabled")}><a onClick={() => page > 0 && setPage(page - 1)}><span className="icon-back" /></a></li>
									<li><span>{T("CommonUI.Controls:Label.CurrentPage", { currentPage: page + 1 })}</span></li>
									<li className={"pager-next" + (page < pages - 1 ? "" : " disabled")}><a onClick={() => page < pages - 1 && setPage(page + 1)}><span className="icon-next" /></a></li>
								</ul>
							</div>
						)}
					</div>
				</div>
			</div>
		</>
	);
}
