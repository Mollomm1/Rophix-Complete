import React, { useEffect, useRef, useState } from "react";

export default function Dropdown({ label, items, onPick, className, buttonClass }) {
	const [open, setOpen] = useState(false);
	const ref = useRef(null);

	useEffect(() => {
		if (!open) return;
		const close = e => { if (ref.current && !ref.current.contains(e.target)) setOpen(false); };
		document.addEventListener("mousedown", close);
		return () => document.removeEventListener("mousedown", close);
	}, [open]);

	return (
		<div ref={ref} className={"input-group-btn " + (className || "") + (open ? " open" : "")}>
			<button type="button" className={buttonClass || "input-dropdown-btn"} aria-haspopup="true" aria-expanded={open} onClick={() => setOpen(!open)}>
				<span className="text-overflow rbx-selection-label">{label}</span>
				<span className="icon-down-16x16" />
			</button>
			<ul className="dropdown-menu" role="menu">
				{items.map(it => (
					<li key={it.key} className={it.active ? "active" : undefined}>
						<a className="text-overflow" title={it.label} onClick={() => { setOpen(false); onPick(it); }}>{it.label}</a>
					</li>
				))}
			</ul>
		</div>
	);
}
