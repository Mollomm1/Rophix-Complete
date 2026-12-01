import React, { useEffect, useState } from "react";
import { useParams } from "react-router-dom";
import { apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import Ad from "../../components/common/ad";
import { slug } from "../catalog/constants";
import { gameUrl } from "../games/shared";
import "../../styles/common/recommendations.css";
import "../../styles/pages/catalog/item.css";
import "../../styles/pages/relatedAsset.css";

import { T, SITE_NAME } from "../../i18n";

function longDate(s) {
	const d = new Date(s);
	if (isNaN(d)) return "";
	const m = ["Jan.", "Feb.", "Mar.", "Apr.", "May", "Jun.", "Jul.", "Aug.", "Sep.", "Oct.", "Nov.", "Dec."][d.getMonth()];
	return m + " " + d.getDate() + ", " + d.getFullYear();
}

export default function BadgePage() {
	const { id } = useParams();
	const badgeId = Number(id);
	const { apiUrl } = useConfigStore();
	const [badge, setBadge] = useState(null);
	const [game, setGame] = useState(null);
	const [missing, setMissing] = useState(false);
	const [menu, setMenu] = useState(false);

	useEffect(() => {
		const main = document.getElementById("container-main");
		if (!main) return;
		main.classList.add("item-mode");
		return () => main.classList.remove("item-mode");
	}, []);

	useEffect(() => {
		apiCall(apiUrl("badges", "/v1/badges/" + badgeId)).then(b => {
			setBadge(b);
			document.title = b.name + " - " + SITE_NAME;
			const uid = b.awardingUniverse && b.awardingUniverse.id;
			if (uid) apiCall(apiUrl("games", "/v1/games?universeIds=" + uid)).then(r => setGame(r && r.data && r.data[0])).catch(() => {});
		}).catch(() => setMissing(true));
	}, [badgeId]);

	useEffect(() => {
		if (!menu) return;
		const close = () => setMenu(false);
		document.addEventListener("click", close);
		return () => document.removeEventListener("click", close);
	}, [menu]);

	if (missing) return <div className="section-content-off">{T("Rophix.Badges:Label.ThisBadgeDoesNotExist")}</div>;

	const creator = game && game.creator;
	const creatorUrl = creator ? (creator.type === "Group" ? "/groups/" + creator.id + "/" + slug(creator.name) : "/users/" + creator.id + "/profile") : "#";
	const placeUrl = game ? gameUrl(game.rootPlaceId, game.name) : "#";

	return (
		<div className="item-page badge-page clearfix">
			<div id="Leaderboard-Abp" className="abp leaderboard-abp">
				<Ad slot={1} title="Roblox_Item_Top_728x90" name="Roblox_Item_Top_728x90" adSlot="Roblox_Item_Top_728x90" />
			</div>
			<div id="item-container" className="page-content menu-shown marketplace-disabled" data-item-id={badgeId} data-item-type="Badge" data-asset-type="Badge">
				{!badge ? <span className="spinner spinner-default" /> : (
					<div className="remove-panel section-content top-section">
						<div className="border-bottom item-name-container">
							<h2>{badge.displayName || badge.name}</h2>
							{creator && (
								<div>
									<span className="text-label">{T("Feature.GameDetails:Label.By")} <a href={creatorUrl} className="text-name">{creator.name}</a></span>
								</div>
							)}
						</div>
						<div className="item-thumbnail-container">
							<div id="AssetThumbnail" className="asset-thumb-container thumbnail-holder thumbnail-Small">
								<span className="thumbnail-span"><Thumb kind="badge" id={badgeId} size="420x420" alt={badge.name} /></span>
								{game && (
									<div className="related-asset-container">
										<div className="asset-info">
											<p className="preview-text small font-caption-body">{T("Rophix.Badges:Label.EarnThisBadgeIn")} <a className="text-name text-overflow font-caption-body" href={placeUrl}>{game.name}</a></p>
										</div>
										<div className="asset-thumbnail">
											<a href={placeUrl}><Thumb kind="gameicon" id={game.id} size="50x50" alt={game.name} /></a>
										</div>
									</div>
								)}
							</div>
						</div>
						<div id="item-details" className="item-details">
							<div className="clearfix item-mobile-description item-field-container">
								<p className="description-content font-body text">{badge.displayDescription || badge.description}</p>
							</div>
							<div className="clearfix item-type-field-container">
								<div className="font-header-1 text-subheader text-label text-overflow field-label">{T("Feature.Item:Label.Type")}</div>
								<span id="type-content" className="font-body text">{T("Feature.GameBadges:HeadingGameBadges")}</span>
							</div>
							<div className="clearfix item-field-container">
								<div className="font-header-1 text-subheader text-label text-overflow field-label">{T("Feature.GameDetails:Label.Updated")}</div>
								<div className="field-content"><span>{longDate(badge.updated)}</span></div>
							</div>
							<div className="clearfix toggle-target item-field-container">
								<div className="font-header-1 text-subheader text-label text-overflow field-label">{T("Feature.GameDetails:Heading.Description")}</div>
								<p id="item-details-description" className="field-content font-body text description-content">{badge.displayDescription || badge.description || T("Feature.ItemModel:Label.NoDescriptionAvailable")}</p>
							</div>
						</div>
						<ul className="item-social-container clearfix" />
						<div id="item-context-menu">
							<a className="rbx-menu-item item-context-menu" onClick={e => { e.stopPropagation(); setMenu(!menu); }}><span className="icon-more" /></a>
							{menu && (
								<div className="popover bottom" style={{ display: "block", right: 0, left: "auto", top: 30 }}>
									<div className="popover-content">
										<ul className="dropdown-menu" role="menu">
											<li><a id="report-item" href={"/abusereport/badge?id=" + badgeId + "&RedirectUrl=" + encodeURIComponent(window.location.pathname)}>{T("Feature.Item:Action.ReportItem")}</a></li>
										</ul>
									</div>
								</div>
							)}
						</div>
					</div>
				)}
			</div>
			<div id="Skyscraper-Abp-Right" className="abp abp-container right-abp">
				<Ad slot={2} title="Roblox_Item_Right_160x600" name="Roblox_Item_Right_160x600" adSlot="Roblox_Item_Right_160x600" />
			</div>
		</div>
	);
}
