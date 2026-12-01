import React, { useEffect, useRef, useState } from "react";
import Thumb from "../../../components/common/thumb";
import { useApi } from "../shared";

import { T } from "../../../i18n";
// outside click closes
export function useOutside(open, close) {
	const ref = useRef(null);
	useEffect(() => {
		if (!open) return;
		const on = e => { if (ref.current && !ref.current.contains(e.target)) close(); };
		document.addEventListener("mousedown", on);
		return () => document.removeEventListener("mousedown", on);
	}, [open]);
	return ref;
}

// input-group-btn group-dropdown
export function GroupDropdown({ label, items, onPick, disabled, className }) {
	const [open, setOpen] = useState(false);
	const ref = useOutside(open, () => setOpen(false));
	return (
		<div ref={ref} className={"input-group-btn group-dropdown " + (className || "") + (open ? " open" : "")}>
			<button type="button" className="input-dropdown-btn" disabled={disabled} title={label} onClick={() => setOpen(!open)}>
				<span className="rbx-selection-label">{label}</span>
				<span className="icon-down-16x16" />
			</button>
			<ul className="dropdown-menu" role="menu">
				{items.map(it => (
					<li key={it.key} className={it.active ? "active" : undefined} title={it.label}>
						<a onClick={() => { setOpen(false); onPick(it); }}>
							<span className="text-overflow">{it.label}</span>
							{it.count > 0 && <span className="role-member-count"> ({it.count})</span>}
						</a>
					</li>
				))}
			</ul>
		</div>
	);
}

// cursor-pagination pager
export function Pager({ page, hasPrev, hasNext, onPrev, onNext, className }) {
	if (!hasPrev && !hasNext) return null;
	return (
		<div className={"pager-holder " + (className || "")}>
			<ul className="pager">
				<li className={"pager-prev" + (hasPrev ? "" : " disabled")}>
					<button type="button" className="pager-btn" disabled={!hasPrev} onClick={onPrev}><span className="icon-left" /></button>
				</li>
				<li className="pager-cur"><span>{page}</span></li>
				<li className={"pager-next" + (hasNext ? "" : " disabled")}>
					<button type="button" className="pager-btn" disabled={!hasNext} onClick={onNext}><span className="icon-right" /></button>
				</li>
			</ul>
		</div>
	);
}

export function useCursorList(fetchPage, deps) {
	const [cursors, setCursors] = useState([""]);
	const [res, setRes] = useState(null);
	const [error, setError] = useState(false);
	const [tick, setTick] = useState(0);
	const cursor = cursors[cursors.length - 1];
	useEffect(() => { setCursors([""]); }, deps);
	useEffect(() => {
		let dead = false;
		setError(false);
		fetchPage(cursor).then(r => { if (!dead) setRes(r); }).catch(() => { if (!dead) { setError(true); setRes({ data: [] }); } });
		return () => { dead = true; };
	}, [cursor, tick].concat(deps));
	return {
		rows: res ? res.data || [] : null,
		busy: res === null,
		error,
		reload: () => setTick(x => x + 1),
		setRows: f => setRes(r => ({ ...r, data: f(r ? r.data || [] : []) })),
		pager: {
			page: cursors.length,
			hasPrev: cursors.length > 1,
			hasNext: !!(res && res.nextPageCursor),
			onPrev: () => setCursors(c => c.slice(0, -1)),
			onNext: () => setCursors(c => c.concat([res.nextPageCursor]))
		}
	};
}

export function MoreMenu({ children }) {
	const [open, setOpen] = useState(false);
	const ref = useOutside(open, () => setOpen(false));
	return (
		<div className="avatar-card-menu group-menu" ref={ref}>
			<button className="btn-generic-more-sm" title={T("CreatorDashboard.Controls:Action.More")} onClick={() => setOpen(!open)}><span className="icon-more" /></button>
			{open && (
				<div className="popover bottom fade in" role="tooltip" style={{ display: "block", top: 24, right: -9, left: "auto" }}>
					<div className="arrow" style={{ left: "auto", right: 16 }} />
					<div className="popover-content" onClick={() => setOpen(false)}>
						<ul className="dropdown-menu" role="menu">{children}</ul>
					</div>
				</div>
			)}
		</div>
	);
}

export function SearchDropdown({ targetType, placeholder, onSelect, error }) {
	const api = useApi();
	const [term, setTerm] = useState("");
	const [results, setResults] = useState([]);
	const [sending, setSending] = useState(false);
	const [open, setOpen] = useState(false);
	const [cursor, setCursor] = useState(-1);
	const ref = useOutside(open, () => setOpen(false));
	const timer = useRef(null);

	function search(q) {
		setTerm(q);
		clearTimeout(timer.current);
		if (q.trim().length < 2) { setResults([]); setOpen(false); return; }
		timer.current = setTimeout(async () => {
			setSending(true);
			setOpen(true);
			try {
				if (targetType === "Group") {
					const r = await api("groups", "/v1/groups/search?keyword=" + encodeURIComponent(q.trim()) + "&limit=10");
					setResults((r.data || []).map(g => ({ id: g.id, name: g.name, isGroup: true })));
				} else {
					const r = await api("users", "/v1/users/search?keyword=" + encodeURIComponent(q.trim()) + "&limit=10");
					setResults((r.data || []).map(u => ({ id: u.id, name: u.name, displayName: u.displayName })));
				}
			} catch (e) { setResults([]); }
			finally { setSending(false); setCursor(-1); }
		}, 250);
	}

	function pick(r) {
		setOpen(false);
		setTerm(r.name);
		onSelect(r);
	}

	return (
		<div ref={ref} className={"form-has-feedback search-dropdown" + (open ? " open" : "") + (error ? " form-has-error" : "")}>
			<input className="input-field form-control" value={term} placeholder={placeholder} autoFocus
				onChange={e => search(e.target.value)}
				onKeyDown={e => {
					if (e.key === "ArrowDown") { e.preventDefault(); setCursor(c => Math.min(results.length - 1, c + 1)); }
					if (e.key === "ArrowUp") { e.preventDefault(); setCursor(c => Math.max(0, c - 1)); }
					if (e.key === "Enter" && results[cursor < 0 ? 0 : cursor]) pick(results[cursor < 0 ? 0 : cursor]);
				}} />
			<ul className="dropdown-menu search-results-dropdown-menu" role="menu" style={{ display: open ? "block" : "none" }}>
				{sending && <li className="search-result-loading"><div className="spinner spinner-sm" /></li>}
				{!sending && results.map((r, i) => (
					<li key={r.id} className={"search-result" + (i === cursor ? " active" : "")}>
						<a className="search-result-format" onClick={() => pick(r)}>
							<span className="search-result-icon thumbnail-2d-container"><Thumb kind={r.isGroup ? "group" : "headshot"} id={r.id} size="48x48" alt="" /></span>
							<div className="search-result-name text-overflow">{r.isGroup ? r.name : r.displayName + " @" + r.name}</div>
						</a>
					</li>
				))}
			</ul>
			{error && <p className="form-control-label">{error}</p>}
		</div>
	);
}
