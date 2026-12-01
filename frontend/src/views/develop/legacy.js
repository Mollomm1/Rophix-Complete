import React, { useCallback, useEffect, useRef, useState } from "react";
import { Redirect, useHistory, useLocation } from "react-router-dom";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import Ad from "../../components/common/ad";
import { slug } from "../catalog/constants";
import UploadForm from "./upload";
import { UserAdsView, SponsoredView } from "./userAds";
import BadgesView from "./badges";
import CreateGameForm from "./creategame";
import { gameUrl, passUrl } from "../games/shared";
import LibraryTab from "./library";
import { useLauncher } from "../../components/common/launcher";
import "@fontsource/source-sans-pro/400.css";
import "@fontsource/source-sans-pro/600.css";
import "@fontsource/source-sans-pro/700.css";
import "../../styles/pages/develop/legacy.css";
import "../../styles/pages/develop/develop.css";

import { T, SITE_NAME } from "../../i18n";

export const BASE = "/develop/creations";

export const MENU = [
	{ key: "universes", name: T("CommonUI.Features:Label.Games"), plural: T("Rophix.Develop:Label.Plural.Games") },
	{ key: 9, name: T("Common.AssetTypes:Label.Places"), plural: T("Rophix.Develop:Label.Plural.Places") },
	{ key: 10, name: T("Common.AssetTypes:Label.Models"), plural: T("Rophix.Develop:Label.Plural.Models") },
	{ key: 13, name: T("Common.AssetTypes:Label.Decals"), plural: T("Rophix.Develop:Label.Plural.Decals"), upload: true },
	{ key: 21, name: T("Common.AssetTypes:Label.Badges"), plural: T("Rophix.Develop:Label.Plural.Badges") },
	{ key: 34, name: T("Common.AssetTypes:Label.GamePasses"), plural: T("Rophix.Develop:Label.Plural.Passes") },
	{ key: 3, name: T("Common.AssetTypes:Label.Audio"), plural: T("Rophix.Develop:Label.Plural.Audio"), upload: true },
	{ key: 24, name: T("Common.AssetTypes:Label.Animations"), plural: T("Rophix.Develop:Label.Plural.Animations") },
	{ key: 40, name: T("Common.AssetTypes:Label.Meshes"), plural: T("Rophix.Develop:Label.Plural.Meshes") },
	{ key: "ads", name: T("Rophix.Develop:Label.UserAds"), plural: T("Rophix.Develop:Label.Plural.UserAds") },
	{ key: "sponsored", name: T("Rophix.Develop:Label.SponsoredGames"), plural: T("Rophix.Develop:Label.Plural.SponsoredGames") },
	{ key: 11, name: T("Common.AssetTypes:Label.ShirtAccessory"), plural: T("Rophix.Develop:Label.Plural.Shirts"), upload: true },
	{ key: 2, name: T("Common.AssetTypes:Label.TShirts"), plural: T("Rophix.Develop:Label.Plural.TShirts"), upload: true },
	{ key: 12, name: T("Common.AssetTypes:Label.Pants"), plural: T("Rophix.Develop:Label.Plural.Pants"), upload: true },
	{ key: 38, name: T("Common.AssetTypes:Label.Plugins"), plural: T("Rophix.Develop:Label.Plural.Plugins") },
];

const CLOTHING = [2, 11, 12];

export function itemUrl(id, name, typeId) {
	return (CLOTHING.indexOf(typeId) !== -1 ? "/catalog/" : "/library/") + id + "/" + slug(name);
}

export function configureUrl(id, typeId) {
	return (CLOTHING.indexOf(typeId) !== -1 ? "/catalog/configure?id=" : "/library/configure?id=") + id;
}

function date(s) {
	const d = new Date(s);
	return isNaN(d) ? "" : (d.getMonth() + 1) + "/" + d.getDate() + "/" + d.getFullYear();
}

