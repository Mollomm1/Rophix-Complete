import React, { useEffect, useState } from "react";
import { useParams, useHistory } from "react-router-dom";
import "../../styles/pages/games";
import "../../styles/pages/games/details.css";
import "../../styles/base/abp.css";
import { useConfigStore } from "../../stores/ConfigStore";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import Thumb from "../../components/common/thumb";
import Ad from "../../components/common/ad";
import SystemFeedback, { useSystemFeedback } from "../../components/common/systemFeedback";
import { GameCard, gameUrl, passUrl, slug, GEAR_CATEGORIES } from "./shared";
import { usePassPurchase } from "./purchase";
import GameCarousel from "./carousel";
import { PrivateServersBanner, ServersTab, usePrivateServers, usePrivateServerPurchase } from "./privateServers";
import { useLauncher } from "../../components/common/launcher";
import ConfirmModal from "../../components/common/confirmModal";

import { T, SITE_NAME } from "../../i18n";
function abbrPlus(n) {
	n = Number(n) || 0;
	if (n < 10000) return n.toLocaleString("en-US");
	for (const [v, u] of [[1e9, "B"], [1e6, "M"], [1e3, "K"]]) {
		if (n >= v) {
			const x = n / v;
			return (x < 10 ? Math.floor(x * 10) / 10 : Math.floor(x)) + u + "+";
		}
	}
	return String(n);
}

const shortDate = s => {
	const d = new Date(s);
	return isNaN(d) ? "" : (d.getMonth() + 1) + "/" + d.getDate() + "/" + d.getFullYear();
};

const RARITY = [[1, T("Feature.GameBadges:Label.RarityImpossible")], [5, T("Feature.GameBadges:Label.RarityInsane")], [10, T("Feature.GameBadges:Label.RarityExtreme")], [20, T("Feature.GameBadges:Label.RarityHard")], [30, T("Feature.GameBadges:Label.RarityChallenging")], [50, T("Feature.GameBadges:Label.RarityModerate")], [70, T("Feature.GameBadges:Label.RarityEasy")], [80, T("Feature.GameBadges:Label.RarityCakeWalk")], [100, T("Feature.GameBadges:Label.RarityFreebie")]];
const rarity = p => (RARITY.find(([n]) => p <= n) || RARITY[RARITY.length - 1])[1];

function Voting({ universeId, user, flash }) {
	const { apiUrl } = useConfigStore();
	const [votes, setVotes] = useState(null);
	const [mine, setMine] = useState(null);
	const [busy, setBusy] = useState(false);
	useEffect(() => {
		apiCall(apiUrl("games", "/v1/games/votes?universeIds=" + universeId)).then(r => {
			const v = r && r.data && r.data[0];
			setVotes({ up: v ? v.upVotes : 0, down: v ? v.downVotes : 0 });
		}).catch(() => setVotes({ up: 0, down: 0 }));
		if (user) apiCall(apiUrl("games", "/v1/games/" + universeId + "/votes/user")).then(r => setMine(r ? r.userVote : null)).catch(() => {});
	}, [universeId, user]);
	async function vote(up) {
		if (!user) { window.location.href = "/login?returnUrl=" + encodeURIComponent(window.location.pathname); return; }
		if (busy) return;
		const next = mine === up ? null : up;
		setBusy(true);
		try {
			await apiCall(apiUrl("games", "/v1/games/" + universeId + "/user-votes"), { method: "PATCH", body: JSON.stringify({ vote: next }) });
			setVotes(v => ({
				up: v.up + (next === true ? 1 : 0) - (mine === true ? 1 : 0),
				down: v.down + (next === false ? 1 : 0) - (mine === false ? 1 : 0),
			}));
			setMine(next);
		} catch (e) {
			flash((e && e.message) || T("Rophix.Develop:Label.AnErrorOccurredPleaseTryAgain"), "warning");
		}
		setBusy(false);
	}
	if (!votes) return <li id="voting-container" className="voting-panel"><span className="game-voting-panel spinner spinner-default" /></li>;
	const pct = votes.up === 0 ? 0 : votes.down === 0 ? 100 : Math.min(100, Math.floor(votes.up / (votes.up + votes.down) * 100));
	return (
		<li id="voting-section" className="voting-panel body">
			{busy && <div className="spinner spinner-sm loading" />}
			<div className="vote-summary">
				<div className="voting-details">
					<div className={"users-vote" + (mine !== null ? " has-voted" : "")}>
						<div className="upvote" onClick={() => vote(true)}>
							<span className={"icon-like" + (mine === true ? " selected" : "")} />
						</div>
						<div className="vote-details">
							<div className="vote-container">
								<div className={"vote-background" + (votes.down > 0 ? " has-votes" : "")} />
								<div className="vote-percentage" style={{ width: pct + "%" }} />
								<div className="vote-mask">
									<div className="segment seg-1" />
									<div className="segment seg-2" />
									<div className="segment seg-3" />
									<div className="segment seg-4" />
								</div>
							</div>
							<div className="vote-numbers">
								<div className="count-left">
									<span id="vote-up-text" title={votes.up} className="vote-text">{abbrPlus(votes.up)}</span>
								</div>
								<div className="count-right">
									<span id="vote-down-text" title={votes.down} className="vote-text">{abbrPlus(votes.down)}</span>
								</div>
							</div>
						</div>
						<div className="downvote" onClick={() => vote(false)}>
							<span className={"icon-dislike" + (mine === false ? " selected" : "")} />
						</div>
					</div>
				</div>
			</div>
		</li>
	);
}

