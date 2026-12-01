import React, { useCallback, useEffect, useState } from "react";
import { useParams, useHistory, useLocation } from "react-router-dom";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import { slug } from "../catalog/constants";
import { gameUrl, passUrl } from "../games/shared";
import "../../styles/pages/inventory.css";

import { T, SITE_NAME } from "../../i18n";

const sub = (name, id, filter) => ({ name, id, filter: filter || null });
const CATEGORIES = [
	{ name: "Heads", type: "Head", items: [sub("Heads", 17)] },
	{ name: "Faces", type: "Face", items: [sub("Faces", 18)] },
	{ name: "Gear", type: "Gear", items: [sub("Gear", 19)] },
	{ name: "T-Shirts", type: "TShirt", items: [sub("T-Shirts", 2)] },
	{ name: "Shirts", type: "Shirt", items: [sub("Shirts", 11)] },
	{ name: "Pants", type: "Pants", items: [sub("Pants", 12)] },
	{ name: "Decals", type: "Decal", items: [sub("Decals", 13)] },
	{ name: "Models", type: "Model", items: [sub("Models", 10)] },
	{ name: "Plugins", type: "Plugin", items: [sub("Plugins", 38)] },
	{ name: "Animations", type: "Animation", items: [sub("Animations", 24)] },
	{ name: "Audio", type: "Audio", items: [sub("Audio", 3)] },
	{ name: "Meshes", type: "MeshPart", items: [sub("Meshes", 40)] },
	{ name: "Video", type: "Video", items: [sub("Video", 62)] },
	{
		name: "Accessories", type: "Accessories", items: [
			sub("Hats", 8), sub("Hair", 41), sub("Face", 42), sub("Neck", 43),
			sub("Shoulder", 44), sub("Front", 45), sub("Back", 46), sub("Waist", 47)
		]
	},
	{ name: "Emotes", type: "EmoteAnimation", items: [sub("Emotes", 61)] },
	{
		name: "Places", type: "Place", items: [
			sub("Created by Me", 9, "Created"), sub("Purchased", 9, "Purchased"),
			sub("My Games", 9, "MyGames"), sub("Other Games", 9, "OtherGames")
		]
	},
	{ name: "VIP Servers", type: "PrivateServers", items: [sub("My VIP Servers", 9, "MyPrivateServers"), sub("Other VIP Servers", 9, "OtherPrivateServers")] },
	{ name: "Badges", type: "Badge", items: [sub("Badges", 21)] },
	{ name: "Game Passes", type: "GamePass", items: [sub("Game Passes", 34)] },
	{
		name: "Avatar Animations", type: "AvatarAnimations", items: [
			sub("Run", 53), sub("Walk", 55), sub("Fall", 50), sub("Jump", 52),
			sub("Idle", 51), sub("Swim", 54), sub("Climb", 48)
		]
	},
].sort((a, b) => a.name.localeCompare(b.name));

const VISITOR_CATEGORIES = CATEGORIES.filter(c => c.type !== "PrivateServers")
	.map(c => (c.type === "Place" ? { ...c, items: [sub("Places", 9, "Created")] } : c));