function UniverseRow({ r, menuOpen, openMenu, onEdit }) {
	const url = gameUrl(r.rootPlaceId, r.name);
	return (
		<React.Fragment>
			<table className="item-table" data-item-id={r.id} data-type="universes">
				<tbody>
					<tr>
						<td className="image-col">
							<a href={url} className="item-image"><Thumb kind="gameicon" id={r.id} size="150x150" alt={r.name} /></a>
						</td>
						<td className="name-col">
							<a className="title" href={url}>{r.name}</a>
							<table className="details-table">
								<tbody>
									<tr><td className="item-date"><span>{T("Rophix.Develop:Label.Updated")}</span>{date(r.updated)}</td></tr>
									<tr>
										<td className="activate-cell">
											<a className={r.isActive ? "place-active" : "place-inactive"} href={"/universes/configure?id=" + r.id}>{r.isActive ? T("Feature.Groups:Label.PublicGroup") : T("Feature.Groups:Label.PrivateGroup")}</a>
										</td>
									</tr>
								</tbody>
							</table>
						</td>
						<td className="stats-col" />
						<td className="edit-col">
							<a className="row-btn" href="#" onClick={e => { e.preventDefault(); onEdit(r); }}>{T("Feature.VerificationUpsell:Action.Edit")}</a>
						</td>
						<td className="menu-col">
							<div className="gear-button-wrapper">
								<a href="#" className={"gear-button" + (menuOpen ? " gear-open" : "")} onClick={e => openMenu(e, r)} />
							</div>
						</td>
					</tr>
				</tbody>
			</table>
			<div className="separator" />
		</React.Fragment>
	);
}

function PassRow({ r }) {
	const edit = "/universes/configure?id=" + r.game.id + "#passes";
	return (
		<React.Fragment>
			<table className="item-table" data-item-id={r.id} data-type="passes">
				<tbody>
					<tr>
						<td className="image-col">
							<a href={passUrl(r.id, r.name)} className="item-image"><Thumb kind="gamepass" id={r.id} size="150x150" alt={r.name} /></a>
						</td>
						<td className="name-col">
							<a className="title" href={passUrl(r.id, r.name)}>{r.name}</a>
							<table className="details-table">
								<tbody>
									<tr><td className="item-date"><span>{T("Rophix.Develop:Label.Game")}</span><a href={gameUrl(r.game.rootPlaceId, r.game.name)}>{r.game.name}</a></td></tr>
									<tr>
										<td className="activate-cell">
											<a className={r.isForSale ? "place-active" : "place-inactive"} href={edit}>{r.isForSale ? r.price + " Robux" : T("Feature.Catalog:Label.OffSale")}</a>
										</td>
									</tr>
								</tbody>
							</table>
						</td>
						<td className="stats-col"><div className="totals-label">{T("Rophix.Develop:Label.TotalSales")} <span>{r.sales}</span></div></td>
						<td className="edit-col"><a className="row-btn" href={edit}>{T("Feature.VerificationUpsell:Action.Edit")}</a></td>
						<td className="menu-col" />
					</tr>
				</tbody>
			</table>
			<div className="separator" />
		</React.Fragment>
	);
}

const TABS = [
	{ id: "creations", name: T("Rophix.Develop:Label.MyCreations"), path: BASE },
	{ id: "library", name: T("CommonUI.Features:Label.Library"), path: "/develop/library" },
	{ id: "devex", name: T("Feature.Home:HeadingDeveloperExchange"), path: "/develop/devex" },
	{ id: "payouts", name: T("Rophix.Develop:Label.PremiumPayouts"), path: "/develop/premium-payout" },
];

