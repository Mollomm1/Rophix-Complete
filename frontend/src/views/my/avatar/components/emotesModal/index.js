import React, { useEffect, useState } from "react";
import Modal from "../../../../../components/common/modal";
import Thumb from "../../../../../components/common/thumb";
import { t } from "../../constants";

import { T } from "../../../../../i18n";
const SLOTS = [1, 2, 3, 4, 5, 6, 7, 8];

export default function EmotesModal({ api, userId, initialAssetId, onClose, flash }) {
	const [equipped, setEquipped] = useState({});
	const [owned, setOwned] = useState(null);
	const [selectedAssetId, setSelectedAssetId] = useState(initialAssetId || null);
	const [selectedPosition, setSelectedPosition] = useState(null);
	const [hovered, setHovered] = useState(null);
	const [busy, setBusy] = useState(false);

	const loadEquipped = () => api("avatar", "/v1/emotes").then(rows => {
		const m = {}; (rows || []).forEach(r => { m[r.position] = r; }); setEquipped(m);
	}).catch(() => flash("warning", t("Message.ErrorLoadEmotes")));

	useEffect(() => {
		loadEquipped();
		api("inventory", "/v2/users/" + userId + "/inventory/61?limit=100&sortOrder=Desc")
			.then(r => setOwned((r.data || []).map(x => ({ id: x.assetId, name: x.name }))))
			.catch(() => { setOwned([]); flash("warning", t("Message.ErrorLoadEmotes")); });
	}, []);

	async function equip(assetId, position) {
		setBusy(true);
		try {
			await api("avatar", "/v1/emotes/" + assetId + "/" + position, "POST", {});
			flash("success", t("Message.SuccessEquipEmote"));
			await loadEquipped();
		} catch (e) { flash("warning", t("Message.ErrorEquipEmote")); }
		finally { setBusy(false); setSelectedAssetId(null); setSelectedPosition(null); }
	}

	async function unequip(position) {
		setBusy(true);
		try {
			await api("avatar", "/v1/emotes/" + position, "DELETE");
			flash("success", t("Message.SuccessUnequipEmote"));
			await loadEquipped();
		} catch (e) { flash("warning", t("Message.ErrorUnequipEmote")); }
		finally { setBusy(false); setSelectedPosition(null); }
	}

	function onSlotClick(position) {
		if (busy) return;
		if (selectedAssetId !== null) { equip(selectedAssetId, position); return; }
		setSelectedPosition(selectedPosition === position ? null : position);
	}

	function onEmoteClick(assetId) {
		if (busy) return;
		if (selectedPosition !== null) { equip(assetId, selectedPosition); return; }
		setSelectedAssetId(selectedAssetId === assetId ? null : assetId);
	}

	const requestDelete = selectedPosition !== null && !!equipped[selectedPosition];
	const middle = selectedAssetId === null && selectedPosition === null ? t("Message.ChooseEmoteSlotOrEmote")
		: selectedAssetId === null ? t("Message.ChooseEmote")
		: selectedPosition === null ? t("Message.ChooseEmoteSlot") : "";

	return (
		<Modal title={t("Heading.EquipEmotes")} onClose={onClose} className="emotes-modal">
			<div className="emotes-radial-menu" onMouseLeave={() => setHovered(null)}>
				<div className="emotes-radial-background-layer">
					{hovered !== null && <div className={"emotes-radial-selected-position-image emotes-radial-slice-" + (hovered - 1)} />}
					<div className="emotes-radial-img" />
					{middle && <div className="text-emphasis emotes-radial-middle-text emotes-center-div">{middle}</div>}
				</div>
				<div className="emotes-radial-menu-offset">
					{SLOTS.map((pos, i) => {
						const slot = equipped[pos];
						return (
							<div key={pos} className="emotes-radial-slice-container">
								<div className={"text-emphasis emotes-radial-slice emotes-radial-slice-" + i}>
									<div className="emotes-radial-button" onClick={() => onSlotClick(pos)} onMouseOver={() => setHovered(pos)}>
										{slot && (
											<div className={"emotes-radial-icon emotes-radial-inverse-" + i}>
												<span className={"emotes-radial-thumb" + (hovered === pos ? " slice-is-hovered" : "")}>
													<Thumb kind="asset" id={slot.assetId} size="150x150" alt={slot.assetName} />
												</span>
											</div>
										)}
										<div className={"emotes-radial-index emotes-radial-inverse-" + i}>{pos}</div>
										{(selectedPosition === pos || (selectedAssetId !== null && hovered === pos)) && <div className="emotes-on-state-icon" />}
									</div>
								</div>
							</div>
						);
					})}
				</div>
			</div>
			<div>
				<div>{t("Label.YourEmotes")}</div>
				<div className="emotes-grid">
					<div className="items-list">
						<ul className="hlist item-cards-stackable">
							{requestDelete && (
								<li className="list-item item-card delete-confirmation-card" onClick={() => unequip(selectedPosition)}>
									<div className="item-card-container">
										<div className="item-card-link">
											<div className="item-card-thumb-container">
												<div className="emotes-center-div"><div className="icon-close" /></div>
											</div>
										</div>
									</div>
								</li>
							)}
							{(owned || []).map(item => (
								<li key={item.id} className="list-item item-card">
									<div className={"item-card-container" + (selectedAssetId === item.id ? " is-selected" : "")} onClick={() => onEmoteClick(item.id)}>
										<div className="item-card-link">
											<div className="item-card-thumb-container">
												<span className="item-card-thumb emotes-center-div"><Thumb kind="asset" id={item.id} size="150x150" alt={item.name} /></span>
											</div>
										</div>
										<div className="item-card-caption">
											<div className="item-card-name-link">
												<div title={item.name} className="text-overflow item-card-name">{item.name}</div>
											</div>
										</div>
									</div>
								</li>
							))}
						</ul>
					</div>
					{owned === null && <span className="spinner spinner-default" />}
					{owned && owned.length === 0 && <div className="col-xs-12 section-content-off">{T("Rophix.Avatar:Label.YouDonTHaveAnyEmotes")}</div>}
				</div>
			</div>
		</Modal>
	);
}
