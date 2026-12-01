import React, { useEffect, useState } from "react";
import { apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import { gameUrl, votePercent, abbr } from "../games/shared";

import { T } from "../../i18n";
function plus(n) {
	n = Number(n) || 0;
	if (n < 1000) return String(n);
	for (const [v, u] of [[1e9, "B"], [1e6, "M"], [1e3, "K"]]) {
		if (n >= v) {
			const x = n / v;
			return (x < 10 ? Math.floor(x * 10) / 10 : Math.floor(x)) + u + "+";
		}
	}
	return String(n);
}

export default function ProfileGames({ userId, onLoaded }) {
	const { apiUrl } = useConfigStore();
	const [games, setGames] = useState(null);
	const [grid, setGrid] = useState(false);
	const [idx, setIdx] = useState(0);
	const [rows, setRows] = useState(1);

	useEffect(() => {
		let dead = false;
		(async () => {
			const r = await apiCall(apiUrl("games", "/v2/users/" + userId + "/games?accessFilter=Public&limit=50&sortOrder=Asc")).catch(() => null);
			const list = (r && r.data) || [];
			const ids = list.map(g => g.id).join(",");
			const [v, d] = ids ? await Promise.all([
				apiCall(apiUrl("games", "/v1/games/votes?universeIds=" + ids)).catch(() => null),
				apiCall(apiUrl("games", "/v1/games?universeIds=" + ids)).catch(() => null)
			]) : [null, null];
			const votes = {}, playing = {};
			((v && v.data) || []).forEach(x => { votes[x.id] = votePercent(x.upVotes, x.downVotes); });
			((d && d.data) || []).forEach(x => { playing[x.id] = x.playing || 0; });
			const out = list.map(g => ({ ...g, placeId: g.rootPlace && g.rootPlace.id, vote: votes[g.id], playing: playing[g.id] || 0 }));
			if (dead) return;
			setGames(out);
			if (onLoaded) onLoaded(out);
		})();
		return () => { dead = true; };
	}, [userId]);

	if (!games || games.length === 0) return null;
	return (
		<div className={"profile-game " + (grid ? "container-list" : "section")}>
			<div className="container-header">
				<h3>{T("Feature.PlacesList:Label.PlacesListName")}</h3>
				<div className="container-buttons">
					<button className={"profile-view-selector " + (!grid ? "btn-secondary-xs" : "btn-control-xs") + " btn-generic-slideshow-xs"} title={T("Feature.Profile:Action.SlideshowView")} type="button" onClick={() => setGrid(false)}>
						<span className={"icon-slideshow" + (!grid ? " selected" : "")} />
					</button>
					<button className={"profile-view-selector " + (grid ? "btn-secondary-xs" : "btn-control-xs") + " btn-generic-grid-xs"} title={T("Feature.Profile:Action.GridView")} type="button" onClick={() => setGrid(true)}>
						<span className={"icon-grid" + (grid ? " selected" : "")} />
					</button>
				</div>
			</div>
			{grid && (
				<div className="game-grid">
					<ul className="hlist game-cards">
						{games.slice(0, rows * 6).map((g, i) => (
							<div key={g.id} className="game-container shown" data-index={i}>
								<li className="list-item game-card game-tile">
									<div className="game-card-container">
										<a href={gameUrl(g.placeId, g.name)} className="game-card-link">
											<div className="game-card-thumb-container">
												<Thumb kind="gameicon" id={g.id} size="150x150" className="game-card-thumb" alt={g.name} />
											</div>
											<div className="game-card-name game-name-title" title={g.name}>{g.name}</div>
											<div className="game-card-info">
												<span className="info-label icon-votes-gray" />
												{g.vote ? <span className="info-label vote-percentage-label">{g.vote}</span> : <span className="info-label no-vote" />}
												<span className="info-label icon-playing-counts-gray" />
												<span className="info-label playing-counts-label" title={g.playing}>{abbr(g.playing)}</span>
											</div>
										</a>
									</div>
								</li>
							</div>
						))}
					</ul>
					{games.length > rows * 6 && <a className="btn btn-control-xs load-more-button" onClick={() => setRows(rows + 1)}>{T("Feature.ServerList:Action.LoadMore")}</a>}
				</div>
			)}
			{!grid && (
				<div id="games-switcher" className="switcher slide-switcher games">
					<ul className="slide-items-container switcher-items hlist">
						{games.map((g, i) => (
							<li key={g.id} className={"switcher-item slide-item-container" + (i === idx ? " active" : "")} data-index={i}>
								<div className="col-sm-6 slide-item-container-left">
									<div className="slide-item-emblem-container">
										<a href={gameUrl(g.placeId, g.name)}>
											<Thumb kind="gamethumb" id={g.id} size="768x432" className="slide-item-image" alt={g.name} />
										</a>
									</div>
								</div>
								<div className="col-sm-6 slide-item-container-right games">
									<div className="slide-item-info">
										<h2 className="text-overflow slide-item-name games">{g.name}</h2>
										<p className="text-description para-overflow slide-item-description games">{g.description}</p>
									</div>
									<div className="slide-item-stats">
										<ul className="hlist">
											<li className="list-item">
												<div className="text-label slide-item-stat-title">{T("Feature.GameDetails:Label.Playing")}</div>
												<div className="text-lead slide-item-members-count">{g.playing}</div>
											</li>
											<li className="list-item">
												<div className="text-label slide-item-stat-title">{T("Feature.GameDetails:Label.Visits")}</div>
												<div className="text-lead text-overflow slide-item-my-rank games">{plus(g.placeVisits)}</div>
											</li>
										</ul>
									</div>
								</div>
							</li>
						))}
					</ul>
					{games.length > 1 && (
						<>
							<a className="carousel-control left" onClick={() => setIdx(i => (i > 0 ? i - 1 : games.length - 1))}><span className="icon-carousel-left" /></a>
							<a className="carousel-control right" onClick={() => setIdx(i => (i + 1 < games.length ? i + 1 : 0))}><span className="icon-carousel-right" /></a>
						</>
					)}
				</div>
			)}
		</div>
	);
}
