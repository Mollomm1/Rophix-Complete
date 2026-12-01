import React, { useEffect, useRef, useState } from "react";
import { useLocation } from "react-router-dom";
import { apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import "../../styles/pages/userAds.css";

import { T, SITE_NAME } from "../../i18n";

const TEMPLATES = [
	{ w: 728, h: 90, label: "728 x 90 Banner" },
	{ w: 160, h: 600, label: "160 x 600 Skyscraper" },
	{ w: 300, h: 250, label: "300 x 250 Rectangle" }
];
const MAX_NAME = 50;

function downloadTemplate(t) {
	const c = document.createElement("canvas");
	c.width = t.w; c.height = t.h;
	const g = c.getContext("2d");
	g.fillStyle = "#e3e5e7"; g.fillRect(0, 0, t.w, t.h);
	g.strokeStyle = "#b8b8b8"; g.lineWidth = 2; g.strokeRect(1, 1, t.w - 2, t.h - 2);
	g.fillStyle = "#606162"; g.font = "bold 16px Arial"; g.textAlign = "center"; g.textBaseline = "middle";
	g.fillText(t.w + " x " + t.h, t.w / 2, t.h / 2);
	const name = "ad_template_" + t.w + "x" + t.h + ".png";
	if (c.msToBlob && window.navigator.msSaveBlob) { window.navigator.msSaveBlob(c.msToBlob(), name); return; } // ie11
	const a = document.createElement("a");
	a.href = c.toDataURL("image/png");
	a.download = name;
	document.body.appendChild(a);
	a.click();
	document.body.removeChild(a);
}

export default function CreateUserAd() {
	const { apiUrl } = useConfigStore();
	const q = new URLSearchParams(useLocation().search);
	const targetId = Number(q.get("targetId")) || 0;
	const targetType = (q.get("targetType") || "Asset").toLowerCase() === "group" ? "Group" : "Asset";
	const fileRef = useRef(null);
	const [name, setName] = useState("");
	const [file, setFile] = useState(null);
	const [preview, setPreview] = useState(null);
	const [drag, setDrag] = useState(false);
	const [busy, setBusy] = useState(false);
	const [error, setError] = useState("");
	const [targetErr, setTargetErr] = useState("");

	useEffect(() => { document.title = "Create User Ad - " + SITE_NAME; }, []);
	useEffect(() => {
		if (!targetId) { setTargetErr(T("Rophix.Develop:Label.InvalidTarget")); return; }
		apiCall(apiUrl("games", "/v1/user-ads/target?targetId=" + targetId + "&targetType=" + targetType), { method: "GET" })
			.catch(e => setTargetErr((e && e.message) || T("Rophix.Develop:Label.YouCanTAdvertiseThis")));
	}, [targetId, targetType]);
	useEffect(() => () => { if (preview) URL.revokeObjectURL(preview); }, [preview]);

	function pick(f) {
		setError("");
		if (!f) return;
		if (f.type && f.type !== "image/png") { setError(T("Rophix.Develop:Label.TheAdHasToBeA")); return; }
		setFile(f);
		setPreview(URL.createObjectURL(f));
	}

	async function upload() {
		if (busy || !file || !name.trim()) return;
		setBusy(true);
		setError("");
		const form = new FormData();
		form.append("name", name.trim());
		form.append("targetId", String(targetId));
		form.append("targetType", targetType);
		form.append("file", file);
		try {
			const res = await fetch(apiUrl("games", "/v1/user-ads"), { method: "POST", credentials: "include", body: form });
			const body = await res.json().catch(() => null);
			if (!res.ok) {
				setError((body && body.errors && body.errors[0] && body.errors[0].message) || T("Rophix.Develop:Label.UploadFailed"));
				setBusy(false);
				return;
			}
			window.location.href = "/develop";
		} catch (e) {
			setError(T("Rophix.Develop:Label.UploadFailed"));
			setBusy(false);
		}
	}

	const ready = !!file && name.trim().length > 0 && !busy && !targetErr;

	return (
		<div id="user-ads-create" className="user-ads-create">
			<h1>{T("Rophix.Develop:Label.CreateUserAd")}</h1>
			<p className="ua-templates-text">{T("Rophix.Develop:Label.DownloadEditAndUploadOneOf")}</p>
			<div className="ua-templates">
				{TEMPLATES.map(t => <button key={t.label} type="button" className="btn-control-xs ua-template" onClick={() => downloadTemplate(t)}>{t.label}</button>)}
			</div>
			<p className="ua-tips">{T("Rophix.Develop:Label.ForTipsAndTricksReadThe")} <a href="https://developer.roblox.com/en-us/articles/How-to-Design-an-Effective-Ad" target="_blank" rel="noopener noreferrer">{T("Rophix.Develop:Label.HowToDesignAnEffectiveAd")}</a></p>

			<label className="ua-label" htmlFor="ua-name">{T("Rophix.Develop:Label.NameYourAd")} <span className="ua-help" title={T("Rophix.Develop:Label.TheNameOnlyShowsToYou")}>&#9432;</span></label>
			<input id="ua-name" className="form-control input-field ua-name" type="text" maxLength={MAX_NAME} value={name} onChange={e => setName(e.target.value)} />
			<div className="ua-count">{name.length > 0 ? name.length + "/" + MAX_NAME : ""}</div>

			<div className="ua-label">{T("Rophix.Develop:Label.UploadAnAd")}</div>
			<div className={"ua-drop" + (drag ? " dragging" : "")}
				onDragOver={e => { e.preventDefault(); setDrag(true); }}
				onDragLeave={() => setDrag(false)}
				onDrop={e => { e.preventDefault(); setDrag(false); pick(e.dataTransfer.files && e.dataTransfer.files[0]); }}>
				<div className="ua-preview">
					{preview && <img src={preview} alt="" />}
					{file && <span className="ua-file-name text-overflow">{file.name}</span>}
				</div>
				<div className="ua-drop-text">
					<span>{T("Feature.FileUploadComponent:Label.DragImage")}</span>
					<span>{T("Rophix.Develop:Label.Or")}</span>
					<button type="button" className="btn-control-xs ua-select" onClick={() => fileRef.current && fileRef.current.click()}>{T("Feature.FileUploadComponent:Label.SelectFromComputer")}</button>
					<input ref={fileRef} type="file" accept=".png,image/png" className="ua-file" onChange={e => pick(e.target.files && e.target.files[0])} />
				</div>
			</div>
			<p className="ua-note">{T("Rophix.Develop:Label.TheAdNeedsToBeApproved")}</p>
			{(targetErr || error) && <p className="text-error ua-error">{targetErr || error}</p>}
			<div className="ua-buttons">
				<button type="button" className="btn-control-sm" onClick={() => window.history.length > 1 ? window.history.back() : (window.location.href = "/develop")}>{T("Feature.PromotedChannels:Message.SocialLinkoffPlatformModalCancelButtonText")}</button>
				<button type="button" className="btn-primary-sm" disabled={!ready} onClick={upload}>{T("Feature.FileUploadComponent:Label.Upload")}</button>
			</div>
		</div>
	);
}
