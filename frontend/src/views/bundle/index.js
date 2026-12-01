import React, { useCallback, useEffect, useRef, useState } from "react";
import { useParams } from "react-router-dom";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import Thumb3d, { webglOk, use3dPref } from "../../components/common/thumb/three";
import Modal from "../../components/common/modal";
import Ad from "../../components/common/ad";
import { slug } from "../catalog/constants";
import "../../styles/common/recommendations.css";
import "../../styles/pages/catalog/item.css";

import { T } from "../../i18n";
import { assetTypeLabel } from "../../i18n/assetTypes";
const ANIMS = [
	{ type: 53, icon: "run" }, { type: 55, icon: "walk" }, { type: 50, icon: "fall" }, { type: 52, icon: "jump" },
	{ type: 51, icon: "idle" }, { type: 54, icon: "swim" }, { type: 48, icon: "climb" }
];
const TYPE_LABEL = {
	48: "Animation | Climb", 50: "Animation | Fall", 51: "Animation | Idle", 52: "Animation | Jump",
	53: "Animation | Run", 54: "Animation | Swim", 55: "Animation | Walk", 17: "Body Part | Head", 18: "Body Part | Face",
	8: "Accessory | Hat", 41: "Accessory | Hair", 42: "Accessory | Face", 43: "Accessory | Neck", 44: "Accessory | Shoulder",
	45: "Accessory | Front", 46: "Accessory | Back", 47: "Accessory | Waist", 11: "Clothing | Shirt", 12: "Clothing | Pants", 2: "Clothing | T-Shirt",
	27: "Body Part | Torso", 28: "Body Part | Right Arm", 29: "Body Part | Left Arm", 30: "Body Part | Left Leg", 31: "Body Part | Right Leg"
};
const LOOPS = 3, MAX_MS = 10000, TICK = 200;

function shortCount(n) {
	if (n >= 1000000) return Math.floor(n / 1000000) + "M+";
	if (n >= 1000) return Math.floor(n / 1000) + "K+";
	return String(n);
}

function PriceLabel({ price, color }) {
	if (price === 0) return <span className="text-robux text-free">{T("Feature.Item:Label.Free")}</span>;
	return <><span className={"icon-robux" + (color ? "-" + color : "") + "-16x16"} />{" "}<span className="text-robux">{price.toLocaleString()}</span></>;
}

