import React, { useCallback, useEffect, useRef, useState } from "react";
import { useParams } from "react-router-dom";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import Thumb3d, { use3dPref, webglOk } from "../../components/common/thumb/three";
import Modal from "../../components/common/modal";
import Ad from "../../components/common/ad";
import ResalePane from "./resale";
import { slug, priceStatusText } from "../catalog/constants";
import "../../styles/common/recommendations.css";
import "../../styles/pages/catalog/item.css";

import { T } from "../../i18n";
import { assetTypeLabel } from "../../i18n/assetTypes";
const THREE_DEE = [2, 8, 11, 12, 17, 19, 27, 28, 29, 30, 31, 41, 42, 43, 44, 45, 46, 47];

const TYPE_LABEL = {
	2: "Clothing | T-Shirt", 8: "Accessory | Hat", 11: "Clothing | Shirt", 12: "Clothing | Pants",
	17: "Body Part | Head", 18: "Body Part | Face", 19: "Gear", 27: "Body Part | Torso",
	28: "Body Part | Right Arm", 29: "Body Part | Left Arm", 30: "Body Part | Left Leg", 31: "Body Part | Right Leg",
	32: "Package", 41: "Accessory | Hair", 42: "Accessory | Face", 43: "Accessory | Neck",
	44: "Accessory | Shoulder", 45: "Accessory | Front", 46: "Accessory | Back", 47: "Accessory | Waist",
	48: "Animation | Climb", 50: "Animation | Fall", 51: "Animation | Idle", 52: "Animation | Jump",
	53: "Animation | Run", 54: "Animation | Swim", 55: "Animation | Walk", 61: "Animation | Emote",
	// library types
	1: "Image", 3: "Audio", 4: "Mesh", 9: "Place", 10: "Model", 13: "Decal", 24: "Animation", 38: "Plugin", 40: "Mesh Part", 62: "Video"
};
const LIBRARY_CATEGORY = { 10: 6, 13: 8, 3: 9, 4: 22, 40: 22, 38: 7, 62: 23, 24: 24 };
const CLOTHING = [2, 11, 12];

function longDate(s) {
	const d = new Date(s);
	if (isNaN(d)) return "";
	const m = ["Jan.", "Feb.", "Mar.", "Apr.", "May", "Jun.", "Jul.", "Aug.", "Sep.", "Oct.", "Nov.", "Dec."][d.getMonth()];
	return m + " " + d.getDate() + ", " + d.getFullYear();
}
const SUBCATEGORY = { 2: 13, 8: 9, 11: 12, 12: 14, 17: 15, 18: 10, 19: 5, 41: 20, 42: 21, 43: 22, 44: 23, 45: 24, 46: 25, 47: 26 };
const WEARABLE = new Set([2, 8, 11, 12, 17, 18, 19, 27, 28, 29, 30, 31, 41, 42, 43, 44, 45, 46, 47, 48, 50, 51, 52, 53, 54, 55, 61]);

function shortCount(n) {
	if (n >= 1000000) return Math.floor(n / 1000000) + "M+";
	if (n >= 1000) return Math.floor(n / 1000) + "K+";
	return String(n);
}

function PriceLabel({ price, color }) {
	if (price === 0) return <span className="text-robux text-free">{T("Feature.Item:Label.Free")}</span>;
	return <><span className={"icon-robux" + (color ? "-" + color : "") + "-16x16"} />{" "}<span className="text-robux">{price.toLocaleString()}</span></>;
}

// ItemPurchase AssetName
function AssetName({ name }) {
	return <span className="font-bold">{name}</span>;
}

function Robux({ amount, large }) {
	if (!large) return <span className="text-nowrap"><span className="icon-robux-16x16" /> <span className="text-robux">{amount.toLocaleString()}</span></span>;
	return (
		<div className="icon-text-wrapper clearfix icon-robux-price-container">
			<span className="icon-robux-16x16" />
			<span className="text-robux-lg">{amount.toLocaleString()}</span>
		</div>
	);
}