const SHOW = {
	"Accessories": "Common.AssetTypes:Label.Accessories",
	"Animations": "Common.AssetTypes:Label.Animations",
	"Audio": "Common.AssetTypes:Label.Audio",
	"Avatar Animations": "Common.AssetTypes:Label.AvatarAnimations",
	"Back": "Common.AssetTypes:Label.Back",
	"Badges": "Common.AssetTypes:Label.Badges",
	"Climb": "Common.AssetTypes:Label.Climb",
	"Created by Me": "Feature.Inventory:Label.CreatedByMe",
	"Decals": "Common.AssetTypes:Label.Decals",
	"Emotes": "Common.AssetTypes:Label.Emotes",
	"Face": "Common.AssetTypes:Label.Face",
	"Faces": "Common.AssetTypes:Label.Faces",
	"Fall": "Common.AssetTypes:Label.Fall",
	"Front": "Common.AssetTypes:Label.Front",
	"Game Passes": "Rophix.Inventory:Label.GamePasses",
	"Gear": "Common.AssetTypes:Label.Gear",
	"Hair": "Common.AssetTypes:Label.Hair",
	"Hats": "Common.AssetTypes:Label.Hats",
	"Heads": "Common.AssetTypes:Label.Heads",
	"Idle": "Common.AssetTypes:Label.Idle",
	"Jump": "Common.AssetTypes:Label.Jump",
	"Meshes": "Common.AssetTypes:Label.Meshes",
	"Models": "Common.AssetTypes:Label.Models",
	"My Games": "Rophix.Inventory:Label.MyGames",
	"My VIP Servers": "Feature.Inventory:Label.MyVipServers",
	"Neck": "Common.AssetTypes:Label.Neck",
	"Other Games": "Rophix.Inventory:Label.OtherGames",
	"Other VIP Servers": "Feature.Inventory:Label.OtherVipServers",
	"Pants": "Common.AssetTypes:Label.Pants",
	"Places": "Feature.Inventory:Label.Places",
	"Plugins": "Common.AssetTypes:Label.Plugins",
	"Purchased": "Feature.Inventory:Label.Purchased",
	"Run": "Common.AssetTypes:Label.Run",
	"Shirts": "Common.AssetTypes:Label.Shirts",
	"Shoulder": "Common.AssetTypes:Label.Shoulder",
	"Swim": "Common.AssetTypes:Label.Swim",
	"T-Shirts": "Common.AssetTypes:Label.TShirts",
	"VIP Servers": "Feature.Inventory:Label.VipServers",
	"Video": "Common.AssetTypes:Label.Video",
	"Waist": "Common.AssetTypes:Label.Waist",
	"Walk": "Common.AssetTypes:Label.Walk",
};
const show = n => (SHOW[n] ? T(SHOW[n]) : n);

const DEFAULT = "Accessories";
const LIBRARY = ["Decal", "Model", "Audio", "Video", "Plugin", "MeshPart"];
const NO_SECTION = ["Place", "Badge", "GamePass", "Animation", "PrivateServers"];
const PAGE = 30;

function twoLines(text) {
	const mid = text.length / 2;
	let best = -1;
	for (let i = 0; i < text.length; i++) if (text[i] === " " && (best < 0 || Math.abs(i - mid) < Math.abs(best - mid))) best = i;
	return best < 0 ? text : text.slice(0, best) + "\n" + text.slice(best + 1);
}

const key = s => s.toLowerCase().replace(/[^a-z0-9]+/g, "-");