function MenuArea({ base, current, history, extra }) {
	return (
		<td className="menu-area divider-right">
			{extra}
			{MENU.map(m => (
				<a key={m.key} href={base + "?View=" + m.key} className={"tab-item" + (m === current ? " tab-item-selected" : "")}
					onClick={e => { e.preventDefault(); history.push(base + "?View=" + m.key); }}>{m.name}</a>
			))}
			<div id="StudioWidget">
				<div className="widget-name"><h3>{T("Rophix.Develop:Label.DeveloperResources")}</h3></div>
				<div className="content">
					<div id="LeftColumn"><div className="studio-icon"><span className="develop-studio-icon" /></div></div>
					<div id="RightColumn">
						<ul>
							<li><a href="/create" className="studio-launch">{T("Rophix.Develop:Label.Studio")}</a></li>
							<li><a href="https://developer.roblox.com/">{T("Rophix.Develop:Label.Docs")}</a></li>
							<li><a href="https://devforum.roblox.com/">{T("Feature.GroupManagement:Group.Chip.Community.Label")}</a></li>
							<li><a href="https://devforum.roblox.com/c/community-events">{T("CommonUI.Features:Label.sEvents")}</a></li>
						</ul>
					</div>
				</div>
			</div>
			<a href="/develop/creations?View=universes" className="translator-portal" onClick={e => e.preventDefault()}>{T("Rophix.Develop:Label.TranslatorPortal")}</a>
		</td>
	);
}