function Badges({ universeId }) {
	const { apiUrl } = useConfigStore();
	const [badges, setBadges] = useState([]);
	const [shown, setShown] = useState(3);
	useEffect(() => {
		apiCall(apiUrl("badges", "/v1/universes/" + universeId + "/badges?limit=100&sortOrder=Asc"))
			.then(r => setBadges((r && r.data) || [])).catch(() => {});
	}, [universeId]);
	if (badges.length === 0) return null;
	return (
		<div id="game-badges-container">
			<div className="game-badges-list">
				<div className="stack badge-container">
					<div className="container-header"><h3>{T("Feature.GameBadges:HeadingGameBadges")}</h3></div>
					<ul className="stack-list">
						{badges.slice(0, shown).map(b => {
							const st = b.statistics || {};
							const win = (st.winRatePercentage || 0) * 100;
							return (
								<li key={b.id} className="stack-row badge-row">
									<div className="badge-image">
										<a href={"/badges/" + b.id + "/" + slug(b.name)}><Thumb kind="badge" id={b.id} size="150x150" alt={b.name} /></a>
									</div>
									<div className="badge-content">
										<div className="badge-data-container">
											<div className="font-header-2 badge-name">{b.name}</div>
											<p className="para-overflow">{b.description}</p>
										</div>
										<ul className="badge-stats-container">
											<li>
												<div className="text-label">{T("Feature.GameBadges:LabelRarity")}</div>
												<div className="font-header-2 badge-stats-info">{win.toFixed(1)}% ({rarity(win)})</div>
											</li>
											<li>
												<div className="text-label">{T("Feature.GameBadges:LabelWonYesterday")}</div>
												<div className="font-header-2 badge-stats-info">{st.pastDayAwardedCount || 0}</div>
											</li>
											<li>
												<div className="text-label">{T("Feature.GameBadges:LabelWonEver")}</div>
												<div className="font-header-2 badge-stats-info">{st.awardedCount || 0}</div>
											</li>
										</ul>
									</div>
								</li>
							);
						})}
						{shown < badges.length && (
							<li><button type="button" className="btn-full-width btn-control-sm" onClick={() => setShown(shown + 50)}>{T("Feature.GameBadges:LabelSeeMore")}</button></li>
						)}
					</ul>
				</div>
			</div>
		</div>
	);
}

function Recommended({ universeId }) {
	const { apiUrl } = useConfigStore();
	const [games, setGames] = useState([]);
	useEffect(() => {
		apiCall(apiUrl("games", "/v1/games/recommendations/game/" + universeId + "?maxRows=6"))
			.then(r => setGames((r && r.games) || [])).catch(() => {});
	}, [universeId]);
	if (games.length === 0) return null;
	return (
		<div id="recommended-games-container" className="container-list games-detail">
			<div className="container-header games-filter-changer"><h3>{T("Feature.GameDetails:Heading.RecommendedGames")}</h3></div>
			<ul className="hlist game-cards">
				{games.map(g => <li key={g.universeId} className="list-item game-card game-tile"><GameCard game={g} /></li>)}
			</ul>
		</div>
	);
}