function readHash(hash, cats) {
	const [c, s] = (hash || "").replace(/^#!?\/?/, "").split("/");
	const cat = cats.find(x => key(x.name) === c) || cats.find(x => x.name === DEFAULT);
	const subcat = cat.items.find(x => key(x.name) === s) || cat.items[0];
	return { cat, subcat };
}

export default function Inventory({ pageType }) {
	const favorites = pageType === "favorites";
	const { id } = useParams();
	const userId = Number(id);
	const history = useHistory();
	const location = useLocation();
	const { user } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const api = useCallback((service, path, method, body) => apiCall(apiUrl(service, path), {
		method: method || "GET",
		body: body === undefined ? undefined : JSON.stringify(body)
	}), [apiUrl]);

	const own = !!user && user.id === userId;
	const cats = own ? CATEGORIES : VISITOR_CATEGORIES;
	const { cat, subcat } = readHash(location.hash, cats);
	const [owner, setOwner] = useState(null);
	const [canView, setCanView] = useState(true);
	const [items, setItems] = useState(null);
	const [page, setPage] = useState(1);
	const [maps, setMaps] = useState({ cat: {}, sub: {} });
	const [ddOpen, setDdOpen] = useState(null);
	const [hover, setHover] = useState(null);

	useEffect(() => {
		const main = document.getElementById("container-main");
		if (!main) return;
		main.classList.add("inventory-mode");
		return () => main.classList.remove("inventory-mode");
	}, []);

	useEffect(() => {
		api("users", "/v1/users/" + userId).then(setOwner).catch(() => setOwner(false));
		api("inventory", "/v1/users/" + userId + "/can-view-inventory").then(r => setCanView(!r || r.canView !== false)).catch(() => {});
		Promise.all([
			api("catalog", "/v1/asset-to-category").catch(() => ({})),
			api("catalog", "/v1/asset-to-subcategory").catch(() => ({})),
		]).then(([c, s]) => setMaps({ cat: c || {}, sub: s || {} }));
	}, [userId]);

	useEffect(() => {
		if (owner) document.title = (favorites ? "Favorites" : "Inventory") + " - " + SITE_NAME;
	}, [owner, favorites]);

	useEffect(() => {
		let dead = false;
		setItems(null);
		setPage(1);
		async function load() {
			let list = [];
			if (cat.type === "Badge") {
				if (!favorites) {
					const r = await api("badges", "/v1/users/" + userId + "/badges?limit=100&sortOrder=Desc").catch(() => null);
					list = ((r && r.data) || []).map(b => ({ kind: "badge", id: b.id, name: b.name, url: "/badges/" + b.id + "/" + slug(b.name) }));
				}
			} else if (cat.type === "GamePass") {
				if (!favorites) {
					const r = await api("inventory", "/v2/users/" + userId + "/inventory/34?limit=100&sortOrder=Desc").catch(() => null);
					list = ((r && r.data) || []).map(a => ({ kind: "gamepass", id: a.assetId, name: a.name, url: passUrl(a.assetId, a.name) }));
				}
			} else if (cat.type === "Place") {
				if (!favorites) list = await placesAsync(subcat.filter);
			} else if (subcat.id !== 9 && subcat.id !== 34) {
				let cursor = "";
				for (let i = 0; i < 10; i++) {
					const path = favorites
						? "/v1/favorites/users/" + userId + "/favorites/" + subcat.id + "/assets?limit=100" + (cursor ? "&cursor=" + cursor : "")
						: "/v2/users/" + userId + "/inventory/" + subcat.id + "?limit=100&sortOrder=Desc" + (cursor ? "&cursor=" + cursor : "");
					const r = await api(favorites ? "catalog" : "inventory", path).catch(() => null);
					if (!r) break;
					list = list.concat((r.data || []).map(a => ({ kind: "asset", id: a.assetId, name: a.name })));
					if (!r.nextPageCursor) break;
					cursor = r.nextPageCursor;
				}
				const details = {};
				for (let i = 0; i < list.length; i += 100) {
					const d = await api("catalog", "/v1/catalog/items/details", "POST", { items: list.slice(i, i + 100).map(x => ({ itemType: "Asset", id: x.id })) }).catch(() => null);
					((d && d.data) || []).forEach(x => { details[x.id] = x; });
				}
				list = list.map(x => {
					const d = details[x.id];
					return { ...x, url: "/catalog/" + x.id + "/" + slug(x.name), detail: d || null };
				});
			}
			if (!dead) setItems(list);
		}
		load();
		return () => { dead = true; };
	}, [userId, favorites, cat.name, subcat.name, owner && owner.name]);

	async function placesAsync(filter) {
		const card = u => ({
			kind: "gameicon", id: u.id, name: u.name, url: gameUrl(u.rootPlaceId, u.name),
			detail: { creatorTargetId: u.creatorTargetId, creatorName: u.creatorName, creatorType: u.creatorType }
		});
		const pages = async path => {
			let out = [], cursor = "";
			for (let i = 0; i < 10; i++) {
				const r = await api("develop", path + (path.indexOf("?") < 0 ? "?" : "&") + "limit=50" + (cursor ? "&cursor=" + cursor : "")).catch(() => null);
				if (!r) break;
				out = out.concat(r.data || []);
				if (!r.nextPageCursor) break;
				cursor = r.nextPageCursor;
			}
			return out;
		};
		if (filter === "Purchased") return []; // no paid access places yet
		if (filter === "OtherGames") {
			if (!own) return [];
			const g = await api("develop", "/v1/user/groups/canmanage").catch(() => null);
			let out = [];
			for (const grp of (g && g.data) || []) out = out.concat(await pages("/v1/groups/" + grp.id + "/universes"));
			return out.map(card);
		}
		if (own) return (await pages("/v1/user/universes")).map(card); // private ones too
		const r = await api("games", "/v2/users/" + userId + "/games?accessFilter=Public&limit=50&sortOrder=Desc").catch(() => null);
		return ((r && r.data) || []).map(u => card({
			id: u.id, name: u.name, rootPlaceId: u.rootPlace && u.rootPlace.id,
			creatorTargetId: userId, creatorName: owner ? owner.name : "", creatorType: "User"
		}));
	}

	function go(c, s) {
		setDdOpen(null);
		history.push(location.pathname + "#!/" + key(c.name) + (c.items.length > 1 ? "/" + key((s || c.items[0]).name) : ""));
	}

	if (owner === false) {
		return <div className="section-content-off">{T("Rophix.Inventory:Label.ThisUserDoesNotExist")}</div>;
	}

	const name = owner ? owner.name : "";
	const section = NO_SECTION.indexOf(cat.type) !== -1 ? null : (LIBRARY.indexOf(cat.type) !== -1 ? "library" : "catalog");
	const getMoreUrl = section === "library"
		? "/develop/library?Category=" + (maps.cat[subcat.id] || "") + "&CatalogContext=2"
		: "/catalog?Category=" + (maps.cat[subcat.id] || "") + (maps.sub[subcat.id] ? "&Subcategory=" + maps.sub[subcat.id] : "");
	const plural = show(cat.name);
	const exploreMsg = section === "library" ? T("Feature.Inventory:Message.ExploreLibraryForItems", { itemsPlural: plural }) : T("Feature.Inventory:Message.ExploreAvatarShopForItems", { itemsPlural: plural });
	const emptyMsg = own
		? (favorites ? T("Feature.Inventory:Message.YouHaveNoFavoritesCategory") : T("Feature.Inventory:Message.YouHaveNoItemsCategory"))
		: (favorites ? T("Feature.Inventory:Message.UserHasNoFavoritesCategory") : T("Feature.Inventory:Message.UserHasNoItemsCategory"));
	const showFind = !favorites && subcat.id !== 21 && subcat.id !== 34 && cat.type !== "Place";
	const pages = items ? Math.max(1, Math.ceil(items.length / PAGE)) : 1;
	const shown = items ? items.slice((page - 1) * PAGE, page * PAGE) : [];
	const heading = favorites
		? (own ? T("Common.GameSorts:Label.MyFavorites") : T("Rophix.Inventory:Heading.UserFavorites", { username: name }))
		: (own ? T("Feature.Inventory:Heading.MyInventory") : name + "'s Inventory");

	return (
		<div className="inventory-page">
			<div id="inventory-container">
				<div className="row page-content">
					<h1>{owner ? heading : ""}</h1>

					<div className="col-xs-12 rbx-tabs-vertical assets-explorer-main-content">
						<div className="tab-content-group">
							{/* small screens get dropdowns instead of the vertical menu */}
							<div className="category-dropdown">
								<h3>{T("Feature.Inventory:Heading.Category")}</h3>
								<div className={"input-group-btn" + (ddOpen === "cat" ? " open" : "")}>
									<button type="button" className="input-dropdown-btn" onClick={() => setDdOpen(ddOpen === "cat" ? null : "cat")}>
										<span className="rbx-selection-label">{show(cat.name)}</span>
										<span className="icon-down-16x16" />
									</button>
									<ul className="dropdown-menu" role="menu">
										{cats.map(c => <li key={c.name} onClick={() => go(c)}><a>{show(c.name)}</a></li>)}
									</ul>
								</div>
								{cat.items.length > 1 && (
									<div className="subcategory-dropdown">
										<h3>{T("Feature.Inventory:Heading.Subcategory")}</h3>
										<div className={"input-group-btn" + (ddOpen === "sub" ? " open" : "")}>
											<button type="button" className="input-dropdown-btn" onClick={() => setDdOpen(ddOpen === "sub" ? null : "sub")}>
												<span className="rbx-selection-label">{show(subcat.name)}</span>
												<span className="icon-down-16x16" />
											</button>
											<ul className="dropdown-menu" role="menu">
												{cat.items.map(s => <li key={s.name} onClick={() => go(cat, s)}><a>{show(s.name)}</a></li>)}
											</ul>
										</div>
									</div>
								)}
							</div>

							<div className="menu-vertical-container category-tabs">
								<h3>{T("Feature.Inventory:Heading.Category")}</h3>
								<ul id="vertical-menu" className="menu-vertical submenus">
									{cats.map(c => (
										<li
											key={c.name}
											className={"menu-option" + (c.name === cat.name ? " active" : "")}
											onClick={() => { setHover(null); go(c); }}
											onMouseEnter={() => setHover(c.name)}
											onMouseLeave={() => setHover(null)}
										>
											<a className="menu-option-content">
												<span className="menu-text font-caption-header">{show(c.name)}</span>
												{c.items.length > 1 && <span className="icon-right-16x16" />}
											</a>
											{c.items.length > 1 && (
												<div className="menu-secondary-container" style={hover === c.name ? { display: "block" } : undefined}>
													<ul className="menu-secondary">
														{c.items.map(s => (
															<li
																key={s.name}
																className={"menu-secondary-option" + (c.name === cat.name && s.name === subcat.name ? " active" : "")}
																onClick={e => { e.stopPropagation(); setHover(null); go(c, s); }}
															>
																<span className="font-caption-header menu-text">{show(s.name)}</span>
															</li>
														))}
													</ul>
												</div>
											)}
										</li>
									))}
								</ul>
							</div>

							<div className="tab-content rbx-tab-content">
								<div className="current-items">
									<div className={"container-header" + (cat.type === "Place" && own ? " place-header" : "")}>
										<div className="assets-explorer-title">
											<div className={cat.items.length > 1 ? "hidden-xs" : ""}>
												<ul className="breadcrumb-container">
													<li><span>{show(cat.name)}</span></li>
													{cat.items.length > 1 && <li><span className="icon-right-16x16" /></li>}
													{cat.items.length > 1 && <li><span>{show(subcat.name)}</span></li>}
												</ul>
											</div>
										</div>
										{section && (
											<div className="header-content">
												<a href={getMoreUrl} className="btn btn-more btn-primary-md btn-growth-md">{T("Feature.Inventory:Action.GetMore")}</a>
												<div className="small text get-more">
													<pre className="get-more-text">{twoLines(exploreMsg)}</pre>
												</div>
											</div>
										)}
									</div>

									{!canView && (
										<div className="item-cards">
											<div className="section-content-off"><span>{T("Feature.Inventory:Message.UserInventoryHidden")}</span></div>
										</div>
									)}
									{canView && items && items.length < 1 && (
										<div className="item-cards">
											<div className="section-content-off">
												<span>{emptyMsg}</span>
												{showFind && section && (
													<span>
														{T(section === "library" ? "Feature.Inventory:Message.TryLibraryLink" : "Feature.Inventory:Message.TryAvatarShopLink", { startLink: text => <a className="text-link" href={getMoreUrl}>{text}</a> })}
													</span>
												)}
											</div>
										</div>
									)}
									{canView && items === null && <div className="item-cards"><span className="spinner spinner-default" /></div>}
									{canView && items && items.length > 0 && (
										<ul id="assetsItems" className="hlist item-cards item-cards-embed">
											{shown.map(item => {
												const d = item.detail;
												const r = d ? d.itemRestrictions || [] : [];
												const tag = r.indexOf("LimitedUnique") !== -1 ? "icon-limited-unique-label" : r.indexOf("Limited") !== -1 ? "icon-limited-label" : null;
												const price = d ? d.lowestPrice || d.price || 0 : 0; // limiteds: cheapest reseller
												return (
													<li key={item.kind + item.id} className="list-item item-card">
														<div className="item-card-container">
															<a href={item.url} className="item-card-link">
																<div className="item-card-thumb-container">
																	<span className="thumbnail-2d-container item-card-thumb">
																		<Thumb kind={item.kind} id={item.id} size="150x150" alt={item.name} />
																	</span>
																	{tag && <span className={tag} />}
																</div>
																<div className="item-card-name" title={item.name}>
																	<span>{item.name}</span>
																</div>
															</a>
															{d && (
																<div className="text-overflow item-card-label">
																	<span>{T("Feature.GameDetails:Label.By")} </span>
																	<a className="creator-name text-overflow text-link" href={d.creatorType === "Group" ? "/groups/" + d.creatorTargetId + "/" + slug(d.creatorName) : "/users/" + d.creatorTargetId + "/profile"}>{d.creatorName}</a>
																</div>
															)}
															{item.kind === "asset" && (
																<div className="text-overflow item-card-price">
																	{price > 0 && <><span className="icon-robux-16x16" />{" "}</>}
																	{price > 0 && <span className="text-robux-tile">{price.toLocaleString()}</span>}
																	{price <= 0 && (
																		<span className="text-label">
																			{d && d.priceStatus === "Free"
																				? <span className="text-overflow font-caption-body text-robux-tile">{T("Feature.Item:Label.Free")}</span>
																				: <span className="text-overflow font-caption-body">{d && d.priceStatus === "No Resellers" ? T("Feature.Catalog:LabelNoResellers") : T("Feature.Inventory:Label.Offsale")}</span>}
																		</span>
																	)}
																</div>
															)}
														</div>
													</li>
												);
											})}
										</ul>
									)}

									{canView && items && items.length > PAGE && (
										<div className="pager-holder">
											<ul className="pager">
												<li className={"pager-prev" + (page > 1 ? "" : " disabled")}>
													<a onClick={() => page > 1 && setPage(page - 1)}><span className="icon-back" /></a>
												</li>
												<li><span>{T("CommonUI.Controls:Label.CurrentPage", { currentPage: page })}</span></li>
												<li className={"pager-next" + (page < pages ? "" : " disabled")}>
													<a onClick={() => page < pages && setPage(page + 1)}><span className="icon-next" /></a>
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
		</div>
	);
}
