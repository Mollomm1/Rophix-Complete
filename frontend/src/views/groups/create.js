import React, { useEffect, useRef, useState } from "react";
import { Redirect } from "react-router-dom";
import { useAuthStore } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import SystemFeedback, { useSystemFeedback } from "../../components/common/systemFeedback";
import { GroupModal } from "./tabs";
import { t, groupUrl, useApi } from "./shared";
import "../../styles/pages/groups/details.css";
import "../../styles/pages/groups/create.css";

import { T, SITE_NAME } from "../../i18n";
export default function CreateGroup() {
	const { user, refresh } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const api = useApi();
	const [alert, flash] = useSystemFeedback();
	const [meta, setMeta] = useState({ nameMaxLength: 50, descriptionMaxLength: 1000, iconMaxFileSizeMb: 20, cost: 100 });
	const [name, setName] = useState("");
	const [description, setDescription] = useState("");
	const [isPublic, setIsPublic] = useState(true);
	const [file, setFile] = useState(null);
	const [preview, setPreview] = useState(null);
	const [errors, setErrors] = useState({});
	const [confirm, setConfirm] = useState(false);
	const [busy, setBusy] = useState(false);
	const fileRef = useRef(null);

	useEffect(() => { document.title = t("Label.CreateGroup") + " - " + SITE_NAME; }, []);
	useEffect(() => {
		api("groups", "/v1/groups/configuration/metadata").then(m => m.groupConfiguration && setMeta(m.groupConfiguration)).catch(() => {});
	}, []);
	useEffect(() => () => { if (preview) URL.revokeObjectURL(preview); }, [preview]);

	if (!user) return <Redirect to="/login?ReturnUrl=%2Fgroups%2Fcreate" />;

	function pickFile(e) {
		const f = e.target.files && e.target.files[0];
		setErrors(x => ({ ...x, icon: "" }));
		if (!f) { setFile(null); setPreview(null); return; }
		if (!/^image\/(png|jpe?g|bmp)$/.test(f.type)) { setErrors(x => ({ ...x, icon: t("Message.InvalidFileType") })); return; }
		if (f.size > meta.iconMaxFileSizeMb * 1024 * 1024) { setErrors(x => ({ ...x, icon: T("Rophix.Groups:Response.FileTooLarge") })); return; }
		setFile(f);
		setPreview(URL.createObjectURL(f));
	}

	const canBuy = name.trim().length > 0 && !!file && !busy;
	const short = (user.robux || 0) < meta.cost;

	async function create() {
		setBusy(true);
		setErrors({});
		const form = new FormData();
		form.append("name", name.trim());
		form.append("description", description);
		form.append("publicGroup", String(isPublic));
		form.append("files", file);
		try {
			const res = await fetch(apiUrl("groups", "/v1/groups/create"), { method: "POST", credentials: "include", body: form });
			const body = await res.json().catch(() => null);
			if (!res.ok) {
				const err = body && body.errors && body.errors[0];
				const code = err ? err.code : 0;
				if (code === 2 || code === 3) setErrors({ name: code === 3 ? t("Message.NameTaken") : t("Message.InvalidName") });
				else if (code >= 12 && code <= 14) setErrors({ icon: err.message });
				else if (code === 29) setErrors({ description: err.message });
				else flash(code === 8 ? t("Message.InsufficientFunds") : (err && err.message) || t("Message.DefaultError"), "warning");
				setConfirm(false);
				setBusy(false);
				return;
			}
			refresh && refresh();
			window.location.href = groupUrl(body);
		} catch (e) {
			flash(t("Message.DefaultError"), "warning");
			setConfirm(false);
			setBusy(false);
		}
	}

	return (
		<div id="create-group-web-app" className="group-page">
			<SystemFeedback alert={alert} />
			<div className="section create-group">
				<div className="container-header"><h1>{t("Label.CreateGroup")}</h1></div>
				<div className="section-content create-group-content">
					<div className={"form-group" + (errors.name ? " form-has-error" : "")}>
						<label className="text-label" htmlFor="group-name">{t("Label.CreateGroupName")}</label>
						<input id="group-name" type="text" className="form-control input-field" value={name} maxLength={meta.nameMaxLength}
							disabled={busy} onChange={e => { setName(e.target.value); setErrors(x => ({ ...x, name: "" })); }} />
						<p className="form-control-label">{errors.name || (name.length + "/" + meta.nameMaxLength)}</p>
					</div>
					<div className={"form-group" + (errors.description ? " form-has-error" : "")}>
						<label className="text-label" htmlFor="group-description">{t("Label.CreateGroupDescription")}</label>
						<textarea id="group-description" className="form-control input-field" rows="6" value={description} maxLength={meta.descriptionMaxLength}
							disabled={busy} onChange={e => setDescription(e.target.value)} />
						<p className="form-control-label">{errors.description || (description.length + "/" + meta.descriptionMaxLength)}</p>
					</div>
					<div className={"form-group" + (errors.icon ? " form-has-error" : "")}>
						<label className="text-label">{t("Label.CreateGroupEmblem")}</label>
						<div className="create-group-emblem">
							<div className="emblem-preview">{preview ? <img src={preview} alt="" /> : <span className="icon-placeholder-group" />}</div>
							<div>
								<input ref={fileRef} type="file" accept=".png,.jpg,.jpeg,.bmp,image/png,image/jpeg,image/bmp" disabled={busy} onChange={pickFile} />
							</div>
						</div>
						{errors.icon && <p className="form-control-label">{errors.icon}</p>}
					</div>
					<div className="form-group">
						<label className="text-label">{t("Heading.JoinRequirements")}</label>
						<div className="radio">
							<input type="radio" id="anyone-can-join" name="join" checked={isPublic} disabled={busy} onChange={() => setIsPublic(true)} />
							<label htmlFor="anyone-can-join">{t("Label.AnyoneCanJoin")}</label>
						</div>
						<div className="radio">
							<input type="radio" id="manual-approval" name="join" checked={!isPublic} disabled={busy} onChange={() => setIsPublic(false)} />
							<label htmlFor="manual-approval">{t("Label.ManualApproval")}</label>
						</div>
					</div>
					<div className="create-group-footer border-top">
						<div className="create-group-fee">
							<span className="text-label">{t("Label.CreateGroupFee")}</span>
							<span className="icon-robux-16x16" /><span className="text-robux">{meta.cost}</span>
						</div>
						<div className="create-group-buttons">
							<a className="btn-control-md" href="/my/groups">{t("Action.Cancel")}</a>
							<button type="button" className="btn-primary-md" disabled={!canBuy} onClick={() => (short ? flash(t("Message.InsufficientFunds"), "warning") : setConfirm(true))}>
								<span className="icon-robux-white-16x16" /> {meta.cost}
							</button>
						</div>
					</div>
				</div>
			</div>

			{confirm && (
				<GroupModal title={t("Heading.GroupPurchase")} onClose={() => !busy && setConfirm(false)} buttons={busy ? (
					<span className="spinner spinner-default modal-processing" />
				) : (
					<>
						<a id="confirm-btn" className="modal-button btn-primary-md" onClick={create}>{t("Action.Purchase")}</a>
						<a id="decline-btn" className="modal-button btn-control-md" onClick={() => setConfirm(false)}>{t("Action.Cancel")}</a>
					</>
				)}>
					<div className="modal-message purchase-body">
						{t("Description.PurchaseBodyAmount", { amount: "" }).replace(/\?$/, "").trim()}{" "}
						<span className="icon-robux-16x16" /><span className="text-robux">{meta.cost}</span>?
					</div>
				</GroupModal>
			)}
		</div>
	);
}