function Passes({ universeId }) {
	const { apiUrl } = useConfigStore();
	const [passes, setPasses] = useState(null);
	const [buy, modal] = usePassPurchase(p => setPasses(list => list.map(x => (x.id === p.id ? { ...x, isOwned: true } : x))));
	useEffect(() => {
		let dead = false;
		(async () => {
			let all = [], cursor = "";
			for (let i = 0; i < 10; i++) {
				const r = await apiCall(apiUrl("games", "/v1/games/" + universeId + "/game-passes?limit=100&sortOrder=Asc" + (cursor ? "&cursor=" + cursor : ""))).catch(() => null);
				if (!r) break;
				all = all.concat(r.data || []);
				if (!r.nextPageCursor) break;
				cursor = r.nextPageCursor;
			}
			if (!dead) setPasses(all);
		})();
		return () => { dead = true; };
	}, [universeId]);
	return (
		<div id="rbx-game-passes" className="container-list game-dev-store game-passes">
			<div className="container-header"><h3>{T("Feature.GamePass:Heading.PassesForThisGame")}</h3></div>
			{passes === null && <span className="spinner spinner-default" />}
			{passes && passes.length === 0 && <p className="section-content-off">{T("Feature.GameDetails:Label.GameDoesNotSell")}</p>}
			{passes && passes.length > 0 && (
				<ul id="rbx-passes-container" className="hlist store-cards gear-passes-container">
					{passes.map(p => (
						<li key={p.id} className="list-item real-game-pass">
							<div className="store-card">
								<a href={passUrl(p.id, p.name)} className="gear-passes-asset">
									<Thumb kind="gamepass" id={p.id} size="150x150" alt={p.name} />
								</a>
								<div className="store-card-caption">
									<div className="text-overflow store-card-name" title={p.name}>{p.name}</div>
									<div className="store-card-price">
										{p.price != null ? <><span className="icon-robux-16x16" /><span className="text-robux">{p.price.toLocaleString()}</span></> : <span className="text-message">{T("Feature.Catalog:Label.OffSale")}</span>}
									</div>
									<div className="store-card-footer">
										{p.isOwned ? <h5>{T("Feature.GamePass:Label.Owned")}</h5>
											: p.price != null && <button type="button" className="PurchaseButton btn-buy-md btn-full-width rbx-gear-passes-purchase" onClick={() => buy({ ...p })}>{T("Feature.Chat:Label.BuyButton")}</button>}
									</div>
								</div>
							</div>
						</li>
					))}
				</ul>
			)}
			{modal}
		</div>
	);
}

