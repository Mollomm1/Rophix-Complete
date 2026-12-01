import React, { useEffect, useRef, useState } from "react";
import { apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Modal from "../../components/common/modal";
import Thumb from "../../components/common/thumb";
import { gameUrl } from "../games/shared";

import { T } from "../../i18n";
const date = s => {
	const d = new Date(s);
	return isNaN(d) ? "" : (d.getMonth() + 1) + "/" + d.getDate() + "/" + d.getFullYear();
};

export const placeConfigureUrl = id => "/places/" + id + "/update";

export function PlacesTab({ universeId, flash }) {
	const { apiUrl } = useConfigStore();
	const [places, setPlaces] = useState(null);
	const [name, setName] = useState("");
	const [busy, setBusy] = useState(false);
	const [remove, setRemove] = useState(null);
	const fileRef = useRef(null);

	const load = () => apiCall(apiUrl("develop", "/v1/universes/" + universeId + "/places"))
		.then(r => setPlaces(r.data || [])).catch(() => setPlaces([]));
	useEffect(() => { load(); }, [universeId]);

	async function add() {
		const f = fileRef.current && fileRef.current.files[0];
		if (!name.trim()) { flash(T("Rophix.Develop:Label.NameIsRequired"), "warning"); return; }
		if (!f) { flash(T("Rophix.Develop:Label.ChooseAPlaceFileRbxlOr"), "warning"); return; }
		setBusy(true);
		try {
			const fd = new FormData();
			fd.append("name", name.trim());
			fd.append("file", f);
			const res = await fetch(apiUrl("develop", "/v1/universes/" + universeId + "/places"), { method: "POST", credentials: "include", body: fd });
			const b = await res.json().catch(() => null);
			if (!res.ok) throw { message: b && b.errors && b.errors[0] ? b.errors[0].message : T("Rophix.Develop:Label.UploadFailed") };
			setName(""); fileRef.current.value = "";
			flash(T("Rophix.Develop:Label.PlaceAdded"));
			load();
		} catch (e) { flash((e && e.message) || T("Rophix.Develop:Label.UploadFailed"), "warning"); }
		setBusy(false);
	}

	async function doRemove() {
		const p = remove;
		setRemove(null);
		try {
			await apiCall(apiUrl("develop", "/v1/universes/" + universeId + "/places/" + p.id), { method: "DELETE" });
			flash(T("Rophix.Develop:Label.PlaceRemoved"));
			load();
		} catch (e) { flash((e && e.message) || T("Rophix.Develop:Label.AnErrorOccurredPleaseTryAgain"), "warning"); }
	}

	return (
		<div className="configure-section">
			<h3 className="configure-subheader">{T("Common.AssetTypes:Label.Places")}</h3>
			{places === null && <span className="spinner spinner-default" />}
			{places && places.map(p => (
				<div key={p.id} className="configure-place-row">
					<a href={gameUrl(p.id, p.name)} className="configure-place-icon">
						<Thumb kind="placeicon" id={p.id} size="150x150" alt={p.name} />
					</a>
					<div className="configure-place-info">
						<a className="text-name" href={placeConfigureUrl(p.id)}>{p.name}</a>
						{p.isRootPlace && <span className="configure-place-start">{T("Rophix.Develop:Label.StartPlace")}</span>}
						<div className="configure-hint">{T("Rophix.Develop:Label.PlaceUpdatedMax", { date: date(p.updated), count: p.maxPlayerCount })}</div>
					</div>
					<div className="configure-place-buttons">
						<a className="btn-control-sm" href={placeConfigureUrl(p.id)}>{T("Feature.Item:Action.Configure")}</a>
						{!p.isRootPlace && <button type="button" className="btn-control-sm" onClick={() => setRemove(p)}>{T("Feature.PromotedChannels:Action.Remove")}</button>}
					</div>
				</div>
			))}

			<h3 className="configure-subheader">{T("Rophix.Develop:Label.AddPlace")}</h3>
			<div className="configure-row">
				<label htmlFor="place-name">{T("Feature.AccountSettings:Label.AgedUpDisplayName")}</label>
				<input id="place-name" className="text-box text-box-large" maxLength={50} value={name} onChange={e => setName(e.target.value)} />
			</div>
			<div className="configure-row">
				<label htmlFor="place-file">{T("Rophix.Develop:Label.PlaceFileRbxlOrRbxlx")}</label>
				<input id="place-file" type="file" accept=".rbxl,.rbxlx" ref={fileRef} />
			</div>
			<button type="button" className="btn-medium btn-primary" disabled={busy} onClick={add}>{T("Rophix.Develop:Label.AddPlace")}</button>

			{remove && (
				<Modal title={T("Rophix.Develop:Label.RemovePlace")} className="modal-window" onClose={() => setRemove(null)} footer={(
					<div className="modal-buttons">
						<button type="button" className="btn-primary-md modal-button" onClick={doRemove}>{T("Feature.PromotedChannels:Action.Remove")}</button>
						<button type="button" className="btn-control-md modal-button" onClick={() => setRemove(null)}>{T("Feature.PromotedChannels:Message.SocialLinkoffPlatformModalCancelButtonText")}</button>
					</div>
				)}>
					<div className="modal-message">{T("Feature.PromotedChannels:Action.Remove")} <span className="font-bold">{remove.name}</span> {T("Rophix.Develop:Label.FromThisGameThePlaceFile")}</div>
				</Modal>
			)}
		</div>
	);
}