export default function Bundle() {
	const { id } = useParams();
	const bundleId = Number(id);
	const { user, refresh } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const [b, setB] = useState(null);
	const [missing, setMissing] = useState(false);
	const [owned, setOwned] = useState(false);
	const [fav, setFav] = useState(false);
	const [favCount, setFavCount] = useState(0);
	const [recs, setRecs] = useState([]);
	const [modal, setModal] = useState(null);
	const [busy, setBusy] = useState(false);
	const [alert, setAlert] = useState(null);
	const [gl] = useState(webglOk);
	const [index, setIndex] = useState(0);
	const [playing, setPlaying] = useState(true);
	const [pref, setPref] = use3dPref();
	const view = useRef(null);

	const api = useCallback((service, path, method, body) => apiCall(apiUrl(service, path), {
		method: method || "GET",
		body: body === undefined ? undefined : JSON.stringify(body)
	}), [apiUrl]);

	const flash = useCallback((type, text) => {
		setAlert({ type, text });
		setTimeout(() => setAlert(a => (a && a.text === text ? null : a)), 3000);
	}, []);

	const load = useCallback(() => api("catalog", "/v1/bundles/" + bundleId + "/details").then(r => {
		setB(r);
		document.title = r.name + " - ROPHIX";
		const assets = r.items.filter(i => i.type === "Asset");
		setOwned(assets.length > 0 && assets.every(i => i.owned));
	}), [api, bundleId]);

	useEffect(() => {
		setB(null);
		setMissing(false);
		load().catch(() => setMissing(true));
		api("catalog", "/v1/favorites/bundles/" + bundleId + "/count").then(r => setFavCount(typeof r === "number" ? r : (r && r.count) || 0)).catch(() => {});
		api("catalog", "/v1/bundles/" + bundleId + "/recommendations?numItems=7").then(r => setRecs(r.data || [])).catch(() => setRecs([]));
	}, [api, bundleId, user && user.id]);

	useEffect(() => {
		if (!user) return;
		api("catalog", "/v1/favorites/users/" + user.id + "/bundles/" + bundleId + "/favorite").then(r => setFav(!!r)).catch(() => setFav(false));
	}, [api, user && user.id, bundleId]);

	useEffect(() => {
		const main = document.getElementById("container-main");
		if (!main) return;
		main.classList.add("item-mode");
		return () => main.classList.remove("item-mode");
	}, []);

	const anims = b ? ANIMS.map(a => ({ ...a, item: b.items.find(i => i.type === "Asset" && i.assetType === a.type) })).filter(a => a.item) : [];
	const animated = !!b && b.bundleType === "AnimationPack" && gl && anims.length > 0;
	const current = anims[index % Math.max(1, anims.length)];

	const animIds = anims.map(a => a.item.id).join(",");
	useEffect(() => {
		if (!animated) return;
		animIds.split(",").forEach(aid => fetch(apiUrl("thumbnails", "/asset-thumbnail-animated/json?assetId=" + aid), { credentials: "include" }).catch(() => {}));
	}, [animated, animIds]);

	useEffect(() => {
		if (!animated || !playing || anims.length < 2) return;
		let ms = 0;
		const t = setInterval(() => {
			const v = view.current;
			if (!v) return;
			ms += TICK;
			if (ms > MAX_MS || (v && v.loops && v.loops() >= LOOPS)) {
				view.current = null;
				ms = 0;
				setIndex(i => (i + 1) % anims.length);
			}
		}, TICK);
		return () => clearInterval(t);
	}, [animated, playing, anims.length, index]);

	if (missing) {
		return <div className="item-page clearfix"><div className="section-content-off">{T("Rophix.Catalog:Label.ThisItemIsNotAvailable")}</div></div>;
	}

	const product = b && b.product;
	const forSale = !!(product && product.isForSale);
	const price = forSale ? product.priceInRobux || 0 : 0;
	const balance = user ? user.robux || 0 : 0;

	function openBuy() {
		if (!user) { window.location.href = "/login?returnUrl=" + encodeURIComponent(window.location.pathname); return; }
		setModal(price > balance ? { kind: "funds" } : { kind: "confirm" });
	}

	async function buy() {
		setBusy(true);
		try {
			await api("catalog", "/v1/bundles/" + bundleId + "/unpack", "POST");
			setModal({ kind: "done" });
			setOwned(true);
			refresh();
			load().catch(() => {});
		} catch (e) {
			setModal(e && /funds/i.test(e.message || "") ? { kind: "funds" } : { kind: "error", text: T("Feature.Item:Label.ErrorOccurred") });
		} finally { setBusy(false); }
	}

	async function toggleFav() {
		if (!user) { window.location.href = "/login"; return; }
		try {
			await api("catalog", "/v1/favorites/users/" + user.id + "/bundles/" + bundleId + "/favorite", fav ? "DELETE" : "POST");
			setFavCount(c => c + (fav ? -1 : 1));
			setFav(!fav);
		} catch (e) { flash("warning", T("Feature.Item:Label.ErrorOccurred")); }
	}

	function pick(i) {
		view.current = null;
		setIndex(i);
		setPlaying(true);
	}

	return (
		<div className="item-page clearfix">
			<div id="Leaderboard-Abp" className="abp leaderboard-abp">
				<Ad slot={1} title="Roblox Item Top 728x90" name="Roblox_Item_Top_728x90" adSlot="Roblox_Item_Top_728x90" />
			</div>
			<div id="item-container" className="page-content" data-item-id={bundleId} data-item-type="Bundle">
				<div className="system-feedback">
					<div className="alert-system-feedback">
						<div className={"alert alert-success" + (alert && alert.type === "success" ? " on" : "")}>{alert && alert.type === "success" ? alert.text : ""}</div>
					</div>
					<div className="alert-system-feedback">
						<div className={"alert alert-warning" + (alert && alert.type === "warning" ? " on" : "")}>{alert && alert.type === "warning" ? alert.text : T("Feature.Item:Label.ErrorOccurred")}</div>
					</div>
				</div>

				{!b ? (
					<div className="remove-panel section-content top-section"><span className="spinner spinner-default" /></div>
				) : (
					<div className="remove-panel section-content top-section">
						<div className="border-bottom item-name-container">
							<h2>{b.name}</h2>
							<div>
								<span className="text-label">{T("Feature.GameDetails:Label.By")} <a href={b.creator.type === "Group" ? "/groups/" + b.creator.id : "/users/" + b.creator.id + "/profile"} className="text-name">{b.creator.name}</a></span>
							</div>
						</div>

						<div className={"item-thumbnail-container" + (animated ? " animation-thumbnail-container" : "")}>
							<div id="use-dynamic-thumbnail-lighting" className="hidden" />
							<div id="AssetThumbnail" className={"asset-thumb-container thumbnail-holder thumbnail-Medium " + (animated ? "three-dee-animated" : "three-dee-static")}>
								{animated && <div id="current-animation-name">{playing ? current.item.name : ""}</div>}
								{animated && playing ? (
									<Thumb3d
										kind="animated"
										id={current.item.id}
										className="thumbnail-span"
										onView={v => { view.current = v; }}
										onFail={() => setPlaying(false)}
									/>
								) : !animated && gl && pref ? (
									<Thumb3d kind="bundle" id={bundleId} extra={bundleId} className="thumbnail-span" />
								) : (
									<span className="thumbnail-span">
										<Thumb kind="bundle" id={bundleId} size="420x420" alt={b.name} />
									</span>
								)}
								{owned && <div className="equipped-marker" />}
								<div className="thumbnail-buttons">
									{!animated && gl && (
										<span className="enable-three-dee three-dee-static-icon thumb-interactive-btn btn-control-md" onClick={() => setPref(!pref)}>
											{pref ? "2D" : "3D"}
										</span>
									)}
									{animated && (
										<button className="border enable-three-dee three-dee-animated-icon thumb-interactive-btn btn-control-md bundle-animation-play" onClick={() => setPlaying(!playing)}>
											<span className={playing ? "icon-pause-fill" : "icon-bigplay-fill"} />
										</button>
									)}
								</div>
								<div className="asset-status-icon" />
							</div>
							{animated && (
								<div className="bundle-animation-btn-container">
									{anims.map((a, i) => (
										<button key={a.type} className={"bundle-animation-btn thumb-interactive-btn btn-control-xs" + (playing && i === index % anims.length ? " selected" : "")}
											title={a.item.name} onClick={() => pick(i)}>
											<div className={"animation-icon icon-animation-" + a.icon} />
										</button>
									))}
								</div>
							)}
						</div>

						<div id="item-details" className="item-details">
							<div className="clearfix price-container">
								<div className="price-container-text">
									{owned ? (
										<div className="item-first-line">{T("Feature.Item:Label.ItemAvailable")}</div>
									) : forSale && price === 0 && !user ? null : forSale ? (
										<div>
											<div className="text-label field-label price-label">{T("Feature.Item:Label.Price")}</div>
											<div className="price-info">
												{price === 0
													? <div className="icon-text-wrapper clearfix icon-robux-price-container"><span className="text-robux-lg">{T("Feature.Item:Label.Free")}</span></div>
													: <div className="icon-text-wrapper clearfix icon-robux-price-container"><span className="icon-robux-16x16" /><span className="text-robux-lg">{price.toLocaleString()}</span></div>}
											</div>
										</div>
									) : (
										<div className="item-first-line">{T("Feature.Item:Label.ItemNotForSale")}</div>
									)}
								</div>
								<div className="action-button">
									{owned ? (
										<a className="btn-fixed-width-lg btn-control-lg" href="/my/avatar">{T("Purchasing.PurchaseDialog:Action.Customize")}</a>
									) : (
										<button type="button" className="btn-fixed-width-lg btn-growth-lg PurchaseButton" disabled={!forSale || busy} onClick={openBuy}>
											{price === 0 ? T("Feature.Item:Action.Get") : T("Feature.Catalog:Action.Buy")}
										</button>
									)}
								</div>
							</div>
							<div className="clearfix item-type-field-container">
								<div className="font-header-1 text-subheader text-label text-overflow field-label">{T("Feature.Item:Label.Type")}</div>
								<span id="type-content" className="font-body text">{T("Feature.Catalog:Label.Bundle")}</span>
							</div>
							<div className="clearfix toggle-target item-field-container">
								<div className="font-header-1 text-subheader text-label text-overflow field-label">{T("Feature.Item:Label.Description")}</div>
								<p id="item-details-description" className="field-content font-body text description-content">{b.description || T("Feature.ItemModel:Label.NoDescriptionAvailable")}</p>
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

				{recs.length > 0 && (
					<div id="recommendations-container">
						<div className="container-list layer recommendations-container">
							<div className="container-header recommendations-header"><h3><span>{T("Feature.Chat:Label.RecommendedGames")}</span></h3></div>
							<div className="recommended-items-slider">
								<ul className="hlist item-cards recommended-items">
									{recs.map(r => (
										<li key={r.id} className="list-item item-card recommended-item">
											<div className="item-card-container recommended-item-link">
												<a href={"/bundles/" + r.id + "/" + slug(r.name)} className="item-card-link">
													<thumbnail-2d class="item-card-thumb-container">
														<span className="thumbnail-2d-container" thumbnail-type="BundleThumbnail" thumbnail-target-id={r.id}>
															<Thumb kind="bundle" id={r.id} size="420x420" alt={r.name} />
														</span>
													</thumbnail-2d>
													<div className="item-card-name recommended-name" title={r.name}><span>{r.name}</span></div>
												</a>
												<div className="text-overflow item-card-creator recommended-creator">
													<span>{T("Feature.GameDetails:Label.By")} <a className="creator-name text-link" href={"/users/" + r.creator.id + "/profile"}>{r.creator.name}</a></span>
												</div>
												<div className="text-overflow item-card-price">
													{r.product && r.product.isForSale && r.product.priceInRobux > 0
														? <><span className="icon-robux-16x16" />{" "}<span className="text-robux-tile">{r.product.priceInRobux.toLocaleString()}</span></>
														: <h4 className="text text-label">{r.product && r.product.isForSale ? T("Feature.Item:Label.Free") : T("Feature.Catalog:Label.OffSale")}</h4>}
												</div>
											</div>
										</li>
									))}
								</ul>
							</div>
						</div>
					</div>
				)}

				{b && (
					<div className="container-list bundle-items">
						<h3>{T("Feature.Item:Heading.IncludedItems")}</h3>
						<ul className="hlist item-cards">
							{b.items.map(i => (
								<li key={i.type + i.id} className="list-item item-card">
									<div className="item-card-container">
										{i.type === "Asset" ? (
											<a href={"/catalog/" + i.id + "/" + slug(i.name)} className="item-card-link">
												<div className="item-card-thumb-container"><Thumb kind="asset" id={i.id} size="420x420" alt={i.name} className="item-card-thumb" /></div>
												<div className="text-overflow item-card-name">{i.name}</div>
											</a>
										) : (
											<div className="item-card-link">
												<div className="item-card-thumb-container"><Thumb kind="bundle" id={bundleId} size="420x420" alt={i.name} className="item-card-thumb" /></div>
												<div className="text-overflow item-card-name">{i.name}</div>
											</div>
										)}
										<div className="text-overflow item-card-creator">
											<span className="xsmall font-caption-body text-label">{assetTypeLabel(i.type === "Asset" ? TYPE_LABEL[i.assetType] || "Asset" : "Costume")}</span>
										</div>
									</div>
								</li>
							))}
						</ul>
					</div>
				)}
			</div>

			<div id="Skyscraper-Abp-Right" className="abp abp-container right-abp">
				<Ad slot={2} title="Roblox Item Right 160x600" name="Roblox_Item_Right_160x600" adSlot="Roblox_Item_Right_160x600" />
			</div>

			{modal && modal.kind === "confirm" && (
				<Modal
					title={price === 0 ? T("Purchasing.PurchaseDialog:Heading.GetItem") : T("Purchasing.PurchaseDialog:Heading.BuyItem")}
					className="modal-window"
					onClose={() => setModal(null)}
					footer={(
						<>
							<div className="modal-buttons">
								<button type="button" className="btn-primary-md modal-button" disabled={busy} onClick={buy}>{price === 0 ? T("Purchasing.PurchaseDialog:Action.GetNow") : T("Purchasing.PurchaseDialog:Action.BuyNow")}</button>
								<button type="button" className="btn-control-md modal-button" onClick={() => setModal(null)}>{T("Feature.Item:Action.Cancel")}</button>
							</div>
							<div className="text-footer">{T("Feature.Groups:Message.TransactionBalance")} <PriceLabel price={balance - price} color="gray" /></div>
						</>
					)}
				>
					<div className="modal-message">
						{T("Purchasing.PurchaseDialog:Message.PromptBuy", { assetType: T("Feature.Catalog:Label.Bundle"), assetName: <span className="font-bold">{b.name}</span>, seller: b.creator.name, robux: <PriceLabel price={price} /> })}
					</div>
					<div className="img-container modal-image-container"><Thumb kind="bundle" id={bundleId} size="420x420" alt="" className="modal-thumb" /></div>
				</Modal>
			)}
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
					<div className="modal-message">{T("Purchasing.PurchaseDialog:Message.InsufficientFunds", { robux: <PriceLabel price={Math.max(0, price - balance)} /> })}</div>
					<div className="img-container modal-image-container"><span className="money-stack-icon" /></div>
				</Modal>
			)}
			{modal && modal.kind === "done" && (
				<Modal
					title={T("Purchasing.PurchaseDialog:Heading.PurchaseComplete")}
					className="modal-window"
					onClose={() => setModal(null)}
					footer={(
						<div className="modal-buttons">
							<a className="btn-primary-md modal-button" href="/my/avatar">{T("Purchasing.PurchaseDialog:Action.Customize")}</a>
							<button type="button" className="btn-control-md modal-button" onClick={() => setModal(null)}>{T("Purchasing.PurchaseDialog:Action.Continue")}</button>
						</div>
					)}
				>
					<div className="modal-message">
						{T(price === 0 ? "Purchasing.PurchaseDialog:Message.SuccessfullyAcquired" : "Purchasing.PurchaseDialog:Message.SuccessfullyBought", { assetType: T("Feature.Catalog:Label.Bundle"), assetName: <span className="font-bold">{b.name}</span>, seller: b.creator.name, robux: <PriceLabel price={price} /> })}
					</div>
					<div className="img-container modal-image-container"><Thumb kind="bundle" id={bundleId} size="420x420" alt="" className="modal-thumb" /></div>
				</Modal>
			)}
			{modal && modal.kind === "error" && (
				<Modal title={T("Feature.Chat:Message.Error")} className="modal-window" onClose={() => setModal(null)}
					footer={<div className="modal-buttons"><button type="button" className="btn-control-md modal-button" onClick={() => setModal(null)}>{T("Feature.Item:Action.Ok")}</button></div>}>
					<div className="modal-message">{modal.text}</div>
				</Modal>
			)}
		</div>
	);
}