export default function CatalogItem() {
	const { id } = useParams();
	const assetId = Number(id);
	const { user, refresh } = useAuthStore();
	const { apiUrl } = useConfigStore();

	const [data, setData] = useState(null);
	const [missing, setMissing] = useState(false);
	const [owned, setOwned] = useState(false);
	const [worn, setWorn] = useState(false);
	const [fav, setFav] = useState(false);
	const [favCount, setFavCount] = useState(0);
	const [modal, setModal] = useState(null);
	const [busy, setBusy] = useState(false);
	const [inProfile, setInProfile] = useState(false);
	const [tryOn, setTryOn] = useState(false);
	const [playing3d, setPlaying3d] = useState(false); // emote preview on your avatar
	const [pref, setPref] = use3dPref();
	const [gl] = useState(webglOk);
	const [alert, setAlert] = useState(null);
	// limited resale
	const [resale, setResale] = useState(null);
	const [resaleFailed, setResaleFailed] = useState(false);
	const [resaleTab, setResaleTab] = useState("priceChart");
	const [resRows, setResRows] = useState([]);
	const [resCursor, setResCursor] = useState(null);
	const [resLoading, setResLoading] = useState(false);
	const [removing, setRemoving] = useState({});
	const [copies, setCopies] = useState(null);
	const [resaleVer, setResaleVer] = useState(0);
	const audioRef = useRef(null);
	const [playing, setPlaying] = useState(false);
	useEffect(() => () => { if (audioRef.current) audioRef.current.pause(); }, []);

	const api = useCallback((service, path, method, body) => apiCall(apiUrl(service, path), {
		method: method || "GET",
		body: body === undefined ? undefined : JSON.stringify(body)
	}), [apiUrl]);

	const flash = useCallback((type, text) => {
		setAlert({ type, text });
		setTimeout(() => setAlert(a => (a && a.text === text ? null : a)), 3000);
	}, []);

	useEffect(() => {
		let dead = false;
		setData(null);
		setMissing(false);
		api("catalog", "/v1/catalog/items/" + assetId + "/details")
			.then(r => { if (!dead) { setData(r); setFavCount(r.item.favoriteCount || 0); document.title = r.item.name + " - ROPHIX"; } })
			.catch(() => { if (!dead) setMissing(true); });
		return () => { dead = true; };
	}, [api, assetId]);

	useEffect(() => {
		const main = document.getElementById("container-main");
		if (!main) return;
		main.classList.add("item-mode");
		return () => main.classList.remove("item-mode");
	}, []);

	const [recs, setRecs] = useState([]);

	const [menuOpen, setMenuOpen] = useState(false);
	const menuRef = useRef(null);
	useEffect(() => {
		if (!menuOpen) return;
		const close = e => { if (menuRef.current && !menuRef.current.contains(e.target)) setMenuOpen(false); };
		document.addEventListener("mousedown", close);
		return () => document.removeEventListener("mousedown", close);
	}, [menuOpen]);
	useEffect(() => {
		if (!data) return;
		let dead = false;
		const libCat = LIBRARY_CATEGORY[data.item.assetType];
		if (libCat) {
			api("catalog", "/v1/library/search?category=" + libCat + "&limit=8")
				.then(r => { if (!dead) setRecs((r.data || []).filter(x => x.id !== assetId).slice(0, 7).map(x => ({ ...x, library: true, priceStatus: "Free" }))); })
				.catch(() => { if (!dead) setRecs([]); });
			return () => { dead = true; };
		}
		const sub = SUBCATEGORY[data.item.assetType];
		const q = sub ? "category=1&subcategory=" + sub : "category=1";
		(async () => {
			try {
				let ids = ((await api("catalog", "/v1/search/items?" + q + "&limit=60")).data || []).map(x => x.id).filter(x => x !== assetId);
				if (ids.length < 3) ids = ((await api("catalog", "/v1/search/items?category=1&limit=60")).data || []).map(x => x.id).filter(x => x !== assetId);
				if (!ids.length) { if (!dead) setRecs([]); return; }
				const d = await api("catalog", "/v1/catalog/items/details", "POST", { items: ids.slice(0, 7).map(id => ({ itemType: "Asset", id })) });
				if (!dead) setRecs(d.data || []);
			} catch (e) { if (!dead) setRecs([]); }
		})();
		return () => { dead = true; };
	}, [api, data, assetId]);

	useEffect(() => {
		if (!user) return;
		let dead = false;
		api("inventory", "/v1/users/" + user.id + "/items/Asset/" + assetId).then(r => !dead && setOwned(!!(r && r.data && r.data.length))).catch(() => !dead && setOwned(false));
		api("catalog", "/v1/favorites/users/" + user.id + "/assets/" + assetId + "/favorite").then(r => !dead && setFav(!!r)).catch(() => !dead && setFav(false));
		api("avatar", "/v1/users/" + user.id + "/currently-wearing")
			.then(r => !dead && setWorn((r.assetIds || []).indexOf(assetId) !== -1)).catch(() => {});
		return () => { dead = true; };
	}, [api, user && user.id, assetId]);

	useEffect(() => {
		if (!user || !owned) return;
		let dead = false;
		api("inventory", "/v1/collections/items/Asset/" + assetId)
			.then(r => !dead && setInProfile(!!(r && r.isInCollection))).catch(() => {});
		return () => { dead = true; };
	}, [api, user && user.id, assetId, owned]);

	const limitedItem = !!(data && data.item && (data.item.itemRestrictions.indexOf("Limited") !== -1 || data.item.itemRestrictions.indexOf("LimitedUnique") !== -1));

	const loadResale = useCallback(() => {
		setResaleFailed(false);
		api("economy", "/v1/assets/" + assetId + "/resale-data").then(setResale).catch(() => setResaleFailed(true));
	}, [api, assetId]);

	const loadResellers = useCallback(async (cursor) => {
		setResLoading(true);
		const r = await api("economy", "/v1/assets/" + assetId + "/resellers?limit=10" + (cursor ? "&cursor=" + cursor : "")).catch(() => null);
		setResLoading(false);
		if (!r) return;
		setResRows(rows => {
			const seen = {};
			const out = (cursor ? rows : []).slice();
			out.forEach(x => { seen[x.userAssetId] = x; });
			r.data.forEach(x => { if (seen[x.userAssetId]) Object.assign(seen[x.userAssetId], x); else out.push(x); });
			return out;
		});
		setResCursor(r.nextPageCursor);
	}, [api, assetId]);

	useEffect(() => {
		if (!limitedItem) return;
		setResale(null);
		loadResale();
		loadResellers(null);
	}, [limitedItem, assetId, resaleVer]);

	useEffect(() => {
		if (!limitedItem || !user || !owned) { setCopies(null); return; }
		api("economy", "/v1/assets/" + assetId + "/users/" + user.id + "/resellable-copies").then(setCopies).catch(() => setCopies(null));
	}, [limitedItem, user && user.id, owned, assetId, resaleVer]);

	if (missing) {
		return (
			<div className="item-page clearfix">
				<div className="section-content-off">{T("Rophix.Catalog:Label.ThisItemIsNotAvailable")}</div>
			</div>
		);
	}

	const item = data && data.item;
	const forSale = item && item.price != null;
	const price = forSale ? item.price : 0;
	const typeId = item ? item.assetType : 0;
	const balance = user ? user.robux || 0 : 0;

	const creatorSelling = forSale && (item.unitsAvailableForConsumption == null || item.unitsAvailableForConsumption > 0);
	const resaleMode = limitedItem && !creatorSelling;
	const best = resRows.filter(r => !user || r.seller.id !== user.id).sort((a, b) => a.price - b.price || a.userAssetId - b.userAssetId)[0] || null;

	function openBuy(resaleRow) {
		if (!user) { window.location.href = "/login?returnUrl=" + encodeURIComponent(window.location.pathname); return; }
		const row = resaleRow && resaleRow.userAssetId ? resaleRow : null;
		const cost = row ? row.price : price;
		if (cost > balance) { setModal({ kind: "funds", resale: row }); return; }
		setModal({ kind: "confirm", resale: row });
	}

	async function buy() {
		setBusy(true);
		try {
			const row = modal && modal.resale;
			const r = await api("economy", "/v1/purchases/products/" + item.productId, "POST", row
				? { expectedCurrency: 1, expectedPrice: row.price, expectedSellerId: row.seller.id, userAssetId: row.userAssetId }
				: { expectedCurrency: 1, expectedPrice: price, expectedSellerId: item.creatorTargetId });
			if (r && r.purchased) {
				setOwned(true);
				setModal({ kind: "done", resale: row });
				refresh();
				if (row) setResaleVer(v => v + 1);
			} else if (r && r.reason === "InsufficientFunds") {
				setModal({ kind: "funds" });
			} else if (r && (r.reason === "PriceChanged" || r.reason === "NotForSale" || r.reason === "SellerChanged") && row) {
				setModal({ kind: "error", text: r.errorMsg });
				setResaleVer(v => v + 1);
			} else if (r && r.reason === "AlreadyOwned") {
				setOwned(true);
				setModal(null);
			} else {
				setModal({ kind: "error", text: (r && r.errorMsg) || T("Feature.Item:Label.ErrorOccurred") });
			}
		} catch (e) {
			setModal({ kind: "error", text: T("Feature.Item:Label.ErrorOccurred") });
		} finally { setBusy(false); }
	}

	async function toggleWear() {
		setBusy(true);
		try {
			await api("avatar", "/v1/avatar/assets/" + assetId + (worn ? "/remove" : "/wear"), "POST");
			flash("success", worn ? T("Feature.Item:Response.RemovedFromYourAvater") : T("Feature.Item:Response.AddedToYourAvater"));
			setWorn(!worn);
		} catch (e) {
			flash("warning", T("Feature.Item:Label.ErrorOccurred"));
		} finally { setBusy(false); }
	}

	async function toggleProfile() {
		setMenuOpen(false);
		try {
			await api("inventory", "/v1/collections/items/Asset/" + assetId, inProfile ? "DELETE" : "POST");
			flash("success", inProfile ? T("Feature.Item:Response.RemovedFromProfile") : T("Feature.Item:Response.AddedToProfile"));
			setInProfile(!inProfile);
		} catch (e) {
			flash("warning", inProfile ? T("Feature.Item:Response.FailedToRemoveFromProfile") : T("Feature.Item:Response.FailedToAddToProfile"));
		}
	}

	async function deleteItem() {
		setBusy(true);
		try {
			if (worn) await api("avatar", "/v1/avatar/assets/" + assetId + "/remove", "POST").catch(() => {});
			await api("inventory", "/v2/inventory/asset/" + assetId, "DELETE");
			setModal(null);
			setOwned(false);
			setWorn(false);
			setInProfile(false);
			flash("success", T("Feature.Item:Response.RemovedFromInventory"));
		} catch (e) {
			setModal(null);
			flash("warning", T("Feature.Item:Response.FailedToDeleteFromInventory"));
		} finally { setBusy(false); }
	}

	async function setSale(userAssetId, salePrice, sell) {
		setBusy(true);
		try {
			await api("economy", "/v1/assets/" + assetId + "/resellable-copies/" + userAssetId, "PATCH", { price: sell ? salePrice : null });
			setModal(null);
			flash("success", sell ? T("Feature.Catalog:Response.PlacedOnSaleSuccess") : T("Feature.Catalog:Response.TakenOffSaleSuccess"));
			setResaleVer(v => v + 1);
		} catch (e) {
			flash("warning", sell ? T("Feature.Catalog:Response.PlacedOnSaleFailure") : T("Feature.Catalog:Response.TakenOffSaleFailure"));
		} finally { setBusy(false); }
	}

	async function removeListing(row) {
		setRemoving(m => ({ ...m, [row.userAssetId]: true }));
		try {
			await api("economy", "/v1/assets/" + assetId + "/resellable-copies/" + row.userAssetId, "PATCH", { price: null });
			setResRows(rows => rows.filter(x => x.userAssetId !== row.userAssetId));
			setResaleVer(v => v + 1);
		} catch (e) {
			flash("warning", T("Feature.Catalog:Response.TakenOffSaleFailure"));
		}
		setRemoving(m => { const n = { ...m }; delete n[row.userAssetId]; return n; });
	}

	function toggleAudio() {
		if (!audioRef.current) {
			audioRef.current = new Audio(apiUrl("assetdelivery", "/v1/asset/?id=" + assetId));
			audioRef.current.onended = () => setPlaying(false);
		}
		if (playing) { audioRef.current.pause(); setPlaying(false); }
		else { audioRef.current.play().then(() => setPlaying(true)).catch(() => setPlaying(false)); }
	}

	async function toggleFav() {
		if (!user) { window.location.href = "/login"; return; }
		const path = "/v1/favorites/users/" + user.id + "/assets/" + assetId + "/favorite";
		try {
			await api("catalog", path, fav ? "DELETE" : "POST");
			setFavCount(c => c + (fav ? -1 : 1));
			setFav(!fav);
		} catch (e) { flash("warning", T("Feature.Item:Label.ErrorOccurred")); }
	}

	const verb = price === 0 ? T("Feature.Item:Action.Get") : T("Feature.Catalog:Action.Buy");
	const can3d = gl && THREE_DEE.indexOf(typeId) !== -1;
	const is3d = (can3d || (tryOn && gl)) && pref;
	const typeName = item ? (TYPE_LABEL[typeId] || "Asset").split(" | ").pop() : "";
	const animated = gl && (typeId === 61 || (typeId >= 48 && typeId <= 55));

	return (
		<div className="item-page clearfix">
			<div id="Leaderboard-Abp" className="abp leaderboard-abp">
				<Ad slot={1} title="Roblox Item Top 728x90" name="Roblox_Item_Top_728x90" adSlot="Roblox_Item_Top_728x90" />
			</div>
			{/* 2021: item-container floats left at 970, skyscraper is its sibling floating beside it */}
			<div id="item-container" className="page-content" data-item-id={assetId} data-item-type="Asset">
				<div className="system-feedback">
					<div className="alert-system-feedback">
						<div className={"alert alert-success" + (alert && alert.type === "success" ? " on" : "")}>{alert && alert.type === "success" ? alert.text : T("Feature.Item:Label.PurchaseCompleted")}</div>
					</div>
					<div className="alert-system-feedback">
						<div className={"alert alert-warning" + (alert && alert.type === "warning" ? " on" : "")}>{alert && alert.type === "warning" ? alert.text : T("Feature.Item:Label.ErrorOccurred")}</div>
					</div>
				</div>

				{!item ? (
					<div className="remove-panel section-content top-section"><span className="spinner spinner-default" /></div>
				) : (
					<div className="remove-panel section-content top-section">
						<div id="item-context-menu" className="item-context-menu" ref={menuRef}>
							<a className="rbx-menu-item" onClick={() => setMenuOpen(!menuOpen)} aria-label={T("CreatorDashboard.Controls:Action.More")}><span className="icon-more" /></a>
							{menuOpen && (
								<div className="popover bottom fade in" role="tooltip" style={{ display: "block", top: 32, right: -9, left: "auto" }}>
									<div className="arrow" style={{ left: "auto", right: 16 }} />
									<div className="popover-content">
										<ul className="dropdown-menu" role="menu">
											{owned && (
												<li><a onClick={toggleProfile}>{inProfile ? T("Feature.Item:Action.RemoveFromProfile") : T("Feature.Item:Action.AddToProfile")}</a></li>
											)}
											{owned && item.itemRestrictions.indexOf("Limited") === -1 && item.itemRestrictions.indexOf("LimitedUnique") === -1 && (
												<li><a onClick={() => { setMenuOpen(false); setModal({ kind: "delete" }); }}>{T("Feature.Item:Action.Delete")}</a></li>
											)}
											{copies && copies.resellable && copies.data.some(c => c.price == null) && (
												<li><a id="sell" onClick={() => { setMenuOpen(false); const c = copies.data.find(x => x.price == null); setModal({ kind: "sell", userAssetId: c.userAssetId, price: "" }); }}>{T("Feature.Item:Action.Sell")}</a></li>
											)}
											{copies && copies.data.some(c => c.price != null) && (
												<li><a id="take-off-sale" onClick={() => { setMenuOpen(false); setModal({ kind: "takeoff", userAssetId: copies.data.find(x => x.price != null).userAssetId }); }}>{T("Feature.Item:Action.TakeOffSale")}</a></li>
											)}
											<li><a href={"/abusereport/asset?id=" + assetId}>{T("Feature.Item:Action.ReportItem")}</a></li>
											{user && user.id === item.creatorTargetId && item.creatorType !== "Group" && (
												<li><a href={(CLOTHING.indexOf(typeId) !== -1 ? "/catalog/configure?id=" : "/library/configure?id=") + assetId}>{T("Feature.Item:Action.Configure")}</a></li>
											)}
											{user && user.id === item.creatorTargetId && item.creatorType !== "Group" && (
												<li><a href={"/user-ads/create?targetId=" + assetId + "&targetType=Asset"}>{T("Feature.Item:Action.Advertise")}</a></li>
											)}
										</ul>
									</div>
								</div>
							)}
						</div>
						<div className="border-bottom item-name-container menu-shown">
							<h2>{item.name}</h2>
							<div>
								<span className="text-label">{T("Feature.GameDetails:Label.By")} <a href={"/users/" + item.creatorTargetId + "/profile"} className="text-name">{item.creatorName}</a></span>
							</div>
						</div>

						<div className="item-thumbnail-container">
							<div id="use-dynamic-thumbnail-lighting" className="hidden" />
							<div id="AssetThumbnail" className={"asset-thumb-container thumbnail-holder thumbnail-Medium " + (animated ? "three-dee-animated" : "three-dee-static") + (typeId === 3 ? " audio-thumb" : "")}>
								<div id="current-animation-name" />
								{animated && playing3d
									? <Thumb3d kind="animated" id={assetId} extra={tryOn && user ? 1 : 0} className="thumbnail-span" onFail={() => setPlaying3d(false)} />
									: tryOn && is3d
									? <Thumb3d kind="tryon" id={user.id} extra={assetId} className="thumbnail-span" />
									: tryOn
									? (
										<span className="thumbnail-span">
											<Thumb kind="tryon" id={user.id} extra={assetId} size="420x420" alt={item.name} />
										</span>
									)
									: is3d
									? <Thumb3d kind="asset" id={assetId} className="thumbnail-span" />
									: (
										<span className="thumbnail-span">
											<Thumb kind="asset" id={assetId} size="420x420" alt={item.name} />
										</span>
									)}
								{owned && <div className="equipped-marker" />}
								<div className="thumbnail-buttons">
									{/* 2021 ThumbnailView: Try On swaps in your avatar wearing it, Take Off goes back */}
									{user && WEARABLE.has(typeId) && (
										<span className={"try-it-on thumb-interactive-btn btn-control-md" + (tryOn ? " selected" : "")} onClick={() => { setTryOn(!tryOn); if (animated && !tryOn) setPlaying3d(true); }}>
											{tryOn ? T("Feature.Item:Action.TakeOff") : T("Feature.Item:Action.TryOn")}
										</span>
									)}
									{animated && (
										<button className="border enable-three-dee three-dee-animated-icon thumb-interactive-btn btn-control-md" onClick={() => setPlaying3d(!playing3d)}>
											<span className={playing3d ? "icon-bigstop-fill" : "icon-bigplay-fill"} />
										</button>
									)}
									{!animated && (can3d || (tryOn && gl)) && (
										<span className="enable-three-dee three-dee-static-icon thumb-interactive-btn btn-control-md" onClick={() => setPref(!is3d)}>
											{is3d ? "2D" : "3D"}
										</span>
									)}
								</div>
								{typeId === 3 && (
									<div className="MediaPlayerControls">
										<div className={"MediaPlayerIcon " + (playing ? "icon-pause" : "icon-play")} onClick={toggleAudio} />
									</div>
								)}
								{/* 2021: limited tag sits bottom left in asset-restriction-icon, status corner stays empty */}
								{(item.itemRestrictions.indexOf("LimitedUnique") !== -1 || item.itemRestrictions.indexOf("Limited") !== -1) && (
									<div className="asset-restriction-icon">
										<span className={"icon-label " + (item.itemRestrictions.indexOf("LimitedUnique") !== -1 ? "icon-limited-unique-label" : "icon-limited-label")} />
									</div>
								)}
								<div className="asset-status-icon" />
							</div>
						</div>

						<div id="item-details" className="item-details">
								{resaleMode ? (
									<div className="clearfix price-container">
										<div className="price-container-text">
											{best ? (
												<>
													<div className="text-label field-label price-label">{T("Feature.Item:Label.BestPrice")}</div>
													<div className="price-info"><Robux amount={best.price} large /></div>
												</>
											) : (
												<div className="item-first-line">{T("Rophix.Catalog:Label.NoOneIsCurrentlySellingThis")}</div>
											)}
										</div>
										<div className="action-button">
											<button type="button" className="btn-fixed-width-lg btn-growth-lg PurchaseButton" disabled={!best || busy} onClick={() => openBuy(best)}>{T("Feature.Item:Action.Buy")}</button>
										</div>
										<div className="font-caption-body item-note has-price-label">
											{T("Rophix.Catalog:Label.SeeMore")} <a id="resellersLink" className="text-link" onClick={() => {
												setResaleTab("resellers");
												const el = document.getElementById("resellers") || document.getElementById("item-resale-pane");
												if (el) window.scrollTo({ top: el.getBoundingClientRect().top + window.pageYOffset - 100, behavior: "smooth" });
											}}>{T("Feature.Catalog:Heading.Resellers")}</a>
										</div>
									</div>
								) : (
							<div className="clearfix price-container">
								<div className="price-container-text">
									{owned ? (
										<div className="item-first-line">{T("Feature.Item:Label.ItemAvailable")}</div>
									) : forSale && price === 0 && !user ? null : forSale ? ( // 2021: free items show no price logged out, "Price Free" logged in
										<div>
											<div className="text-label field-label price-label">{T("Feature.Item:Label.Price")}</div>
											<div className="price-info">
												{price === 0 ? <div className="icon-text-wrapper clearfix icon-robux-price-container"><span className="text-robux-lg">{T("Feature.Item:Label.Free")}</span></div> : <Robux amount={price} large />}
											</div>
										</div>
									) : (
										<div className="item-first-line">{T("Feature.Item:Label.ItemNotForSale")}</div>
									)}
									{item.unitsAvailableForConsumption != null && !owned && (
										<div className="text-label">{T("Rophix.Catalog:Label.CountRemaining", { count: item.unitsAvailableForConsumption })}</div>
									)}
								</div>
								<div className="action-button">
									{owned ? (
										WEARABLE.has(typeId) && user ? (
											<button type="button" className="btn-fixed-width-lg btn-control-lg" disabled={busy} onClick={toggleWear}>
												{worn ? T("Feature.Item:Action.TakeOff") : T("Feature.Item:Action.Wear")}
											</button>
										) : (
											<button type="button" className="btn-fixed-width-lg btn-control-lg" disabled>{T("Feature.Item:Label.ItemOwned")}</button>
										)
									) : (
										<button type="button" className="btn-fixed-width-lg btn-growth-lg PurchaseButton" disabled={!forSale || busy} onClick={openBuy}>
											{verb}
										</button>
									)}
								</div>
							</div>
								)}

							<div className="clearfix item-mobile-description item-field-container">
								<p className="description-content font-body text">{item.description}</p>
							</div>
							<div className="clearfix item-type-field-container">
								<div className="font-header-1 text-subheader text-label text-overflow field-label">{T("Feature.Item:Label.Type")}</div>
								<span id="type-content" className="font-body text">{assetTypeLabel(TYPE_LABEL[typeId] || "Asset")}</span>
							</div>
							<div className="clearfix item-field-container">
								<div className="font-header-1 text-subheader text-label text-overflow field-label">{T("Feature.Item:Label.Genres")}</div>
								<div className="field-content">
									{item.genres.map(g => <a key={g} className="text-name item-genre" href="/catalog"> {g} </a>)}
								</div>
							</div>
							{LIBRARY_CATEGORY[typeId] && data.updated && (
								<div className="clearfix item-field-container">
									<div className="font-header-1 text-subheader text-label text-overflow field-label">{T("Feature.Item:Label.Updated")}</div>
									<span className="field-content font-body text">{longDate(data.updated)}</span>
								</div>
							)}
							<div className="clearfix toggle-target item-field-container">
								<div className="font-header-1 text-subheader text-label text-overflow field-label">{T("Feature.Item:Label.Description")}</div>
								<p id="item-details-description" className="field-content font-body text description-content">
									{item.description || T("Feature.ItemModel:Label.NoDescriptionAvailable")}
								</p>
							</div>
						</div>

						<ul className="item-social-container clearfix include-favorite">
							<li className="favorite-button-container">
								<div className="tooltip-container" title={fav ? T("Feature.Favorites:ActionRemoveFromFavorites") : T("Feature.Favorites:ActionAddToFavorites")}>
									<a id="toggle-favorite" onClick={toggleFav}>
										<span title={favCount.toLocaleString()} className="text-favorite favoriteCount">{shortCount(favCount)}</span>
										<div id="favorite-icon" className={"icon-favorite" + (fav ? " favorited" : "")} />
									</a>
								</div>
							</li>
						</ul>
					</div>
				)}

				{item && limitedItem && (
					<div id="item-resale-pane">
						<ResalePane
							data={resale}
							failed={resaleFailed}
							reload={loadResale}
							loggedIn={!!user}
							me={user && user.id}
							tab={resaleTab}
							setTab={setResaleTab}
							resellers={{ rows: resRows, canLoadMore: !!resCursor, loadMore: () => loadResellers(resCursor), loading: resLoading }}
							onBuy={openBuy}
							onRemove={removeListing}
							removing={removing}
						/>
					</div>
				)}

				{recs.length > 0 && (
					<div id="recommendations-container">
						<div className="container-list layer recommendations-container">
							<div className="container-header recommendations-header">
								<h3><span>{T("Feature.Chat:Label.RecommendedGames")}</span></h3>
							</div>
							<div className="recommended-items-slider">
								<ul className="hlist item-cards recommended-items">
									{recs.map(r => (
										<li key={r.id} className={"list-item item-card recommended-item" + (typeId === 3 ? " audio-card" : "")}>
											<div className="item-card-container recommended-item-link">
												<a href={(r.library ? "/library/" : "/catalog/") + r.id + "/" + slug(r.name)} className="item-card-link">
													{/* real thumbnail-2d element, global css floats and sizes it like 2021 */}
													<thumbnail-2d class="item-card-thumb-container">
														<span className="thumbnail-2d-container" thumbnail-type="Asset" thumbnail-target-id={r.id}>
															<Thumb kind="asset" id={r.id} size="420x420" alt={r.name} />
														</span>
													</thumbnail-2d>
													<div className="item-card-name recommended-name" title={r.name}><span>{r.name}</span></div>
												</a>
												<div className="text-overflow item-card-creator recommended-creator">
													<span>{T("Feature.GameDetails:Label.By")} <a className="creator-name text-link" href={"/users/" + r.creatorTargetId + "/profile"}>{r.creatorName}</a></span>
												</div>
												<div className="text-overflow item-card-price">
													{(r.lowestPrice || r.price) ? <><span className="icon-robux-16x16" />{" "}<span className="text-robux-tile">{(r.lowestPrice || r.price).toLocaleString()}</span></>
														: <h4 className="text text-label">{priceStatusText(r.priceStatus || "Free")}</h4>}
												</div>
											</div>
										</li>
									))}
								</ul>
							</div>
						</div>
					</div>
				)}
			</div>

			<div id="Skyscraper-Abp-Right" className="abp abp-container right-abp">
				<Ad slot={2} title="Roblox Item Right 160x600" name="Roblox_Item_Right_160x600" adSlot="Roblox_Item_Right_160x600" />
			</div>

			{modal && modal.kind === "confirm" && (() => {
				const cost = modal.resale ? modal.resale.price : price;
				const seller = modal.resale ? modal.resale.seller.name : item.creatorName;
				return (
					<Modal
						title={cost === 0 ? T("Purchasing.PurchaseDialog:Heading.GetItem") : T("Purchasing.PurchaseDialog:Heading.BuyItem")}
						className="modal-window"
						onClose={() => setModal(null)}
						footer={(
							<>
								<div className="modal-buttons">
									<button type="button" className="btn-primary-md modal-button" disabled={busy} onClick={buy}>{cost === 0 ? T("Purchasing.PurchaseDialog:Action.GetNow") : T("Purchasing.PurchaseDialog:Action.BuyNow")}</button>
									<button type="button" className="btn-control-md modal-button" onClick={() => setModal(null)}>{T("Feature.Item:Action.Cancel")}</button>
								</div>
								<div className="text-footer">
									{T("Feature.Groups:Message.TransactionBalance")} <PriceLabel price={balance - cost} color="gray" />
								</div>
							</>
						)}
					>
						<div className="modal-message">
							{T("Purchasing.PurchaseDialog:Message.PromptBuy", { assetType: typeName, assetName: <AssetName name={item.name} />, seller: seller, robux: <PriceLabel price={cost} /> })}
						</div>
						<div className="img-container modal-image-container">
							<Thumb kind="asset" id={assetId} size="420x420" alt="" className="modal-thumb" />
						</div>
					</Modal>
				);
			})()}
			{modal && modal.kind === "funds" && (
				<Modal
					title={T("Purchasing.PurchaseDialog:Heading.InsufficientFunds")}
					className="modal-window"
					onClose={() => setModal(null)}
					footer={(
						<div className="modal-buttons">
							<a className="btn-primary-md modal-button" href="/upgrades/robux">{T("Purchasing.PurchaseDialog:Action.BuyRobux")}</a>
							<button type="button" className="btn-control-md modal-button" onClick={() => setModal(null)}>{T("Feature.Item:Action.Cancel")}</button>
						</div>
					)}
				>
					<div className="modal-message">{T("Purchasing.PurchaseDialog:Message.InsufficientFunds", { robux: <PriceLabel price={Math.max(0, (modal.resale ? modal.resale.price : price) - balance)} /> })}</div>
					<div className="img-container modal-image-container"><span className="money-stack-icon" /></div>
				</Modal>
			)}
			{modal && modal.kind === "done" && (() => {
				const cost = modal.resale ? modal.resale.price : price;
				const seller = modal.resale ? modal.resale.seller.name : item.creatorName;
				return (
					<Modal
						title={T("Purchasing.PurchaseDialog:Heading.PurchaseComplete")}
						className="modal-window"
						onClose={() => setModal(null)}
						footer={(
							<div className="modal-buttons">
								{WEARABLE.has(typeId) && <a className="btn-primary-md modal-button" href="/my/avatar">{T("Purchasing.PurchaseDialog:Action.Customize")}</a>}
								<button type="button" className="btn-control-md modal-button" onClick={() => setModal(null)}>{T("Purchasing.PurchaseDialog:Action.Continue")}</button>
							</div>
						)}
					>
						<div className="modal-message">
							{T(cost === 0 ? "Purchasing.PurchaseDialog:Message.SuccessfullyAcquired" : "Purchasing.PurchaseDialog:Message.SuccessfullyBought", { assetType: typeName, assetName: <AssetName name={item.name} />, seller: seller, robux: <PriceLabel price={cost} /> })}
						</div>
						<div className="img-container modal-image-container">
							<Thumb kind="asset" id={assetId} size="420x420" alt="" className="modal-thumb" />
						</div>
					</Modal>
				);
			})()}

			{modal && modal.kind === "sell" && (() => {
				const forSaleCopies = copies ? copies.data.filter(c => c.price == null) : [];
				const n = parseInt(modal.price, 10);
				const ok = n > 0;
				const fee = ok ? Math.max(1, Math.ceil(n * 0.3)) : 0;
				return (
					<Modal
						title={T("Feature.Catalog:Heading.SellItem")}
						onClose={() => setModal(null)}
						contentId="sell-modal-content"
						footer={(
							<div>
								<button type="button" className="btn-primary-md" disabled={busy || !ok} onClick={() => setSale(modal.userAssetId, n, true)}>{T("Feature.Item:Action.SellNow")}</button>{" "}
								<button type="button" className="btn-control-md" onClick={() => setModal(null)}>{T("Feature.Item:Action.Cancel")}</button>
							</div>
						)}
					>
						<div style={{ textAlign: "left" }}>
							{item.itemRestrictions.indexOf("LimitedUnique") !== -1 && forSaleCopies.length > 1 && (
								<div className="form-group">
									<label className="text-label">{T("Rophix.Catalog:Label.Serial")}</label>
									<select className="input-field form-control serial-dropdown" value={modal.userAssetId} onChange={e => setModal({ ...modal, userAssetId: Number(e.target.value) })}>
										{forSaleCopies.map(c => <option key={c.userAssetId} value={c.userAssetId}>{c.serialNumber}</option>)}
									</select>
								</div>
							)}
							<div className="form-group">
								<label className="text-label">{T("Feature.Item:Label.Price")}</label>
								<input className="input-field form-control" type="number" min="1" value={modal.price} placeholder={T("Feature.Item:Label.Price")} autoFocus onChange={e => setModal({ ...modal, price: e.target.value })} />
							</div>
							{/* inline robux, the price row component is a clearfix block */}
							<p className="text-label">{T("Rophix.Catalog:Label.Fee30")} {ok ? <><span className="icon-robux-16x16" /> {fee.toLocaleString()}</> : "-"}</p>
							<p className="text-label">{T("Rophix.Catalog:Label.YouGet")} {ok ? <><span className="icon-robux-16x16" /> <span className="text-robux">{(n - fee).toLocaleString()}</span></> : "-"}</p>
						</div>
					</Modal>
				);
			})()}

			{modal && modal.kind === "takeoff" && (() => {
				const listed = copies ? copies.data.filter(c => c.price != null) : [];
				return (
					<Modal
						title={T("Feature.Item:Action.TakeOffSale")}
						onClose={() => setModal(null)}
						contentId="take-off-sale-modal-content"
						footer={(
							<div>
								<button type="button" className="btn-primary-md" disabled={busy} onClick={() => setSale(modal.userAssetId, 0, false)}>{T("Feature.Item:Action.TakeOffSale")}</button>{" "}
								<button type="button" className="btn-control-md" onClick={() => setModal(null)}>{T("Feature.Item:Action.Cancel")}</button>
							</div>
						)}
					>
						<p>{T("Feature.Item:Label.TakeOffSaleConfirm")}</p>
						{item.itemRestrictions.indexOf("LimitedUnique") !== -1 && listed.length > 1 && (
							<select className="input-field form-control serial-dropdown" value={modal.userAssetId} onChange={e => setModal({ ...modal, userAssetId: Number(e.target.value) })}>
								{listed.map(c => <option key={c.userAssetId} value={c.userAssetId}>{T("Rophix.Catalog:Label.SerialForPrice", { serial: c.serialNumber, price: c.price })}</option>)}
							</select>
						)}
					</Modal>
				);
			})()}

			{modal && modal.kind === "delete" && (
				<Modal
					title={T("Feature.Item:Label.DeleteItem")}
					onClose={() => setModal(null)}
					footer={(
						<>
							<button className="btn-alert-md" disabled={busy} onClick={deleteItem}>{T("CommonUI.Controls:Action.Delete")}</button>{" "}
							<button className="btn-control-md" onClick={() => setModal(null)}>{T("Feature.Item:Action.Cancel")}</button>
						</>
					)}
				>
					<p>{T("Feature.Item:Label.DeleteFromInventoryConfirm")}</p>
				</Modal>
			)}

			{modal && modal.kind === "error" && (
				<Modal title={T("Feature.Chat:Message.Error")} onClose={() => setModal(null)} footer={<button type="button" className="btn-control-md" onClick={() => setModal(null)}>{T("Feature.Item:Action.Ok")}</button>}>
					<div className="modal-message">{modal.text}</div>
				</Modal>
			)}
		</div>
	);
}
