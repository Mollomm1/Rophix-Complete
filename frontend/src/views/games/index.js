import React, { useEffect, useRef, useState } from "react";
import "../../styles/pages/games";
import "../../styles/pages/search/games.css";
import { useConfigStore } from "../../stores/ConfigStore";
import { apiCall } from "../../stores/AuthStore";
import { GameCard } from "./shared";

import { T, SITE_NAME } from "../../i18n";
function useGames() {
	const { apiUrl } = useConfigStore();
	return (path) => apiCall(apiUrl("games", path)).catch(() => null);
}

const listPath = (sort, keyword, start, max) => "/v1/games/list?model.maxRows=" + max + "&model.startRows=" + start +
	(sort ? "&model.sortToken=" + encodeURIComponent(sort) : "") +
	(keyword ? "&model.keyword=" + encodeURIComponent(keyword) : "");

function Scroller({ games }) {
	const win = useRef(null);
	const [left, setLeft] = useState(0);
	const [width, setWidth] = useState(0);
	const tile = 164;
	useEffect(() => {
		const f = () => setWidth(win.current ? win.current.clientWidth : 0);
		f();
		window.addEventListener("resize", f);
		return () => window.removeEventListener("resize", f);
	}, []);
	const page = Math.max(1, Math.floor((width + 14) / tile)) * tile;
	const max = Math.max(0, games.length * tile - width);
	const prev = left < 0;
	const next = -left < max;
	return (
		<div className="horizontal-scroller games-list">
			<div className="clearfix horizontal-scroll-window" ref={win}>
				<div className="horizontally-scrollable" style={{ left: left + "px" }}>
					<ul className="hlist games game-cards game-tile-list">
						{games.map(g => (
							<li key={g.universeId} className="list-item game-card game-tile" title={g.name}>
								<GameCard game={g} />
							</li>
						))}
					</ul>
				</div>
			</div>
			<div className={"scroller prev" + (prev ? "" : " disabled")} role="button" aria-hidden onClick={() => prev && setLeft(Math.min(0, left + page))}>
				<div className="arrow"><span className="icon-games-carousel-left" /></div>
			</div>
			<div className={"scroller next" + (next ? "" : " disabled")} role="button" aria-hidden onClick={() => next && setLeft(Math.max(-max, left - page))}>
				<div className="arrow"><span className="icon-games-carousel-right" /></div>
			</div>
		</div>
	);
}

function Grid({ games }) {
	return (
		<div className="multi-row clearfix game-grid-container">
			{games.map(g => (
				<li key={g.universeId} className="game-card game-tile" title={g.name}>
					<GameCard game={g} />
				</li>
			))}
		</div>
	);
}

function PagedGrid({ sort, keyword, onLoaded }) {
	const get = useGames();
	const [games, setGames] = useState(null);
	const [more, setMore] = useState(false);
	const [busy, setBusy] = useState(false);
	async function load(start) {
		setBusy(true);
		const r = await get(listPath(sort, keyword, start, 40));
		const rows = (r && r.games) || [];
		setGames(old => start ? (old || []).concat(rows) : rows);
		setMore(!!(r && r.hasMoreRows));
		setBusy(false);
		if (!start && onLoaded) onLoaded(rows.length);
	}
	useEffect(() => { load(0); }, [sort, keyword]);
	useEffect(() => {
		const f = () => {
			if (!more || busy || !games) return;
			if (window.innerHeight + window.scrollY >= document.body.offsetHeight - 300) load(games.length);
		};
		window.addEventListener("scroll", f);
		return () => window.removeEventListener("scroll", f);
	}, [more, busy, games]);
	if (!games) return <div className="spinner spinner-default" />;
	return (
		<div className="infinite-scroll-container">
			<Grid games={games} />
			{busy && <div className="spinner spinner-default" />}
		</div>
	);
}

function GamesSearch({ keyword }) {
	document.title = "Games - " + SITE_NAME;
	const [count, setCount] = useState(null);
	return (
		<div id="games-search-page" data-keyword={keyword}>
			<div className="games-list-container">
				<div className="search-result-header">
					<div className="text">
						{T("Feature.GamePage:LabelShowingResultsFor")}<span className="text-emphasis font-bold search-query-text">{keyword}</span>
					</div>
				</div>
				{count === 0 && <div className="section-content-off">{T("Rophix.Games:Message.NoResultsFor", { keyword: keyword })}</div>}
				<PagedGrid keyword={keyword} onLoaded={setCount} />
			</div>
		</div>
	);
}

function SortPage({ sort }) {
	return (
		<div id="games-carousel-page">
			<div className="games-list-container">
				<div className="container-header games-filter-changer">
					<h3>
						<a className="games-back-button" href="/games" title={T("CommonUI.Controls:Action.Back")}><span className="icon-left" /></a>
						{sort.displayName}
					</h3>
				</div>
				<PagedGrid sort={sort.token} />
			</div>
		</div>
	);
}

export function SortRow({ sort, home }) {
	const get = useGames();
	const [games, setGames] = useState(null);
	useEffect(() => {
		get(listPath(sort.token, null, 0, home ? 6 : 12)).then(r => setGames((r && r.games) || []));
	}, [sort.token]);
	if (!games || games.length === 0) return null; // empty sorts are skipped
	return (
		<div className={"games-list-container" + (home ? "" : " is-windows")}>
			<a href={"/games#/sortName/" + sort.name}>
				<div className="container-header games-filter-changer">
					<h3>{sort.displayName}</h3>
					<span className="see-all-button games-filter-changer btn-min-width btn-secondary-xs btn-more see-all-link-icon">{T("Feature.VIPServer:Action.SeeAll")}</span>
				</div>
			</a>
			{home ? (
				<ul className="hlist games game-cards game-tile-list">
					{games.slice(0, 6).map(g => (
						<li key={g.universeId} className="list-item game-card game-tile" title={g.name}>
							<GameCard game={g} />
						</li>
					))}
				</ul>
			) : <Scroller games={games} />}
		</div>
	);
}

export default function GamesCarousel() {
	const get = useGames();
	const [sorts, setSorts] = useState(null);
	const [hash, setHash] = useState(window.location.hash);
	const qs = new URLSearchParams(window.location.search);
	const keyword = (qs.get("Keyword") || qs.get("keyword") || "").trim();
	useEffect(() => {
		const f = () => setHash(window.location.hash);
		window.addEventListener("hashchange", f);
		return () => window.removeEventListener("hashchange", f);
	}, []);
	useEffect(() => {
		get("/v1/games/sorts?model.gameSortsContext=GamesDefaultSorts").then(r => setSorts((r && r.sorts) || []));
	}, []);
	if (keyword) return <GamesSearch keyword={keyword} />;
	document.title = "Games - " + SITE_NAME;
	if (!sorts) return <div id="games-carousel-page"><div className="spinner spinner-default" /></div>;
	const m = /^#\/sortName\/([^/?]+)/.exec(hash);
	const picked = m && sorts.find(s => s.name === decodeURIComponent(m[1]));
	if (picked) return <SortPage sort={picked} />;
	return (
		<div id="games-carousel-page">
			<div>
				{sorts.map(s => <SortRow key={s.token} sort={s} />)}
			</div>
		</div>
	);
}
