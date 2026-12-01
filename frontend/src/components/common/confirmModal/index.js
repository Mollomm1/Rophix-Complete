import React from "react";
import Modal from "../modal";
import { T } from "../../../i18n";

export default function ConfirmModal({ title, body, confirmText, cancelText, danger, busy, onConfirm, onClose }) {
	return (
		<Modal
			title={title}
			className="modal-window"
			onClose={onClose}
			footer={(
				<div className="modal-buttons">
					<button type="button" className={(danger ? "btn-alert-md" : "btn-primary-md") + " modal-button"} disabled={busy} onClick={onConfirm}>
						{confirmText || T("CommonUI.Controls:Action.Confirm")}
					</button>
					<button type="button" className="btn-control-md modal-button" onClick={onClose}>{cancelText || T("Authentication.Login:Action.Cancel")}</button>
				</div>
			)}
		>
			<p className="modal-body-text">{body}</p>
		</Modal>
	);
}
