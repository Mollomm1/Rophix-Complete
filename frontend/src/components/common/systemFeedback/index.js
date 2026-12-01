import React, { useCallback, useEffect, useRef, useState } from "react";

import { T } from "../../../i18n";
export function useSystemFeedback() {
	const [alert, setAlert] = useState(null);
	const timer = useRef(null);
	const show = useCallback((text, type) => {
		type = type || "success";
		clearTimeout(timer.current);
		setAlert({ type, text });
		if (type !== "loading") timer.current = setTimeout(() => setAlert(null), 3000);
	}, []);
	const clear = useCallback(() => { clearTimeout(timer.current); setAlert(null); }, []);
	useEffect(() => () => clearTimeout(timer.current), []);
	return [alert, show, clear];
}

export default function SystemFeedback({ alert, onClose }) {
	const on = type => (alert && alert.type === type ? " on" : "");
	const text = (type, fallback) => (alert && alert.type === type ? alert.text : fallback);
	return (
		<div className="system-feedback">
			<div className="alert-system-feedback">
				<div className={"alert alert-success" + on("success")}>{text("success", T("Feature.Groups:Label.Success"))}</div>
			</div>
			<div className="alert-system-feedback">
				<div className={"alert alert-warning" + on("warning")}>
					<span className="alert-context">{text("warning", T("Feature.Item:Label.ErrorOccurred"))}</span>
					{onClose && <span className="icon-close-white" onClick={onClose} />}
				</div>
			</div>
			<div className="alert-system-feedback">
				<div className={"alert alert-loading" + on("loading")}>{text("loading", T("CommonUI.Messages:Label.Loading"))}</div>
			</div>
		</div>
	);
}
