import React, { useEffect, useRef, useState } from "react";
import { useParams } from "react-router-dom";
import { apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import Modal from "../../components/common/modal";
import SystemFeedback, { useSystemFeedback } from "../../components/common/systemFeedback";
import { gameUrl } from "../games/shared";
import "@fontsource/source-sans-pro/400.css";
import "@fontsource/source-sans-pro/600.css";
import "../../styles/pages/develop/legacy.css";
import "../../styles/pages/develop/develop.css";

import { T, SITE_NAME } from "../../i18n";
const MENU = [["basic", T("Rophix.Develop:Label.BasicSettings")], ["versions", T("Rophix.Develop:Label.VersionHistory")], ["upload", T("Rophix.Develop:Label.Upload")]];

const full = s => {
	const d = new Date(s);
	return isNaN(d) ? "" : d.toLocaleDateString("en-US", { month: "short", day: "numeric", year: "numeric" }) + " " +
		d.toLocaleTimeString("en-US", { hour: "numeric", minute: "2-digit" });
};

export default function ConfigurePlace() {
	const { id } = useParams();
	const { apiUrl } = useConfigStore();
	const [place, setPlace] = useState(null);
	const [form, setForm] = useState(null);
	const [err, setErr] = useState(null);
	const [tab, setTab] = useState(() => {
		const h = window.location.hash.slice(1);
		return MENU.some(([k]) => k === h) ? h : "basic";
	});
	const [versions, setVersions] = useState(null);
	const [revert, setRevert] = useState(null);
	const [busy, setBusy] = useState(false);
	const [alert, flash] = useSystemFeedback();
	const fileRef = useRef(null);
	const api = (path, method, body) => apiCall(apiUrl("develop", path), { method: method || "GET", body: body === undefined ? undefined : JSON.stringify(body) });

	useEffect(() => {
		const main = document.getElementById("container-main");
		if (main) main.classList.add("develop-mode");
		document.body.classList.add("develop-white");
		return () => {
			if (main) main.classList.remove("develop-mode");
			document.body.classList.remove("develop-white");
		};
	}, []);

	const loadVersions = () => api("/v1/places/" + id + "/versions").then(r => setVersions(r.data || [])).catch(() => setVersions([]));

	useEffect(() => {
		api("/v2/places/" + id).then(p => {
			setPlace(p);
			setForm({ name: p.name, description: p.description || "", maxPlayers: String(p.maxPlayerCount) });
			document.title = "Configure Place - " + SITE_NAME;
		}).catch(e => setErr((e && e.message) || T("Rophix.Develop:Label.ThePlaceDoesNotExist")));
		loadVersions();
	}, [id]);

	if (err) return <div className="develop-page configure-page"><div className="develop-empty">{err}</div></div>;
	if (!place || !form) return <div className="develop-page configure-page"><div className="build-loading-container"><span className="spinner spinner-default" /></div></div>;

	const set = (k, v) => setForm(f => ({ ...f, [k]: v }));
	const back = "/universes/configure?id=" + place.universeId + "#places";
	const go = k => { setTab(k); window.history.replaceState(null, "", window.location.pathname + "#" + k); };

	async function save(e) {
		e.preventDefault();
		setBusy(true);
		try {
			const p = await api("/v2/places/" + id, "PATCH", { name: form.name, description: form.description, maxPlayerCount: Number(form.maxPlayers) });
			setPlace(x => ({ ...x, ...p }));
			flash(T("Rophix.Develop:Label.YourChangesHaveBeenSaved"));
		} catch (e2) { flash((e2 && e2.message) || T("Rophix.Develop:Label.AnErrorOccurredPleaseTryAgain"), "warning"); }
		setBusy(false);
	}

	async function upload(e) {
		e.preventDefault();
		const f = fileRef.current && fileRef.current.files[0];
		if (!f) { flash(T("Rophix.Develop:Label.PleaseChooseAFile"), "warning"); return; }
		setBusy(true);
		try {
			const fd = new FormData();
			fd.append("file", f);
			const res = await fetch(apiUrl("develop", "/v1/places/" + id + "/upload"), { method: "POST", credentials: "include", body: fd });
			const b = await res.json().catch(() => null);
			if (!res.ok) throw { message: b && b.errors && b.errors[0] ? b.errors[0].message : T("Rophix.Develop:Label.UploadFailed") };
			fileRef.current.value = "";
			flash(T("Rophix.Develop:Label.NewVersionUploaded"));
			loadVersions();
		} catch (e2) { flash((e2 && e2.message) || T("Rophix.Develop:Label.UploadFailed"), "warning"); }
		setBusy(false);
	}

	async function doRevert() {
		const v = revert;
		setRevert(null);
		setBusy(true);
		try {
			const r = await api("/v1/places/" + id + "/revert", "POST", { versionNumber: v.versionNumber });
			flash(T("Rophix.Develop:Response.Reverted", { version: v.versionNumber, newVersion: r.versionNumber }));
			loadVersions();
		} catch (e2) { flash((e2 && e2.message) || T("Rophix.Develop:Label.RevertFailedPleaseTryAgain"), "warning"); }
		setBusy(false);
	}

	return (
		<div className="develop-page configure-page">
			<SystemFeedback alert={alert} />
			<div className="configure-header">
				<h2 className="header-text">{T("Rophix.Develop:Heading.ConfigurePlace", { name: place.name })}</h2>
				<a className="configure-back" href={back}>{T("CommonUI.Controls:Action.Back")}</a>
			</div>
			<table id="build-page" className="configure-table">
				<tbody>
					<tr>
						<td className="menu-area divider-right">
							{MENU.map(([k, label]) => (
								<a key={k} href={"#" + k} className={"tab-item" + (tab === k ? " tab-item-selected" : "")} onClick={e => { e.preventDefault(); go(k); }}>{label}</a>
							))}
							<div className="configure-thumb">
								<a href={gameUrl(place.id, place.name)}><Thumb kind="placeicon" id={place.id} size="150x150" alt={place.name} /></a>
							</div>
						</td>
						<td className="content-area">
							{tab === "basic" && (
								<form className="configure-section" onSubmit={save}>
									{place.isRootPlace && <div className="configure-hint configure-start-note">{T("Rophix.Develop:Label.ThisIsTheGameSStart")}</div>}
									<div className="configure-row">
										<label htmlFor="place-name">{T("Feature.AccountSettings:Label.AgedUpDisplayName")}</label>
										<input id="place-name" className="text-box text-box-large" maxLength={50} value={form.name} onChange={e => set("name", e.target.value)} />
									</div>
									<div className="configure-row">
										<label htmlFor="place-description">{T("Rophix.Develop:Label.Description")}</label>
										<textarea id="place-description" className="text-box" rows={7} maxLength={1000} value={form.description} onChange={e => set("description", e.target.value)} />
									</div>
									<div className="configure-row">
										<label htmlFor="place-max">{T("Rophix.Develop:Label.MaxPlayers")}</label>
										<select id="place-max" className="text-box" value={form.maxPlayers} onChange={e => set("maxPlayers", e.target.value)}>
											{Array.from({ length: 100 }, (_, i) => String(i + 1)).map(n => <option key={n} value={n}>{n}</option>)}
										</select>
									</div>
									<div className="configure-buttons">
										<button type="submit" className="btn-medium btn-primary configure-save" disabled={busy}>{T("Feature.PromotedChannels:Action.Save")}</button>
										<a className="btn-medium btn-negative configure-cancel" href={back}>{T("Feature.PromotedChannels:Message.SocialLinkoffPlatformModalCancelButtonText")}</a>
									</div>
								</form>
							)}
							{tab === "versions" && (
								<div className="configure-section">
									<h3 className="configure-subheader">{T("Rophix.Develop:Label.VersionHistory")}</h3>
									{versions === null && <span className="spinner spinner-default" />}
									{versions && versions.length === 0 && <div className="develop-empty">{T("Rophix.Develop:Label.NoVersionsYet")}</div>}
									{versions && versions.length > 0 && (
										<table className="configure-versions">
											<thead>
												<tr><th>{T("Feature.ItemConfiguration:Label.Version")}</th><th>{T("CommonUI.Controls:Birthdaypicker.Label.Date")}</th><th /></tr>
											</thead>
											<tbody>
												{versions.map(v => (
													<tr key={v.versionNumber} className={v.isCurrent ? "current" : ""}>
														<td>{v.versionNumber}</td>
														<td>{full(v.created)}</td>
														<td className="configure-version-action">
															{v.isCurrent ? <span className="configure-hint">{T("Rophix.Develop:Label.CurrentVersion")}</span>
																: <button type="button" className="btn-control-sm" disabled={busy} onClick={() => setRevert(v)}>{T("Rophix.Develop:Label.Revert")}</button>}
														</td>
													</tr>
												))}
											</tbody>
										</table>
									)}
								</div>
							)}
							{tab === "upload" && (
								<form className="configure-section" onSubmit={upload}>
									<div className="configure-row">
										<label htmlFor="place-file">{T("Rophix.Develop:Label.UploadANewVersionRbxlOr")}</label>
										<input id="place-file" type="file" accept=".rbxl,.rbxlx" ref={fileRef} />
									</div>
									<div className="configure-hint">{T("Rophix.Develop:Label.EveryUploadIsKeptInVersion")}</div>
									<div className="configure-buttons">
										<button type="submit" className="btn-medium btn-primary configure-save" disabled={busy}>{T("Feature.FileUploadComponent:Label.Upload")}</button>
									</div>
								</form>
							)}
						</td>
					</tr>
				</tbody>
			</table>
			{revert && (
				<Modal title={T("Rophix.Develop:Label.RevertPlace")} className="modal-window" onClose={() => setRevert(null)} footer={(
					<div className="modal-buttons">
						<button type="button" className="btn-primary-md modal-button" onClick={doRevert}>{T("Rophix.Develop:Label.Revert")}</button>
						<button type="button" className="btn-control-md modal-button" onClick={() => setRevert(null)}>{T("Feature.PromotedChannels:Message.SocialLinkoffPlatformModalCancelButtonText")}</button>
					</div>
				)}>
					<div className="modal-message">
						{T("Rophix.Develop:Description.RevertPlace", { name: <span className="font-bold">{place.name}</span>, version: revert.versionNumber, date: full(revert.created) })}
					</div>
				</Modal>
			)}
		</div>
	);
}
