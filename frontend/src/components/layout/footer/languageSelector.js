import React, { useEffect, useRef, useState } from "react";
import { LOCALES, getLocale, setLocale } from "../../../i18n";
import { apiCall, useAuthStore } from "../../../stores/AuthStore";
import { useConfigStore } from "../../../stores/ConfigStore";

export default function LanguageSelector() {
	const { user } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const [open, setOpen] = useState(false);
	const ref = useRef(null);
	const cur = getLocale();

	useEffect(() => {
		if (!open) return undefined;
		const close = e => { if (ref.current && !ref.current.contains(e.target)) setOpen(false); };
		document.addEventListener("click", close);
		return () => document.removeEventListener("click", close);
	}, [open]);

	const persist = code => user
		? apiCall(apiUrl("locale", "/v1/locales/set-user-supported-locale"), { method: "POST", body: JSON.stringify({ supportedLocaleCode: code }) }).catch(() => null)
		: null;

	return (
		<div className="language-selector-wrapper" ref={ref}>
			<div className={"input-group-btn" + (open ? " open" : "")}>
				<button type="button" className="input-dropdown-btn" onClick={() => setOpen(!open)}>
					<span className="icon-globe" />
					<span className="rbx-selection-label">{cur.name}</span>
					<span className="icon-down-16x16" />
				</button>
				{open && (
					<ul className="dropdown-menu" role="menu" style={{ display: "block" }}>
						{LOCALES.map(l => (
							<li key={l.code} className={l.code === cur.code ? "active" : ""}>
								<a onClick={() => { setOpen(false); if (l.code !== cur.code) setLocale(l.code, persist); }}>{l.name}</a>
							</li>
						))}
					</ul>
				)}
			</div>
		</div>
	);
}
