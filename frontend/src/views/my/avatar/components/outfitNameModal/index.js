import React, { useState } from "react";
import Modal from "../../../../../components/common/modal";
import { t } from "../../constants";

export default function OutfitNameModal({ title, description, button, initial, onSubmit, onClose }) {
	const [name, setName] = useState(initial || "");
	const [err, setErr] = useState("");
	const [busy, setBusy] = useState(false);

	async function submit(e) {
		if (e) e.preventDefault();
		const n = name.trim();
		if (!n || n.length > 100) { setErr(t("Message.InvalidOutfitName")); return; }
		setBusy(true);
		const msg = await onSubmit(n);
		setBusy(false);
		if (msg) setErr(msg);
	}

	return (
		<Modal
			title={title}
			onClose={onClose}
			footer={(
				<div>
					<button type="button" className="btn-primary-md" disabled={busy} onClick={submit}>{button}</button>
					<button type="button" className="btn-control-md" onClick={onClose}>{t("Action.Cancel")}</button>
				</div>
			)}
		>
			<p>{description}</p>
			<form id="outfit-name-group" className={"form-group" + (err ? " form-has-error" : "")} onSubmit={submit}>
				<input
					className="form-control input-field"
					maxLength={100}
					autoFocus
					placeholder={t("Label.NamePlaceholderOutfit")}
					value={name}
					onChange={e => { setName(e.target.value); setErr(""); }}
				/>
				{err && <p className="form-control-label">{err}</p>}
			</form>
		</Modal>
	);
}
