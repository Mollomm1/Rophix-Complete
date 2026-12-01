import React, { useEffect, useState } from "react";
import ReactDOM from "react-dom";
import Thumb from "../../components/common/thumb";
import { slug as itemSlug } from "../catalog/constants";
import { t, groupUrl, useApi } from "./shared";

import { T } from "../../i18n";
export function GroupModal({ title, children, buttons, footer, onClose }) {
	return ReactDOM.createPortal((
		<div className="group-page">
			<div className="modal fade in" role="dialog" style={{ display: "block" }} onClick={onClose}>
				<div className="modal-dialog" onClick={e => e.stopPropagation()}>
					<div className="modal-content">
						<div className="modal-header">
							<button type="button" className="close" onClick={onClose}>
								<span aria-hidden="true"><span className="icon-close" /></span>
								<span className="sr-only">{t("Action.Close")}</span>
							</button>
							<div className="modal-title"><h4>{title}</h4></div>
						</div>
						<div className="modal-body">{children}</div>
						<div className="modal-buttons">{buttons}</div>
						{footer && <div className="modal-footer">{footer}</div>}
					</div>
				</div>
			</div>
			<div className="modal-backdrop fade in" />
		</div>
	), document.body);
}

export function Store({ ctx }) {
	const api = useApi();
	const { group, membership } = ctx;
	const [items, setItems] = useState(null);
	const [failed, setFailed] = useState(false);
	const econ = membership.permissions.groupEconomyPermissions;

	useEffect(() => {
		let dead = false;
		(async () => {
			try {
				const r = await api("catalog", "/v1/search/items?category=1&creatorTargetId=" + group.id + "&creatorType=Group&limit=30&sortType=3");
				const keys = (r.data || []).map(x => ({ itemType: x.itemType === "Bundle" || x.itemType === 2 ? "Bundle" : "Asset", id: x.id }));
				const d = keys.length ? await api("catalog", "/v1/catalog/items/details", "POST", { items: keys }) : { data: [] };
				if (!dead) setItems(d.data || []);
			} catch (e) { if (!dead) { setFailed(true); setItems([]); } }
		})();
		return () => { dead = true; };
	}, [group.id]);

	return (
		<div className="tab-content rbx-tab-content section col-xs-12 group-store">
			<div className="container-header">
				<h3>{t("Heading.Store")}</h3>
				<a className="btn-secondary-xs btn-more see-all-link-icon" href={"/catalog?Category=1&CreatorName=" + encodeURIComponent(group.name) + "&CreatorType=Group"}>{t("Action.SeeAll")}</a>
			</div>
			{econ.createItems && econ.manageItems && (
				<div className="section-content">
					<p>{t("Description.ClothingRevenue")}</p>
					<p><a className="text-link" href={"/develop/groups/" + group.id}>{t("Label.ManageGroupCreations")}</a></p>
				</div>
			)}
			{items === null && <div className="spinner spinner-default" />}
			{items && items.length === 0 && <div className="section-content-off">{t(failed ? "Message.LoadGroupStoreItemsError" : "Label.NoStoreItems")}</div>}
			{items && items.length > 0 && (
				<ul className="hlist item-cards-stackable">
					{items.map(item => {
						const bundle = item.itemType === "Bundle";
						return (
							<li key={item.itemType + item.id} className="list-item item-card">
								<a href={(bundle ? "/bundles/" : "/catalog/") + item.id + "/" + itemSlug(item.name)} target="_self" className="item-card-container">
									<div className="item-card-link">
										<div className="item-card-thumb-container">
											<span className="item-card-thumb thumbnail-2d-container"><Thumb kind={bundle ? "bundle" : "asset"} id={item.id} size="150x150" alt={item.name} /></span>
										</div>
									</div>
									<div className="item-card-caption">
										<div className="item-card-name-link">
											<div className="item-card-name" title={item.name}>{item.name}</div>
										</div>
										{item.price > 0 && (
											<div className="text-overflow item-card-price">
												<span className="icon icon-robux-16x16" />
												<span className="text-robux">{item.price.toLocaleString()}</span>
											</div>
										)}
									</div>
								</a>
							</li>
						);
					})}
				</ul>
			)}
		</div>
	);
}

// groupAffiliates + groupCard
function AffiliateList({ groupId, type, title, empty }) {
	const api = useApi();
	const [rows, setRows] = useState(null);
	const [failed, setFailed] = useState(false);
	useEffect(() => {
		api("groups", "/v1/groups/" + groupId + "/relationships/" + type + "?model.startRowIndex=0&model.maxRows=50")
			.then(r => setRows(r.relatedGroups || []))
			.catch(() => { setFailed(true); setRows([]); });
	}, [groupId, type]);
	return (
		<>
			<div className="container-header"><h3>{t(title)}</h3></div>
			<div className="group-affiliates">
				{rows === null && <div className="spinner spinner-default" />}
				{rows && rows.length === 0 && <div className="section-content-off">{t(failed ? "Message.GetGroupRelationshipsError" : empty)}</div>}
				{rows && rows.length > 0 && (
					<ul className="hlist game-cards">
						{rows.map(g => (
							<li key={g.id} className="list-item">
								<group-card class="game-card game-tile">
									<a href={groupUrl(g)} target="_self" className="card-item game-card-container">
										<span className="game-card-thumb-container thumbnail-2d-container"><Thumb kind="group" id={g.id} size="150x150" alt={g.name} /></span>
										<div className="text-overflow game-card-name" title={g.name}>{g.name}</div>
										<div className="text-overflow game-card-name-secondary">{t("Label.Members", { memberCount: g.memberCount })}</div>
									</a>
								</group-card>
							</li>
						))}
					</ul>
				)}
			</div>
		</>
	);
}

export function Affiliates({ ctx }) {
	return (
		<div className="tab-content rbx-tab-content section col-xs-12">
			<AffiliateList groupId={ctx.group.id} type="Allies" title="Heading.Allies" empty="Label.NoAllies" />
			{ctx.membership.areEnemiesAllowed && <AffiliateList groupId={ctx.group.id} type="Enemies" title="Heading.Enemies" empty="Label.NoEnemies" />}
		</div>
	);
}
