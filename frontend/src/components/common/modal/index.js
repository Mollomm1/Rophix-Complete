import React, { useLayoutEffect, useRef, useState } from "react";
import ReactDOM from "react-dom";

import { T } from "../../../i18n";
const SCOPES = ["item-page", "settings-page", "avatar-page", "profile-page", "inventory-page", "trades-page", "catalog-page"];

export default function Modal({ title, children, footer, onClose, className, contentId }) {
	const anchor = useRef(null);
	const [scope, setScope] = useState(null);

	useLayoutEffect(() => {
		const found = [];
		for (let e = anchor.current; e; e = e.parentElement)
			for (const c of SCOPES) if (e.classList && e.classList.contains(c) && found.indexOf(c) === -1) found.push(c);
		setScope(found.join(" "));
	}, []);

	return (
		<>
			<span ref={anchor} style={{ display: "none" }} />
			{scope !== null && ReactDOM.createPortal((
				<div className={scope}>
					<div className="modal fade in" role="dialog" style={{ display: "block" }} onClick={onClose}>
						<div className={"modal-dialog " + (className || "")} onClick={e => e.stopPropagation()}>
							<div className="modal-content" id={contentId}>
								<div className="modal-header">
									<button type="button" className="close" onClick={onClose}>
										<span aria-hidden="true"><span className="icon-close" /></span>
										<span className="sr-only">{T("Feature.Chat:Label.Close")}</span>
									</button>
									<h5 className="modal-title">{title}</h5>
								</div>
								<div className="modal-body">{children}</div>
								{footer && <div className="modal-footer">{footer}</div>}
							</div>
						</div>
					</div>
					<div className="modal-backdrop fade in" />
				</div>
			), document.body)}
		</>
	);
}
