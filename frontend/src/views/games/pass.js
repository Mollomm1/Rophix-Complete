import React, { useEffect, useRef, useState } from "react";
import { useParams, useHistory } from "react-router-dom";
import { useConfigStore } from "../../stores/ConfigStore";
import { apiCall } from "../../stores/AuthStore";
import Thumb from "../../components/common/thumb";
import Ad from "../../components/common/ad";
import Modal from "../../components/common/modal";
import SystemFeedback, { useSystemFeedback } from "../../components/common/systemFeedback";
import { gameUrl, passUrl, slug } from "./shared";
import { usePassPurchase } from "./purchase";
import "../../styles/pages/catalog/item.css";
import "../../styles/pages/relatedAsset.css";

import { T, SITE_NAME } from "../../i18n";
export default function GamePass() {
	const { id } = useParams();
	const history = useHistory();
	const { apiUrl } = useConfigStore();
	const [info, setInfo] = useState(null);
	const [missing, setMissing] = useState(false);
	const [buy, modal] = usePassPurchase(() => setInfo(i => ({ ...i, IsOwned: true })));
	const [alert, flash] = useSystemFeedback();
	const [menuOpen, setMenuOpen] = useState(false);
	const [confirmDelete, setConfirmDelete] = useState(false);
	const [busy, setBusy] = useState(false);
	const menuRef = useRef(null);

	useEffect(() => {
		if (!menuOpen) return undefined;
		const close = e => { if (menuRef.current && !menuRef.current.contains(e.target)) setMenuOpen(false); };
		document.addEventListener("click", close);
		return () => document.removeEventListener("click", close);
	}, [menuOpen]);

	async function deletePass() {
		setBusy(true);
		try {
			await apiCall(apiUrl("www", "/game-pass/revoke"), { method: "POST", body: JSON.stringify({ id: Number(id) }) });
			setInfo(i => ({ ...i, IsOwned: false }));
			flash(T("Feature.Item:Response.RemovedFromInventory"));
		} catch (e) {
			flash(T("Feature.Item:Response.FailedToDeleteFromInventory"), "warning");
		}
		setConfirmDelete(false);
		setBusy(false);
	}

	useEffect(() => {
		const main = document.getElementById("container-main");
		if (!main) return;
		main.classList.add("item-mode");
		return () => main.classList.remove("item-mode");
	}, []);

	useEffect(() => {
		apiCall(apiUrl("games", "/v1/game-passes/" + id + "/product-info")).then(r => {
			setInfo(r);
			document.title = r.Name + " - " + SITE_NAME;
			const want = passUrl(r.TargetId, r.Name);
			if (window.location.pathname !== want) history.replace(want);
		}).catch(() => setMissing(true));
	}, [id]);

	if (missing) return <div className="section-content-off">{T("Rophix.Catalog:Label.ThisItemIsNotAvailable")}</div>;

	const creatorUrl = info && (info.Creator.CreatorType === "Group" ? "/groups/" + info.Creator.Id + "/" + slug(info.Creator.Name) : "/users/" + info.Creator.Id + "/profile");
	const forSale = info && info.IsForSale && info.PriceInRobux != null;
	const pass = info && { id: info.TargetId, name: info.Name, price: info.PriceInRobux, productId: info.ProductId, sellerName: info.Creator.Name, sellerId: info.Creator.Id };

	return (
		<div className="item-page clearfix">
			<div id="Leaderboard-Abp" className="abp leaderboard-abp">
				<Ad slot={1} title="Roblox Item Top 728x90" name="Roblox_Item_Top_728x90" adSlot="Roblox_Item_Top_728x90" />
			</div>
			<div id="item-container" className="page-content" data-item-id={id} data-item-type="GamePass">
				<SystemFeedback alert={alert} />
				{!info ? (
					<div className="remove-panel section-content top-section"><span className="spinner spinner-default" /></div>
				) : (
					<div className="remove-panel section-content top-section">
						{info.IsOwned && (
							<div id="item-context-menu" className="item-context-menu" ref={menuRef}>
								<a className="rbx-menu-item" onClick={() => setMenuOpen(!menuOpen)} aria-label={T("CreatorDashboard.Controls:Action.More")}><span className="icon-more" /></a>
								{menuOpen && (
									<div className="popover bottom fade in" role="tooltip" style={{ display: "block", top: 32, right: -9, left: "auto" }}>
										<div className="arrow" style={{ left: "auto", right: 16 }} />
										<div className="popover-content">
											<ul className="dropdown-menu" role="menu">
												<li><a onClick={() => { setMenuOpen(false); setConfirmDelete(true); }}>{T("Feature.Item:Action.Delete")}</a></li>
											</ul>
										</div>
									</div>
								)}
							</div>
						)}
						<div className="border-bottom item-name-container">
							<h2>{info.Name}</h2>
							<div>
								<span className="text-label">{T("Feature.GameDetails:Label.By")} <a href={creatorUrl} className="text-name">{info.Creator.Name}</a></span>
							</div>
						</div>

						<div className="item-thumbnail-container">
							<div id="AssetThumbnail" className="asset-thumb-container thumbnail-holder thumbnail-Medium">
								<span className="thumbnail-span">
									<Thumb kind="gamepass" id={info.TargetId} size="150x150" alt={info.Name} />
								</span>
								{info.IsOwned && <div className="equipped-marker" />}
								{/* 2021: the game the pass belongs to, strip over the bottom of the thumbnail */}
								{info.RootPlaceId > 0 && (
									<div className="related-asset-container">
										<div className="asset-info">
											<p className="preview-text small font-caption-body">{T("Feature.Item:Label.UseGamePass")} <a className="text-name text-overflow font-caption-body" href={gameUrl(info.RootPlaceId, info.GameName)}>{info.GameName}</a></p>
										</div>
										<div className="asset-thumbnail">
											<a href={gameUrl(info.RootPlaceId, info.GameName)}><Thumb kind="gameicon" id={info.UniverseId} size="50x50" alt={info.GameName} /></a>
										</div>
									</div>
								)}
							</div>
						</div>

						<div id="item-details" className="item-details">
							<div className="clearfix price-container">
								<div className="price-container-text">
									{info.IsOwned ? (
										<div className="item-first-line">{T("Feature.Item:Label.ItemAvailable")}</div>
									) : forSale ? (
										<div>
											<div className="text-label field-label price-label">{T("Feature.Item:Label.Price")}</div>
											<div className="price-info">
												<div className="icon-text-wrapper clearfix icon-robux-price-container">
													<span className="icon-robux-16x16 wait-for-i18n-format-render" />
													<span className="text-robux-lg wait-for-i18n-format-render">{info.PriceInRobux.toLocaleString()}</span>
												</div>
											</div>
										</div>
									) : (
										<div className="item-first-line">{T("Feature.Item:Label.ItemNotForSale")}</div>
									)}
								</div>
								<div className="action-button">
									{info.IsOwned
										? <button type="button" className="btn-fixed-width-lg btn-control-lg" disabled>{T("Feature.Item:Label.ItemOwned")}</button>
										: <button type="button" className="btn-fixed-width-lg btn-growth-lg PurchaseButton" disabled={!forSale} onClick={() => buy(pass)}>{T("Feature.Chat:Label.BuyButton")}</button>}
								</div>
							</div>
							<div className="clearfix item-type-field-container">
								<div className="font-header-1 text-subheader text-label text-overflow field-label">{T("Feature.Item:Label.Type")}</div>
								<span id="type-content" className="font-body text">{T("Common.AssetTypes:Label.GamePass")}</span>
							</div>
							<div className="clearfix item-field-container">
								<div className="font-header-1 text-subheader text-label text-overflow field-label">{T("Feature.PlacesList:Label.ContextMenuTitle")}</div>
								<span className="field-content font-body text"><a className="text-name" href={gameUrl(info.RootPlaceId, info.GameName)}>{info.GameName}</a></span>
							</div>
							<div className="clearfix toggle-target item-field-container">
								<div className="font-header-1 text-subheader text-label text-overflow field-label">{T("Feature.GameDetails:Heading.Description")}</div>
								<p id="item-details-description" className="field-content font-body text description-content">
									{info.Description || T("Feature.ItemModel:Label.NoDescriptionAvailable")}
								</p>
							</div>
						</div>
					</div>
				)}
			</div>
			<div id="Skyscraper-Abp-Right" className="abp abp-container right-abp">
				<Ad slot={2} title="Roblox Item Right 160x600" name="Roblox_Item_Right_160x600" adSlot="Roblox_Item_Right_160x600" />
			</div>
			{modal}
			{confirmDelete && (
				<Modal title={T("Feature.Item:Label.DeleteItem")} onClose={() => setConfirmDelete(false)} footer={(
					<>
						<button className="btn-alert-md" disabled={busy} onClick={deletePass}>{T("CommonUI.Controls:Action.Delete")}</button>{" "}
						<button className="btn-control-md" onClick={() => setConfirmDelete(false)}>{T("Common.VisitGame:Label.Cancel")}</button>
					</>
				)}>
					<p>{T("Feature.Item:Label.DeleteFromInventoryConfirm")}</p>
				</Modal>
			)}
		</div>
	);
}
