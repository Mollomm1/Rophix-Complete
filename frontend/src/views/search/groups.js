import React, { useCallback, useEffect, useState } from "react";
import { useHistory, useLocation } from "react-router-dom";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import Ad from "../../components/common/ad";
import { slug } from "../catalog/constants";
import "../../styles/pages/search/groups.css";

import { T, SITE_NAME } from "../../i18n";

const abbreviate = n => (n >= 1e6 ? Math.floor(n / 1e5) / 10 + "M+" : n >= 1e3 ? Math.floor(n / 100) / 10 + "K+" : String(n));

export default function GroupSearch() {
	const location = useLocation();
	const history = useHistory();
	const { user } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const api = useCallback((service, path) => apiCall(apiUrl(service, path), { method: "GET" }), [apiUrl]);

	const keyword = (new URLSearchParams(location.search).get("keyword") || "").trim();
	const [input, setInput] = useState(keyword);
	const [groups, setGroups] = useState(null);
	const [cursor, setCursor] = useState("");
	const [next, setNext] = useState(null);
	const [prev, setPrev] = useState([]);

	useEffect(() => { document.title = "Groups - " + SITE_NAME; }, []);

	const load = useCallback((c) => {
		if (!keyword) { setGroups([]); return; }
		setGroups(null);
		api("groups", "/v1/groups/search?keyword=" + encodeURIComponent(keyword) + "&prioritizeExactMatch=true&limit=10" + (c ? "&cursor=" + c : ""))
			.then(r => { setGroups(r.data || []); setNext(r.nextPageCursor || null); })
			.catch(() => { setGroups([]); setNext(null); });
	}, [keyword]);

	useEffect(() => {
		setInput(keyword);
		setCursor("");
		setPrev([]);
		load("");
	}, [keyword]);

	function search(e) {
		if (e) e.preventDefault();
		history.push("/search/groups?keyword=" + encodeURIComponent(input.trim()));
	}

	const page = prev.length + 1;

	return (
		<div className="group-search-page">
			<div id="Leaderboard-Abp" className="abp leaderboard-abp">
				<Ad slot={1} title="Roblox_Browse_Top_728x90" name="Roblox_Browse_Top_728x90" adSlot="Roblox_Browse_Top_728x90" />
			</div>
			<div id="group-search-container">
				<div className="container-header">
					{user && <a href="/groups/create" className="btn-secondary-sm create-group-button">{T("Feature.Groups:Action.CreateGroup")}</a>}
					{user && <a href="/groups/create" className="btn-secondary-xs create-group-button">{T("Feature.Groups:Action.CreateGroup")}</a>}
					{keyword ? <h3>{T("Feature.Groups:Label.GroupSearchResults", { searchTerm: keyword })}</h3> : <h3>{T("Feature.Groups:Label.SearchGroups")}</h3>}
				</div>
				<div className="search-container">
					<form className="form-search" onSubmit={search} role="form">
						<div className="input-group">
							<input id="GroupSearchField" className="group-search-field form-control input-field" placeholder={T("Feature.Groups:Label.SearchGroups")} value={input} onChange={e => setInput(e.target.value)} />
							<div className="input-group-btn">
								<button id="GroupSearchButton" className="input-addon-btn" type="submit"><span className="group-search-icon icon-search" /></button>
							</div>
						</div>
					</form>
				</div>

				{!keyword && (
					<div className="section-content">
						<p>{T("Feature.Groups:Description.JoinGroup")}</p>
					</div>
				)}

				{keyword && (
					<div className="search-results">
						{groups === null && <span className="spinner spinner-default" />}
						{groups && groups.length === 0 && <div className="section-content-off">{T("Feature.Groups:Label.NoResults", { searchTerm: keyword })}</div>}
						{groups && groups.length > 0 && (
							<ul className="hlist group-cards">
								{groups.map(g => (
									<li key={g.id} className="list-item">
										<a className="group-search-name-link" href={"/groups/" + g.id + "/" + slug(g.name)}>
											<div className="group-card">
												<Thumb kind="group" id={g.id} size="150x150" alt={g.name} className="group-card-thumb" />
												<div className="group-card-text">
													<h5 title={g.name} className="text-title group-card-name text-overflow">{g.name}</h5>
													<div className="small text-info group-card-desc">{g.description}</div>
												</div>
												<div className="group-card-info">
													<div className="group-card-members">
														<span className="icon-nav-group" />
														<span title={String(g.memberCount)}>{abbreviate(g.memberCount || 0)}</span>
													</div>
													<div className={"group-card-access font-bold text-overflow " + (g.publicEntryAllowed ? "text-robux" : "text-label")}>
														<span>{g.publicEntryAllowed ? T("Feature.Groups:Label.PublicGroup") : T("Feature.Groups:Label.PrivateGroup")}</span>
													</div>
												</div>
											</div>
										</a>
									</li>
								))}
							</ul>
						)}
						{groups && groups.length > 0 && (prev.length > 0 || next) && (
							<div id="rbx-current-page" className="pager-holder">
								<ul className="pager">
									<li className={"pager-prev" + (prev.length ? "" : " disabled")}>
										<a onClick={() => { if (!prev.length) return; const p = prev.slice(0, -1); const c = prev[prev.length - 1]; setPrev(p); setCursor(c); load(c); }}><span className="icon-back" /></a>
									</li>
									<li><span>{T("CommonUI.Controls:Label.CurrentPage", { currentPage: page })}</span></li>
									<li className={"pager-next" + (next ? "" : " disabled")}>
										<a onClick={() => { if (!next) return; setPrev(prev.concat(cursor)); setCursor(next); load(next); }}><span className="icon-next" /></a>
									</li>
								</ul>
							</div>
						)}
					</div>
				)}
			</div>
		</div>
	);
}