export default function GameDetail() {
	const { placeId } = useParams();
	const history = useHistory();
	const { apiUrl } = useConfigStore();
	const { user } = useAuthStore();
	const [alert, flash] = useSystemFeedback();
	const [place, setPlace] = useState(null);
	const [game, setGame] = useState(null);
	const [missing, setMissing] = useState(false);
	const [fav, setFav] = useState(false);
	const [favCount, setFavCount] = useState(0);
	const [follow, setFollow] = useState(false);
	const [menu, setMenu] = useState(false);
	const [manageApi, setManageApi] = useState(false);
	const [editApi, setEditApi] = useState(false);
	const [shutdownAll, setShutdownAll] = useState(false);
	const [shutBusy, setShutBusy] = useState(false);
	const [serverListKey, setServerListKey] = useState(0);
	const gameIdForManage = game ? game.id : 0;
	useEffect(() => {
		if (!user || !gameIdForManage) { setManageApi(false); setEditApi(false); return; }
		apiCall(apiUrl("games", "/v1/universes/" + gameIdForManage + "/can-manage"))
			.then(r => { setManageApi(!!(r && r.canManage)); setEditApi(!!(r && (r.canEdit || r.canManage))); })
			.catch(() => { setManageApi(false); setEditApi(false); });
	}, [gameIdForManage, user && user.id]);

	async function doShutdownAll() {
		setShutBusy(true);
		try {
			await apiCall(apiUrl("games", "/v1/universes/" + game.id + "/shutdown"), { method: "POST" });
			flash(T("Rophix.Games:Label.AllServersHaveBeenShutDown"));
			setServerListKey(k => k + 1);
		} catch (e) {
			flash((e && e.message) || T("Rophix.Games:Label.UnableToShutDownServers"), "warning");
		}
		setShutBusy(false);
		setShutdownAll(false);
	}
	const [tab, setTab] = useState(() => (window.location.hash || "#about").slice(1));
	const [status, setStatus] = useState(null); // PlayabilityStatus
	const [product, setProduct] = useState(null); // paid access, games-product-info
	const api = (service, path, opts) => apiCall(apiUrl(service, path), opts);
	const [servers, reloadServers] = usePrivateServers(placeId);
	const [buyAccess, accessModal] = usePassPurchase(() => setStatus("Playable"));
	const [openServerBuy, serverModal] = usePrivateServerPurchase(game, servers ? servers.price : 0, reloadServers);
	const createServer = () => openServerBuy(status === "Playable", flash);
	const [launch, launcher] = useLauncher(flash);

	useEffect(() => {
		let dead = false;
		(async () => {
			const p = await api("games", "/v1/games/multiget-place-details?placeIds=" + placeId).catch(() => null);
			const pd = p && p[0];
			if (!pd) { if (!dead) setMissing(true); return; }
			const g = await api("games", "/v1/games?universeIds=" + pd.universeId).catch(() => null);
			const gd = g && g.data && g.data[0];
			if (dead) return;
			if (!gd) { setMissing(true); return; }
			setPlace(pd);
			setGame(gd);
			api("games", "/v1/games/games-product-info?universeIds=" + gd.id).then(r => !dead && setProduct((r && r.data && r.data[0]) || null)).catch(() => {});
			api("games", "/v1/games/multiget-playability-status?universeIds=" + gd.id).then(r => !dead && setStatus(r && r[0] ? r[0].playabilityStatus : null)).catch(() => {});
			setFav(!!gd.isFavoritedByUser);
			setFavCount(gd.favoritedCount || 0);
			document.title = gd.name + " - " + SITE_NAME;
			const want = gameUrl(pd.placeId, pd.name);
			if (window.location.pathname !== want) history.replace(want + window.location.search + window.location.hash);
			if (user) {
				const st = await api("followings", "/v1/users/" + user.id + "/universes/" + pd.universeId + "/status").catch(() => null);
				if (!dead && st) setFollow(!!(st.isFollowing || st.IsFollowing));
			}
		})();
		return () => { dead = true; };
	}, [placeId, user]);

	useEffect(() => {
		const f = () => setTab((window.location.hash || "#about").slice(1));
		window.addEventListener("hashchange", f);
		return () => window.removeEventListener("hashchange", f);
	}, []);

	const needLogin = () => { window.location.href = "/login?returnUrl=" + encodeURIComponent(window.location.pathname); };

	async function toggleFav() {
		if (!user) return needLogin();
		try {
			await api("games", "/v1/games/" + game.id + "/favorites", { method: "POST", body: JSON.stringify({ isFavorited: !fav }) });
			setFavCount(favCount + (fav ? -1 : 1));
			setFav(!fav);
		} catch (e) { flash(T("Rophix.Develop:Label.AnErrorOccurredPleaseTryAgain"), "warning"); }
	}

	async function toggleFollow() {
		if (!user) return needLogin();
		try {
			await api("followings", "/v1/users/" + user.id + "/universes/" + game.id, { method: follow ? "DELETE" : "POST" });
			setFollow(!follow);
		} catch (e) { flash(T("Rophix.Develop:Label.AnErrorOccurredPleaseTryAgain"), "warning"); }
	}

	const UNAVAILABLE = "Unable to verify that you have access to this game.  Please try again later.";
	const PLAY_ERRORS = {
		UnplayableOtherReason: UNAVAILABLE,
		TemporarilyUnavailable: UNAVAILABLE,
		IncorrectConfiguration: UNAVAILABLE,
		DeviceRestricted: UNAVAILABLE,
		GameUnapproved: T("Common.VisitGame:Label.GameUnavailablePlaceUnderReview"),
		UnderReview: T("Common.VisitGame:Label.GameUnavailablePlaceUnderReview"),
		UniverseRootPlaceIsPrivate: T("Common.VisitGame:Label.GameUnavailableCurrentlyIsPrivateVisitor"),
		InsufficientPermissionFriendsOnly: T("Common.VisitGame:Label.GameUnavailablePermissionLevels"),
		InsufficientPermissionGroupOnly: T("Common.VisitGame:Label.GameUnavailablePermissionLevels"),
		AccountRestricted: T("Common.VisitGame:Label.GameUnavailableAccountResrictions"),
		PlaceHasNoPublishedVersion: T("Rophix.Games:Message.RootPlaceUnpublished"),
		ComplianceBlocked: T("Common.VisitGame:Label.ComplianceBlocked"),
	};
	const playError = status && PLAY_ERRORS[status];

	async function play(join) {
		if (!user) return needLogin();
		const to = join && (join.gameId || join.accessCode) ? join : null; // onClick hands us the event
		const request = to && to.gameId ? "RequestGameJob&gameId=" + encodeURIComponent(to.gameId)
			: to ? "RequestPrivateGame&accessCode=" + encodeURIComponent(to.accessCode) : "RequestGame";
		if (status && PLAY_ERRORS[status]) { flash(PLAY_ERRORS[status], "warning"); return; }
		launch("play", { placeId, request });
	}

	function buy() {
		if (!user) return needLogin();
		buyAccess({ access: true, id: game.id, name: game.name, price: product.price, productId: product.productId, sellerName: game.creator.name, sellerId: product.sellerId });
	}

	if (missing) {
		return (
			<div className="content">
				<div className="section-content-off">{T("Rophix.Games:Label.ThisGameIsUnavailable")}</div>
			</div>
		);
	}
	if (!game) return <div className="spinner spinner-default" />;

	const creatorUrl = game.creator.type === "Group" ? "/groups/" + game.creator.id + "/" + slug(game.creator.name) : "/users/" + game.creator.id + "/profile";
	const canManage = !!user && ((game.creator.type === "User" && game.creator.id === user.id) || manageApi);
	const canEdit = canManage || (!!user && editApi);
	const noGear = !game.allowedGearGenres || game.allowedGearGenres.length === 0 || game.allowedGearGenres[0] === "None";
	const gearCats = (game.allowedGearCategories && game.allowedGearCategories.length ? GEAR_CATEGORIES.filter(([k]) => game.allowedGearCategories.indexOf(k) !== -1) : GEAR_CATEGORIES);
	const gearName = k => k.replace(/([a-z])([A-Z])/g, "$1 $2"); // MeleeWeapon -> Melee Weapon
	const tabs = [["about", T("Feature.GameDetails:Label.About")], ["store", T("Feature.GameDetails:Label.Store")], ["game-instances", T("Feature.GameDetails:Label.Servers")]];
	const cur = tabs.some(([k]) => k === tab) ? tab : "about";

	return (
		<>
		<div id="Leaderboard-Abp" className="abp leaderboard-abp">
			<Ad slot={1} title="Roblox_GameDetail_Top_728x90" name="Roblox_GameDetail_Top_728x90" adSlot="Roblox_GameDetail_Top_728x90" />
		</div>
		<div className="game-detail-2021 game-detail-layout">
			<SystemFeedback alert={alert} />
			<div id="game-detail-page" className="row page-content inline-social" data-place-id={place.placeId}>
				<div id="game-detail-meta-data" className="hidden" data-universe-id={game.id} data-place-id={place.placeId} data-place-name={game.name}
					data-show-shut-down-all-button={canManage ? "True" : "False"} data-user-can-manage-place={canManage ? "True" : "False"}
					data-private-server-price={servers ? servers.price : 0} data-can-create-server={servers && servers.gameAllowsPrivateServers ? "True" : "False"} />
				<div className="col-xs-12 section-content game-main-content remove-panel follow-button-enabled">
					<div className="game-thumb-container">
						<GameCarousel universeId={game.id} name={game.name} />
					</div>
					<div className="game-calls-to-action">
						{canEdit && (
							<div id="game-context-menu">
								<a className="rbx-menu-item" onClick={() => setMenu(!menu)}><span className="icon-more" /></a>
								{menu && (
									<div className="popover bottom" style={{ display: "block", right: 0, left: "auto", top: 30 }}>
										<div className="arrow" style={{ left: "auto", right: 8 }} />
										<div className="popover-content">
											<ul className="dropdown-menu" role="menu">
												<li><a onClick={() => { setMenu(false); launch("studio", { placeId: game.rootPlaceId, universeId: game.id }); }}>{T("Rophix.Games:Label.EditInStudio")}</a></li>
												{canManage && <li><a href={"/universes/configure?id=" + game.id}>{T("Rophix.Games:Label.ConfigureThisGame")}</a></li>}
												{canManage && <li><a href={"/user-ads/create?targetId=" + game.rootPlaceId + "&targetType=Asset"}>{T("Feature.Item:Action.Advertise")}</a></li>}
												{canManage && <li><a href={"/sponsored-games/create?universeId=" + game.id}>{T("Rophix.Develop:Label.Sponsor")}</a></li>}
												{canManage && <li><a onClick={() => { setMenu(false); setShutdownAll(true); }}>{T("Rophix.Games:Label.ShutDownAllServers")}</a></li>}
											</ul>
										</div>
									</div>
								)}
							</div>
						)}
						<div className="game-title-container">
							<h2 className="game-name" title={game.name}>{game.name}</h2>
							<div className="game-creator">
								<span className="text-label">{T("Feature.GameDetails:Label.By")}</span> <a className="text-name" href={creatorUrl}>{game.creator.name}</a>
							</div>
						</div>
						<div className="game-buttons-container">
							<div className="border-top border-bottom game-play-buttons">
								<div className="game-play-button-container">
									{status === "PurchaseRequired" && product && product.isForSale ? (
										<button type="button" className="btn-branded-robux-white-lg PurchaseButton" onClick={buy}>
											<span className="icon-robux-white" /><span className="btn-text">{product.price.toLocaleString()}</span>
										</button>
									) : playError ? (
										<span data-testid="play-error" className="error-message">{playError}</span>
									) : (
										<div id="MultiplayerVisitButton" className="VisitButton VisitButtonPlayGLI" onClick={play}>
											<a className="btn-common-play-game-lg"><span className="icon-play-game" /></a>
										</div>
									)}
								</div>
							</div>
							<ul className="favorite-follow-vote-share">
								<li className="game-favorite-button-container">
									<div className="tooltip-container" title={fav ? T("Feature.GameDetails:Action.RemoveFromFavorites") : T("Feature.Favorites:ActionAddToFavorites")}>
										<div className="favorite-button">
											<a id="toggle-game-favorite" onClick={toggleFav}>
												<div id="game-favorite-icon" className={"icon-favorite" + (fav ? " favorited" : "")} />
												<div id="game-favorite-icon-label" className="icon-label">{fav ? T("Feature.Favorites:Label.Favorited") : T("Feature.Favorites:Label.Favorite")}</div>
											</a>
										</div>
									</div>
								</li>
								<li className="game-follow-button-container">
									<div className="tooltip-container" title={follow ? T("Rophix.Games:Action.Unfollow") : T("Rophix.Games:Action.Follow")}>
										<div className="follow-button">
											<a id="toggle-game-follow" onClick={toggleFollow}>
												<div id="game-follow-icon" className={"icon-follow-game" + (follow ? " followed" : "")} />
												<div id="game-follow-icon-label" className="icon-label">{follow ? T("Rophix.Games:Label.Following") : T("Rophix.Games:Action.Follow")}</div>
											</a>
										</div>
									</div>
								</li>
								<Voting universeId={game.id} user={user} flash={flash} />
								<li className="social-media-share" />
							</ul>
						</div>
					</div>
				</div>
				<div className="col-xs-12 rbx-tabs-horizontal" data-place-id={place.placeId}>
					<ul id="horizontal-tabs" className="nav nav-tabs" role="tablist">
						{tabs.map(([k, label]) => (
							<li key={k} id={"tab-" + k} className={"rbx-tab tab-" + k + (cur === k ? " active" : "")}>
								<a className="rbx-tab-heading" href={window.location.pathname + "#" + k} onClick={e => { e.preventDefault(); window.history.replaceState(null, "", window.location.pathname + "#" + k); setTab(k); }}><span className="text-lead">{label}</span></a>
							</li>
						))}
					</ul>
					<div className="tab-content rbx-tab-content">
						<div className={"tab-pane" + (cur === "about" ? " active" : "")} id="about">
							<div className="section game-about-container">
								<div className="container-header"><h3>{T("Feature.GameDetails:Heading.Description")}</h3></div>
								<div className="section-content remove-panel">
									<pre className="text game-description linkify">{game.description}</pre>
									<ul className="border-top border-bottom game-stats-container follow-button-enabled">
										<li className="game-stat">
											<p className="text-label text-overflow font-caption-header">{T("Feature.GameDetails:Label.Playing")}</p>
											<p className="text-lead font-caption-body">{(game.playing || 0).toLocaleString("en-US")}</p>
										</li>
										<li className="game-stat">
											<p className="text-label text-overflow font-caption-header">{T("Feature.GameDetails:Label.Favorites")}</p>
											<p className="text-lead font-caption-body"><span className="game-favorite-count">{favCount.toLocaleString("en-US")}</span></p>
										</li>
										<li className="game-stat">
											<p className="text-label text-overflow font-caption-header">{T("Feature.GameDetails:Label.Visits")}</p>
											<p id="game-visit-count" className="text-lead font-caption-body" title={(game.visits || 0).toLocaleString("en-US")}>{abbrPlus(game.visits)}</p>
										</li>
										<li className="game-stat">
											<p className="text-label text-overflow font-caption-header">{T("Feature.GameDetails:Label.Created")}</p>
											<p className="text-lead font-caption-body">{shortDate(game.created)}</p>
										</li>
										<li className="game-stat">
											<p className="text-label text-overflow font-caption-header">{T("Feature.GameDetails:Label.Updated")}</p>
											<p className="text-lead font-caption-body">{shortDate(game.updated)}</p>
										</li>
										<li className="game-stat">
											<p className="text-label text-overflow font-caption-header">{T("Feature.GameDetails:Label.MaxPlayers")}</p>
											<p className="text-lead font-caption-body">{game.maxPlayers}</p>
										</li>
										<li className="game-stat">
											<p className="text-label text-overflow font-caption-header">{T("Feature.GameDetails:Label.Genre")}</p>
											<p className="text-lead"><a className="text-name font-caption-body" href="/games">{game.genre === "All" ? T("Feature.Catalog:Label.AllGenres") : game.genre}</a></p>
										</li>
										<li className="game-stat">
											<p className="text-label text-overflow font-caption-header">{T("Feature.GameDetails:Label.AllowedGear")}</p>
											<p className="text-lead font-caption-body stat-gears">
												{noGear ? <span className="icon-nogear" title={T("Feature.GameGearOptionsDisplay:LabelNoGear")} />
													: gearCats.map(([k, , icon]) => <span key={k} className={"icon-" + icon} title={gearName(k)} />)}
											</p>
										</li>
									</ul>
									<div className="game-stat-footer">
										{game.copyingAllowed && <span className="text-pastname game-copylocked-footnote">{T("Feature.GameDetails:Label.PlaceCopyingAllowed")}</span>}
										<span className="game-report-abuse">
											<a className="text-report abuse-report-modal" href={"/abusereport/asset?id=" + place.placeId + "&RedirectUrl=" + encodeURIComponent(window.location.pathname)}>{T("Feature.GameDetails:Label.ReportAbuse")}</a>
										</span>
									</div>
								</div>
							</div>
							<PrivateServersBanner enabled={!!(servers && servers.gameAllowsPrivateServers)} price={servers ? servers.price : 0} onCreate={createServer} />
							<Badges universeId={game.id} />
							<Recommended universeId={game.id} />
						</div>
						<div className={"tab-pane store" + (cur === "store" ? " active" : "")} id="store">
							<Passes universeId={game.id} />
						</div>
						<div className={"tab-pane game-instances" + (cur === "game-instances" ? " active" : "")} id="game-instances">
							{user ? <ServersTab game={game} placeId={placeId} active={cur === "game-instances"} servers={servers} reloadServers={reloadServers}
								onJoin={play} onCreate={createServer} canManage={canManage} flash={flash} refreshKey={serverListKey} />
								: <div className="col-xs-12 section-content-off">{T("Feature.GameDetails:Label.NoRunningGames")}</div>}
						</div>
					</div>
				</div>
			</div>
			<div id="Skyscraper-Abp-Right" className="abp abp-container right-abp">
				<Ad slot={2} title="Roblox_GameDetail_Right_160x600" name="Roblox_GameDetail_Right_160x600" adSlot="Roblox_GameDetail_Right_160x600" />
			</div>
			{accessModal}
			{launcher}
			{serverModal}
			{shutdownAll && (
				<ConfirmModal title={T("Rophix.Games:Label.ShutDownAllServers")} danger busy={shutBusy} confirmText={T("Rophix.Games:Action.ShutDown")}
					body={T("Rophix.Games:Description.ShutDownAllServers")}
					onConfirm={doShutdownAll} onClose={() => setShutdownAll(false)} />
			)}
		</div>
		</>
	);
}
