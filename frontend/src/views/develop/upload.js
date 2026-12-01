import React, { useRef, useState } from "react";
import { useConfigStore } from "../../stores/ConfigStore";

import { T } from "../../i18n";
const LABELS = {
	13: { title: T("Rophix.Develop:Label.CreateADecal"), file: T("Rophix.Develop:Label.FindYourImage"), name: T("Rophix.Develop:Label.DecalName"), accept: ".png,.jpg,.jpeg,.bmp,.tga" },
	3: { title: T("Rophix.Develop:Label.CreateAnAudio"), file: T("Rophix.Develop:Label.FindYourMp3OrOggFile"), name: T("Rophix.Develop:Label.AudioName"), accept: ".mp3,.ogg" },
	11: { title: T("Rophix.Develop:Label.CreateAShirt"), file: T("Rophix.Develop:Label.FindYourImage"), name: T("Rophix.Develop:Label.ShirtName"), accept: ".png,.jpg,.jpeg,.bmp,.tga", template: true },
	2: { title: T("Rophix.Develop:Label.CreateATShirt"), file: T("Rophix.Develop:Label.FindYourImage"), name: T("Rophix.Develop:Label.TShirtName"), accept: ".png,.jpg,.jpeg,.bmp,.tga" },
	12: { title: T("Rophix.Develop:Label.CreatePants"), file: T("Rophix.Develop:Label.FindYourImage"), name: T("Rophix.Develop:Label.PantsName"), accept: ".png,.jpg,.jpeg,.bmp,.tga", template: true },
};

export default function UploadForm({ type, groupId, onDone }) {
	const { apiUrl } = useConfigStore();
	const l = LABELS[type.key];
	const fileRef = useRef(null);
	const [name, setName] = useState("");
	const [busy, setBusy] = useState(false);
	const [result, setResult] = useState(null);
	const [fileErr, setFileErr] = useState("");
	const [nameErr, setNameErr] = useState("");

	async function upload(e) {
		e.preventDefault();
		if (busy) return;
		const file = fileRef.current && fileRef.current.files[0];
		setFileErr(file ? "" : T("Rophix.Develop:Label.PleaseChooseAFile"));
		setNameErr(name.trim() ? "" : T("Rophix.Develop:Label.NameIsRequired"));
		setResult(null);
		if (!file || !name.trim()) return;

		const form = new FormData();
		form.append("file", file);
		form.append("name", name.trim());
		form.append("assetTypeId", String(type.key));
		if (groupId) form.append("groupId", String(groupId));
		setBusy(true);
		try {
			const res = await fetch(apiUrl("publish", "/v1/develop/upload"), { method: "POST", credentials: "include", body: form });
			const body = await res.json().catch(() => null);
			if (!res.ok) {
				setResult({ ok: false, text: body && body.errors && body.errors[0] ? body.errors[0].message : T("Rophix.Develop:Label.UploadFailed") });
			} else {
				setResult({ ok: true, text: T("Rophix.Develop:Response.SuccessfullyUploaded", { name: name.trim() }) });
				setName("");
				fileRef.current.value = "";
				onDone && onDone(body);
			}
		} catch {
			setResult({ ok: false, text: T("Rophix.Develop:Label.UploadFailed") });
		}
		setBusy(false);
	}

	return (
		<div id="upload-iframe" className="develop-upload">
			<form id="upload-form" onSubmit={upload}>
				<div id="container">
					<h3>{l.title}</h3>
					{l.template && (
						<div className="form-row template-row">
							{T("Rophix.Develop:Label.DidYouUseTheTemplateIf")} <a href="https://developer.roblox.com/en-us/articles/How-to-Make-Shirts-and-Pants-for-Roblox-Characters" target="_blank" rel="noreferrer">{T("Rophix.Develop:Label.DownloadItHere")}</a>.
						</div>
					)}
					<div id="upload-form-container">
						<div className="form-row">
							<label htmlFor="file">{l.file}</label>
							<input id="file" type="file" name="file" accept={l.accept} ref={fileRef} tabIndex={1} />
							{fileErr && <span id="file-error" className="error">{fileErr}</span>}
						</div>
						<div className="form-row">
							<label htmlFor="name">{l.name}</label>
							<input id="name" type="text" className="text-box text-box-medium" name="name" maxLength={50} tabIndex={2}
								value={name} onChange={e => setName(e.target.value)} />
							{nameErr && <span id="name-error" className="error">{nameErr}</span>}
						</div>
						<div className="form-row submit-buttons">
							<button id="upload-button" type="submit" className="btn-medium btn-primary" disabled={busy} tabIndex={3}>{T("Feature.FileUploadComponent:Label.Upload")}</button>
							{result && <div id="upload-result" className={result.ok ? "status-confirm" : "status-error"}>{result.text}</div>}
						</div>
					</div>
				</div>
			</form>
		</div>
	);
}
