import React, { useEffect, useRef, useState } from "react";
import { useConfigStore } from "../../stores/ConfigStore";
import SystemFeedback, { useSystemFeedback } from "../../components/common/systemFeedback";
import Thumb from "../../components/common/thumb";

import { T } from "../../i18n";
const STARTER_PLACE_ID = 379736082; // roblox's Starting Place, what a 2021 game started as

export default function CreateGameForm({ groupId, onDone }) {
	const { apiUrl } = useConfigStore();
	const fileRef = useRef(null);
	const [name, setName] = useState("");
	const [description, setDescription] = useState("");
	const [busy, setBusy] = useState(false);
	const [alert, flash] = useSystemFeedback();
	const [fileErr, setFileErr] = useState("");
	const [nameErr, setNameErr] = useState("");
	// 2021: a new game starts from a template (the starter place unless another is picked), or an uploaded place file
	const [mode, setMode] = useState("template");
	const [templates, setTemplates] = useState([]);
	const [templateId, setTemplateId] = useState(STARTER_PLACE_ID);

	useEffect(() => {
		fetch(apiUrl("develop", "/v1/gametemplates?limit=100"), { credentials: "include" })
			.then(r => r.ok ? r.json() : null)
			.then(j => setTemplates(j && j.data ? j.data.map(x => x.universe) : []))
			.catch(() => {});
	}, []);

	async function create(e) {
		e.preventDefault();
		if (busy) return;
		const file = mode === "file" && fileRef.current && fileRef.current.files[0];
		setFileErr(mode !== "file" || file ? "" : T("Rophix.Develop:Label.PleaseChooseAFile"));
		setNameErr(name.trim() ? "" : T("Rophix.Develop:Label.NameIsRequired"));
		if ((mode === "file" && !file) || !name.trim()) return;

		const form = new FormData();
		if (file) form.append("file", file);
		else form.append("templatePlaceId", String(templateId));
		form.append("name", name.trim());
		form.append("description", description);
		if (groupId) form.append("groupId", String(groupId));
		setBusy(true);
		try {
			const res = await fetch(apiUrl("develop", "/v1/universes/create"), { method: "POST", credentials: "include", body: form });
			const body = await res.json().catch(() => null);
			if (!res.ok) {
				flash(body && body.errors && body.errors[0] ? body.errors[0].message : T("Rophix.Develop:Label.UploadFailed"), "warning");
			} else {
				flash(T("Rophix.Develop:Response.SuccessfullyCreated", { name: name.trim() }));
				setName("");
				setDescription("");
				if (fileRef.current) fileRef.current.value = "";
				onDone && onDone(body);
			}
		} catch {
			flash(T("Rophix.Develop:Label.UploadFailed"), "warning");
		}
		setBusy(false);
	}

	return (
		<div id="upload-iframe" className="develop-upload create-game-form">
			<SystemFeedback alert={alert} />
			<form id="upload-form" onSubmit={create}>
				<div id="container">
					<h3>{T("Rophix.Develop:Label.CreateANewGame")}</h3>
					<div id="upload-form-container">
						<div className="form-row create-game-source">
							<label><input type="radio" name="source" checked={mode === "template"} onChange={() => setMode("template")} /> {T("Rophix.Develop:Label.StartFromATemplate")}</label>
							<label><input type="radio" name="source" checked={mode === "file"} onChange={() => setMode("file")} /> {T("Rophix.Develop:Label.UploadAPlaceFile")}</label>
						</div>
						{mode === "template" ? (
							<div className="form-row create-game-templates">
								{templates.map(t => (
									<button type="button" key={t.rootPlaceId} title={t.name}
										className={"create-game-template" + (t.rootPlaceId === templateId ? " selected" : "")}
										onClick={() => setTemplateId(t.rootPlaceId)}>
										<Thumb kind="gameicon" id={t.id} size="150x150" alt={t.name} />
										<span className="create-game-template-name">{t.name}</span>
									</button>
								))}
							</div>
						) : (
							<div className="form-row">
								<label htmlFor="file">{T("Rophix.Develop:Label.FindYourRbxlOrRbxlxFile")}</label>
								<input id="file" type="file" name="file" accept=".rbxl,.rbxlx" ref={fileRef} tabIndex={1} />
								{fileErr && <span id="file-error" className="error">{fileErr}</span>}
							</div>
						)}
						<div className="form-row">
							<label htmlFor="name">{T("Feature.AccountSettings:Label.AgedUpDisplayName")}</label>
							<input id="name" type="text" className="text-box text-box-medium" name="name" maxLength={50} tabIndex={2}
								value={name} onChange={e => setName(e.target.value)} />
							{nameErr && <span id="name-error" className="error">{nameErr}</span>}
						</div>
						<div className="form-row">
							<label htmlFor="description">{T("Rophix.Develop:Label.Description")}</label>
							<textarea id="description" className="text-box" rows={3} maxLength={1000} tabIndex={3}
								value={description} onChange={e => setDescription(e.target.value)} />
						</div>
						<div className="form-row submit-buttons">
							<button id="upload-button" type="submit" className="btn-medium btn-primary" disabled={busy} tabIndex={4}>{T("Feature.Chat:Action.Create")}</button>
						</div>
					</div>
				</div>
			</form>
		</div>
	);
}