export default function Develop() {
	const { authenticated } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const [launch, launcher] = useLauncher();
	const location = useLocation();
	const history = useHistory();
	const q = new URLSearchParams(location.search);
	const view = q.get("View") || q.get("view");
	const current = MENU.find(m => (view ? String(m.key) === view : m.key === "universes")) || MENU[0];
	const path = location.pathname;
	const tabId = path.startsWith("/develop/library") ? "library" : path.startsWith("/develop/devex") ? "devex"
		: path.startsWith("/develop/premium-payout") ? "payouts" : "creations";
	const groupId = Number((path.match(/\/develop\/groups\/(\d+)/) || [])[1]) || 0;

	const [rows, setRows] = useState(null);
	const [next, setNext] = useState(null);
	const [menuFor, setMenuFor] = useState(null);
	const [refresh, setRefresh] = useState(0);
	const [groups, setGroups] = useState([]); // groups i can make creations for
	const [creating, setCreating] = useState(false);
	const [publicOnly, setPublicOnly] = useState(false);
	const contentRef = useRef(null);

	useEffect(() => {
		if (!authenticated) return;
		apiCall(apiUrl("develop", "/v1/user/groups/canmanage"), { method: "GET" })
			.then(r => setGroups(r.data || [])).catch(() => setGroups([]));
	}, [authenticated]);

	useEffect(() => { if (tabId !== "library") document.title = "Develop - " + SITE_NAME; }, [tabId]);

	useEffect(() => {
		const main = document.getElementById("container-main");
		if (main) main.classList.add("develop-mode");
		document.body.classList.add("develop-white");
		return () => {
			if (main) main.classList.remove("develop-mode");
			document.body.classList.remove("develop-white");
		};
	}, []);

	const load = useCallback((cursor) => {
		if (tabId === "creations" && current.key === "universes") {
			if (!cursor) setRows(null);
			apiCall(apiUrl("develop", (groupId ? "/v1/groups/" + groupId + "/universes?limit=50" : "/v1/user/universes?limit=50") + (cursor ? "&cursor=" + cursor : "")), { method: "GET" })
				.then(r => {
					const data = r.data.map(u => ({ ...u, universe: true, assetId: "u" + u.id }));
					setRows(old => (cursor && old ? old.concat(data) : data));
					setNext(r.nextPageCursor || null);
				})
				.catch(() => { setRows([]); setNext(null); });
			return;
		}
		if (tabId === "creations" && current.key === 34) {
			setRows(null);
			(async () => {
				const u = await apiCall(apiUrl("develop", (groupId ? "/v1/groups/" + groupId + "/universes" : "/v1/user/universes") + "?limit=100"), { method: "GET" }).catch(() => null);
				let out = [];
				for (const g of (u && u.data) || []) {
					const r = await apiCall(apiUrl("develop", "/v1/universes/" + g.id + "/game-passes/manage"), { method: "GET" }).catch(() => null);
					out = out.concat(((r && r.data) || []).map(p => ({ ...p, pass: true, assetId: "p" + p.id, game: g })));
				}
				setRows(out);
				setNext(null);
			})();
			return;
		}
		if (tabId !== "creations" || typeof current.key !== "number") { setRows([]); setNext(null); return; }
		if (!cursor) setRows(null);
		apiCall(apiUrl("develop", "/v1/develop/creations?assetTypeId=" + current.key + "&limit=50" + (groupId ? "&groupId=" + groupId : "") + (cursor ? "&cursor=" + cursor : "")), { method: "GET" })
			.then(r => { setRows(old => (cursor && old ? old.concat(r.data) : r.data)); setNext(r.nextPageCursor || null); })
			.catch(() => { setRows([]); setNext(null); });
	}, [current.key, groupId, tabId]);

	useEffect(() => { load(""); }, [load, refresh]);

	useEffect(() => {
		if (!menuFor) return;
		const close = e => { if (!e.target.closest || !e.target.closest(".gear-button-wrapper, #build-dropdown-menu")) setMenuFor(null); };
		document.addEventListener("mousedown", close);
		return () => document.removeEventListener("mousedown", close);
	}, [menuFor]);

	if (!authenticated && tabId !== "library") return <Redirect to={"/login?ReturnUrl=" + encodeURIComponent(path + location.search)} />;

	const base = groupId ? "/develop/groups/" + groupId : BASE;
	const tabs = groups.length ? [TABS[0], { id: "groups", name: T("Rophix.Develop:Label.GroupCreations"), path: "/develop/groups/" + groups[0].id }].concat(TABS.slice(1)) : TABS;
	const activeTab = groupId ? "groups" : tabId;

	function openMenu(e, row) {
		e.preventDefault();
		const wrap = e.currentTarget.closest(".gear-button-wrapper");
		const box = contentRef.current.getBoundingClientRect();
		const r = wrap.getBoundingClientRect();
		setMenuFor(menuFor && menuFor.row.assetId === row.assetId ? null : { row, top: r.bottom - box.top - 1, left: r.right - box.left - 127 });
	}

	
	async function setActive(row, on) {
		setMenuFor(null);
		try {
			await apiCall(apiUrl("develop", "/v1/universes/" + row.id + (on ? "/activate" : "/deactivate")), { method: "POST" });
			setRows(old => old.map(x => (x.assetId === row.assetId ? { ...x, isActive: on } : x)));
		} catch { /* row keeps its state */ }
	}

	let body;
	if (tabId === "devex" || tabId === "payouts") {
		body = (
			<div className="develop-simple-tab tab-active">
				<h2 className="header-text">{tabId === "devex" ? T("Feature.Home:HeadingDeveloperExchange") : T("Rophix.Develop:Label.PremiumPayouts")}</h2>
				<div className="develop-empty">{tabId === "devex"
					? T("Rophix.Develop:Label.TheDeveloperExchangeLetsYouCash")
					: T("Rophix.Develop:Label.PremiumPayoutsAreEarnedWhenPremium")}</div>
			</div>
		);
	} else {
		body = (
			<div id="MyCreationsTab" className="tab-active">
				<div className="BuildPageContent" ref={contentRef}>
					{tabId === "library" ? <LibraryTab /> : (
						<table id="build-page" data-asset-type-id={typeof current.key === "number" ? current.key : 0}>
							<tbody>
								<tr>
									<MenuArea base={base} current={current} history={history} />
									<td className="content-area">
											{groupId > 0 && groups.length > 0 && (
												<div className="group-selector">
													<select className="input-field form-control" value={groupId} onChange={e => history.push("/develop/groups/" + e.target.value + "?View=" + current.key)}>
														{groups.map(g => <option key={g.id} value={g.id}>{g.name}</option>)}
													</select>
												</div>
											)}
										{current.key === "universes" && <a id="CreatePlace" href="#" className="studio-launch create-new-button btn-medium btn-primary" onClick={e => { e.preventDefault(); setCreating(!creating); }}>{T("Rophix.Develop:Label.CreateNewGame")}</a>}
										{current.key === "universes" && creating && <CreateGameForm groupId={groupId} onDone={() => setRefresh(x => x + 1)} />}
										{current.upload && <UploadForm type={current} groupId={groupId} onDone={() => setRefresh(x => x + 1)} />}
										{current.key === "ads" && (groupId ? <div className="develop-empty">{T("Rophix.Develop:Label.UserAdsAreMadeAndPaid")} <a href={BASE + "?View=ads"}>{T("Rophix.Develop:Label.MyCreations")}</a>.</div> : <UserAdsView />)}
										{current.key === "sponsored" && (groupId ? <div className="develop-empty">{T("Rophix.Develop:Label.SponsorGroupGamesFrom")} <a href={BASE + "?View=sponsored"}>{T("Rophix.Develop:Label.MyCreations")}</a>.</div> : <SponsoredView />)}
										{current.key === 21 && <BadgesView groupId={groupId} />}
										{current.key !== "ads" && current.key !== "sponsored" && current.key !== 21 && <>
										<table className="section-header">
											<tbody>
												<tr>
													<td className="content-title">
														<div>
															<h2 className="header-text">{current.name}</h2>
															<span className="aside-text" />
															{current.key === "universes" && <label className="checkbox-label active-only-checkbox"><input type="checkbox" checked={publicOnly} onChange={e => setPublicOnly(e.target.checked)} />{T("Rophix.Develop:Label.ShowPublicOnly")}</label>}
														</div>
													</td>
												</tr>
											</tbody>
										</table>
										<div className="items-container">
											{rows === null && <div className="build-loading-container"><div className="buildpage-loading-container"><span className="spinner spinner-default" /></div></div>}
											{rows && rows.length === 0 && <div className="develop-empty">{T(groupId ? "Rophix.Develop:Message.GroupHasNotCreated" : "Rophix.Develop:Message.YouHaveNotCreated", { items: current.plural })}</div>}
											{rows && rows.filter(r => !(r.universe && publicOnly && !r.isActive)).map(r => {
												if (r.universe) return <UniverseRow key={r.assetId} r={r} menuOpen={menuFor && menuFor.row.assetId === r.assetId} openMenu={openMenu} onEdit={g => launch("studio", { placeId: g.rootPlaceId, universeId: g.id })} />;
												if (r.pass) return <PassRow key={r.assetId} r={r} />;
												const clothing = CLOTHING.indexOf(r.assetTypeId) !== -1;
												return (
													<React.Fragment key={r.assetId}>
														<table className="item-table" data-item-id={r.assetId} data-type="assets">
															<tbody>
																<tr>
																	<td className="image-col">
																		<a href={itemUrl(r.assetId, r.name, r.assetTypeId)} className="item-image">
																			<Thumb kind="asset" id={r.assetId} size="150x150" alt={r.name} />
																		</a>
																	</td>
																	<td className="name-col">
																		<a className="title" href={itemUrl(r.assetId, r.name, r.assetTypeId)}>{r.name}</a>
																		<table className="details-table">
																			<tbody>
																				<tr><td className="item-date"><span>{T("Rophix.Develop:Label.Created")}</span>{date(r.created)}</td></tr>
																				<tr>
																					<td className="activate-cell">
																						{/* 2019 build page status: eye sprite, links to the sale settings */}
																						<a className={r.isForSale ? "place-active" : "place-inactive"} href={configureUrl(r.assetId, r.assetTypeId)}>
																							{clothing ? (r.isForSale ? r.priceInRobux + " Robux" : T("Feature.Catalog:Label.OffSale")) : (r.isForSale ? T("Feature.Item:Label.Free") : T("Feature.Catalog:Label.OffSale"))}
																						</a>
																					</td>
																				</tr>
																			</tbody>
																		</table>
																	</td>
																	<td className="stats-col">
																		{clothing && <div className="totals-label">{T("Rophix.Develop:Label.TotalSales")} <span>{r.sales}</span></div>}
																	</td>
																	<td className="edit-col">
																		<a className="row-btn" href={configureUrl(r.assetId, r.assetTypeId)}>{T("Feature.VerificationUpsell:Action.Edit")}</a>
																	</td>
																	<td className="menu-col">
																		<div className="gear-button-wrapper">
																			<a href="#" className={"gear-button" + (menuFor && menuFor.row.assetId === r.assetId ? " gear-open" : "")} onClick={e => openMenu(e, r)} />
																		</div>
																	</td>
																</tr>
															</tbody>
														</table>
														<div className="separator" />
													</React.Fragment>
												);
											})}
											{next && <a href="#" className="load-more-assets btn-control btn-control-small" onClick={e => { e.preventDefault(); load(next); }}>{T("CreatorDashboard.Controls:Action.More")} {current.name}</a>}
										</div>
										</>}
									</td>
								</tr>
							</tbody>
						</table>
					)}
					{menuFor && menuFor.row.universe && (
						<div id="build-dropdown-menu" style={{ display: "block", top: menuFor.top, left: menuFor.left }}>
							<a href={"/universes/configure?id=" + menuFor.row.id}>{T("CommonUI.Features:Label.ConfigureGame")}</a>
							<a href="#" onClick={e => { e.preventDefault(); setActive(menuFor.row, !menuFor.row.isActive); }}>{menuFor.row.isActive ? T("Rophix.Develop:Label.MakePrivate") : T("Rophix.Develop:Label.MakePublic")}</a>
							<a href={gameUrl(menuFor.row.rootPlaceId, menuFor.row.name)}>{T("Rophix.Develop:Label.ViewOnSite")}</a>
							<a href={"/user-ads/create?targetId=" + menuFor.row.rootPlaceId + "&targetType=Asset"}>{T("Feature.Item:Action.Advertise")}</a>
							<a href={"/sponsored-games/create?universeId=" + menuFor.row.id}>{T("Rophix.Develop:Label.Sponsor")}</a>
						</div>
					)}
					{menuFor && !menuFor.row.universe && (
						<div id="build-dropdown-menu" style={{ display: "block", top: menuFor.top, left: menuFor.left }}>
							<a href={configureUrl(menuFor.row.assetId, menuFor.row.assetTypeId)}>{T("Feature.Item:Action.Configure")}</a>
							<a href={itemUrl(menuFor.row.assetId, menuFor.row.name, menuFor.row.assetTypeId)}>{CLOTHING.indexOf(menuFor.row.assetTypeId) !== -1 ? T("Rophix.Develop:Label.ViewInAvatarShop") : T("Rophix.Develop:Label.ViewInLibrary")}</a>
							<a href={"/user-ads/create?targetId=" + menuFor.row.assetId + "&targetType=Asset"}>{T("Feature.Item:Action.Advertise")}</a>
						</div>
					)}
				</div>
				<div className="Ads_WideSkyscraper">
					<Ad slot={2} title="Roblox_Build_Right_160x600" name="Roblox_Build_Right_160x600" adSlot="Roblox_Build_Right_160x600" />
				</div>
			</div>
		);
	}

	return (
		<div className="develop-page">
			<div id="Leaderboard-Abp" className="abp leaderboard-abp">
				<Ad slot={1} title="Roblox_Build_Top_728x90" name="Roblox_Build_Top_728x90" adSlot="Roblox_Build_Top_728x90" />
			</div>
			<div id="DevelopTabs" className="tab-container">
				{tabs.map(t => (
					<div key={t.id} className={t.id === activeTab ? "tab-active" : ""} onClick={() => history.push(t.path)}>{t.name}</div>
				))}
			</div>
			<div>{body}</div>
			{launcher}
		</div>
	);
}
