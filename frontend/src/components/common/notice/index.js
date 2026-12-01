import React, { useEffect, useState } from "react";
import Modal from "../modal";

import { T } from "../../../i18n";
export function showNotice(notice) {
	window.dispatchEvent(new CustomEvent("rophix:notice", { detail: notice }));
}

export function NoticeHost() {
	const [notice, setNotice] = useState(null);
	useEffect(() => {
		const on = e => setNotice(e.detail);
		window.addEventListener("rophix:notice", on);
		return () => window.removeEventListener("rophix:notice", on);
	}, []);
	if (!notice) return null;
	return (
		<Modal
			title={notice.title || T("Rophix.Common:Label.Notice")}
			className="modal-window"
			onClose={() => setNotice(null)}
			footer={<div className="modal-buttons"><button type="button" className="btn-control-md modal-button" onClick={() => setNotice(null)}>{T("CommonUI.Controls:Action.OK")}</button></div>}
		>
			<p className="modal-body-text">{notice.body}</p>
		</Modal>
	);
}
