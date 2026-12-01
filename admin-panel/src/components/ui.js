import React, { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from "react";
import { api, thumbUrl } from "../api";
import { t, num, time } from "../i18n";

// --- signed in admin

export const MeCtx = createContext(null);
export const useMe = () => useContext(MeCtx);
export function useCan() {
	const me = useMe();
	return useCallback(p => !!me && me.permissions.indexOf(p) !== -1, [me]);
}

// --- feedback bar under the page title (replaces toasts and alert())

const FlashCtx = createContext({ flash: () => { }, msg: null, clear: () => { } });
export const useFlash = () => useContext(FlashCtx).flash;

export function FlashProvider({ children }) {
	const [msg, setMsg] = useState(null);
	const flash = useCallback((text, kind) => setMsg({ text, kind: kind || "ok", at: new Date(), n: Math.random() }), []);
	const clear = useCallback(() => setMsg(null), []);
	return <FlashCtx.Provider value={{ flash, msg, clear }}>{children}</FlashCtx.Provider>;
}

export function FlashBar() {
	const { msg, clear } = useContext(FlashCtx);
	useEffect(() => {
		if (!msg || msg.kind === "err") return;
		const id = setTimeout(clear, 8000);
		return () => clearTimeout(id);
	}, [msg]);
	if (!msg) return null;
	return (
		<div className={"flash flash-" + msg.kind} role={msg.kind === "err" ? "alert" : "status"}>
			<span className="flash-icon" aria-hidden="true" />
			<span className="flash-text">{msg.text}</span>
			<span className="flash-time">{time(msg.at)}</span>
			<button type="button" className="flash-x" onClick={clear} aria-label={t("Dismiss")} title={t("Dismiss")} />
		</div>
	);
}

export function Notice({ kind, children }) {
	return <div className={"flash flash-" + (kind || "info") + " flash-static"}><span className="flash-icon" aria-hidden="true" /><span className="flash-text">{children}</span></div>;
}

// --- page frame

export function PageHead({ crumbs, title, children, sub }) {
	return (
		<div className="page-head">
			{crumbs && crumbs.length > 0 && (
				<nav className="crumbs" aria-label={t("Location")}>
					{crumbs.map((c, i) => {
						const last = i === crumbs.length - 1;
						return (
							<span key={i} className="crumb">
								{c.href && !last ? <a href={c.href}>{c.label}</a> : <span className="crumb-here">{c.label}</span>}
							</span>
						);
					})}
				</nav>
			)}
			<div className="page-title">
				<div className="page-title-text">
					<h1>{title}</h1>
					{sub && <div className="page-sub">{sub}</div>}
				</div>
				{children && <div className="page-actions">{children}</div>}
			</div>
			<FlashBar />
		</div>
	);
}

export function Box({ title, children, right, flush, className }) {
	return (
		<section className={"box" + (className ? " " + className : "")}>
			{title && <div className="box-head"><h2>{title}</h2>{right && <div className="box-right">{right}</div>}</div>}
			<div className={flush ? "box-body flush" : "box-body"}>{children}</div>
		</section>
	);
}

export function Cols({ children, wide }) {
	return <div className={"cols" + (wide ? " cols-wide" : "")}>{children}</div>;
}
export const Col = ({ children, narrow }) => <div className={"col" + (narrow ? " col-narrow" : "")}>{children}</div>;

export function KV({ rows }) {
	return (
		<table className="kv">
			<tbody>
				{rows.filter(Boolean).map(([k, v], i) => <tr key={i}><th scope="row">{k}</th><td>{v === null || v === undefined || v === "" ? <span className="muted">-</span> : v}</td></tr>)}
			</tbody>
		</table>
	);
}

// form laid out as label | control rows
export function Form({ onSubmit, children, foot }) {
	return (
		<form onSubmit={e => { e.preventDefault(); if (onSubmit) onSubmit(); }}>
			<table className="form"><tbody>{children}</tbody></table>
			{foot && <div className="form-foot">{foot}</div>}
		</form>
	);
}

let fieldSeq = 0;
export function Row({ label, children, hint, htmlFor }) {
	return (
		<tr>
			<th scope="row">{label && <label htmlFor={htmlFor}>{label}</label>}</th>
			<td>{children}{hint && <div className="hint">{hint}</div>}</td>
		</tr>
	);
}

export function Input({ label, hint, value, onChange, type, size, ...rest }) {
	const id = useMemo(() => "f" + (++fieldSeq), []);
	return (
		<Row label={label} hint={hint} htmlFor={id}>
			<input id={id} className={"input" + (size ? " input-" + size : "")} type={type || "text"} value={value === null || value === undefined ? "" : value}
				onChange={e => onChange(e.target.value)} {...rest} />
		</Row>
	);
}

export function TextArea({ label, hint, value, onChange, rows, mono, ...rest }) {
	const id = useMemo(() => "f" + (++fieldSeq), []);
	return (
		<Row label={label} hint={hint} htmlFor={id}>
			<textarea id={id} className={"input" + (mono ? " mono" : "")} rows={rows || 4} value={value || ""} onChange={e => onChange(e.target.value)} {...rest} />
		</Row>
	);
}

export function Select({ label, hint, value, onChange, options, ...rest }) {
	const id = useMemo(() => "f" + (++fieldSeq), []);
	return (
		<Row label={label} hint={hint} htmlFor={id}>
			<select id={id} className="input input-auto" value={value} onChange={e => onChange(e.target.value)} {...rest}>
				{options.map(o => <option key={o.value} value={o.value}>{o.label}</option>)}
			</select>
		</Row>
	);
}

export function Check({ checked, onChange, children, disabled }) {
	return (
		<label className={"check" + (disabled ? " disabled" : "")}>
			<input type="checkbox" checked={!!checked} disabled={disabled} onChange={e => onChange(e.target.checked)} />
			<span className="check-box" aria-hidden="true" />
			<span className="check-text">{children}</span>
		</label>
	);
}

export function Radio({ name, value, current, onChange, children }) {
	return (
		<label className="check radio">
			<input type="radio" name={name} checked={current === value} onChange={() => onChange(value)} />
			<span className="check-box" aria-hidden="true" />
			<span className="check-text">{children}</span>
		</label>
	);
}

export function Button({ kind, children, busy, ...rest }) {
	return (
		<button type="button" className={"btn" + (kind ? " btn-" + kind : "")} disabled={busy || rest.disabled} {...rest}>
			{children}
		</button>
	);
}

// a render that doesn't exist yet answers 404 and gets made in the background: wait a little, load it again
const THUMB_RETRIES = 12;
export function Thumb({ kind, id, size, px, link, bust }) {
	const [attempt, setAttempt] = useState(0);
	const [waiting, setWaiting] = useState(false);
	const s = px || 30;
	useEffect(() => { setAttempt(0); setWaiting(false); }, [kind, id, size, bust]);
	useEffect(() => {
		if (!waiting || attempt >= THUMB_RETRIES) return;
		const tm = setTimeout(() => { setAttempt(n => n + 1); setWaiting(false); }, Math.min(8000, 1500 + attempt * 1000));
		return () => clearTimeout(tm);
	}, [waiting, attempt]);
	if (!id || waiting) return <span className="thumb thumb-empty" style={{ width: s, height: s }} />;
	const src = thumbUrl(kind, id, size || (kind === "Asset" ? "420x420" : "150x150")) + (bust ? "&rv=" + bust : "");
	const img = <img key={attempt + ":" + (bust || 0)} className="thumb" src={src + (attempt ? "&r=" + attempt : "")} width={s} height={s} alt="" loading="lazy" onError={() => setWaiting(true)} />;
	return link ? <a href={src} target="_blank" rel="noreferrer">{img}</a> : img;
}

// re-render one item: its cached renders are dropped, the button waits until the new render is ready,
// hands the caller a new bust value (so its thumbnail reloads), then stays off for 5 seconds.
// kind: Asset, Bundle, Outfit, Place, Game, User, Group, Badge, GamePass. probe: an image url that answers 200 once rendered
const RERENDER_COOLDOWN = 5;
export function Rerender({ kind, id, probe, onDone }) {
	const can = useCan();
	const flash = useFlash();
	const [phase, setPhase] = useState("idle"); // idle, rendering, cooldown
	const [left, setLeft] = useState(0);
	const alive = useRef(true);
	useEffect(() => () => { alive.current = false; }, []);
	useEffect(() => {
		if (phase !== "cooldown") return;
		if (left <= 0) { setPhase("idle"); return; }
		const tm = setTimeout(() => setLeft(n => n - 1), 1000);
		return () => clearTimeout(tm);
	}, [phase, left]);
	if (!id || !can("thumbnails.manage")) return null;
	const go = async () => {
		setPhase("rendering");
		let ok = false;
		try {
			await api("/system/thumbnails/rerender", { method: "POST", body: { kind, id: Number(id) } });
			// the first request after the drop starts the render, keep asking until the image is there (3 minutes at most)
			for (let i = 0; i < 90 && alive.current; i++) {
				try {
					const r = await fetch(probe + (probe.indexOf("?") === -1 ? "?" : "&") + "rr=" + Date.now(), { credentials: "include", cache: "no-store" });
					if (r.ok && (r.headers.get("Content-Type") || "").indexOf("image/") === 0) { ok = true; break; }
				} catch (e) { /* still rendering or unreachable, ask again */ }
				await new Promise(res => setTimeout(res, 2000));
			}
		} catch (e) {
			if (alive.current) { flash(e.message, "err"); setPhase("idle"); }
			return;
		}
		if (!alive.current) return;
		if (ok) { flash(t("Rendered again.")); if (onDone) onDone(Date.now()); }
		else flash(t("The render is taking too long, it will show up once it is done."), "err");
		setLeft(RERENDER_COOLDOWN);
		setPhase("cooldown");
	};
	const label = phase === "rendering" ? t("Rendering...") : phase === "cooldown" ? t("Re-render ({n})", { n: left }) : t("Re-render");
	return <button type="button" className="btn btn-sm" disabled={phase !== "idle"} onClick={go} title={t("Draw this item's thumbnails again")}>{label}</button>;
}

// state word with a coloured marker; the word carries the meaning, not the colour
export function Status({ kind, children, title }) {
	return <span className={"status status-" + (kind || "grey")} title={title || undefined}>{children}</span>;
}

export function Loading() {
	return <div className="loading" role="status"><span className="spinner" aria-hidden="true" />{t("Loading...")}</div>;
}

export function Empty({ children }) {
	return <div className="empty">{children}</div>;
}

export function ErrorBox({ error, onRetry }) {
	return (
		<div className="empty empty-err">
			{error}
			{onRetry && <> <button type="button" className="btn btn-sm" onClick={onRetry}>{t("Try again")}</button></>}
		</div>
	);
}

// loads on mount / dependency change; reload() refetches without blanking the page
export function useLoad(fn, deps) {
	const [state, setState] = useState({ data: undefined, error: null });
	const seq = useRef(0);
	const run = useCallback((quiet) => {
		const my = ++seq.current;
		if (!quiet) setState(s => ({ data: undefined, error: null }));
		return Promise.resolve().then(fn).then(
			d => { if (my === seq.current) setState({ data: d, error: null }); },
			e => { if (my === seq.current) setState(s => ({ data: quiet ? s.data : null, error: e.message || String(e) })); });
	}, deps);
	useEffect(() => { run(false); }, [run]);
	return [state.data, state.error, () => run(true)];
}

export function Pager({ page, total, size, onPage }) {
	const pages = Math.max(1, Math.ceil((total || 0) / size));
	const from = total ? (page - 1) * size + 1 : 0;
	const to = Math.min(total || 0, page * size);
	return (
		<div className="pager">
			<span className="pager-count">{t("{from}-{to} of {total}", { from: num(from), to: num(to), total: num(total || 0) })}</span>
			{pages > 1 && (
				<span className="pager-links">
					<button type="button" className="btn btn-sm" disabled={page <= 1} onClick={() => onPage(1)}>{t("First")}</button>
					<button type="button" className="btn btn-sm" disabled={page <= 1} onClick={() => onPage(page - 1)}>{t("Previous")}</button>
					<span className="pager-page">{t("Page {page} of {pages}", { page: num(page), pages: num(pages) })}</span>
					<button type="button" className="btn btn-sm" disabled={page >= pages} onClick={() => onPage(page + 1)}>{t("Next")}</button>
					<button type="button" className="btn btn-sm" disabled={page >= pages} onClick={() => onPage(pages)}>{t("Last")}</button>
				</span>
			)}
		</div>
	);
}

// filter row above a table: search box, extra controls, search button
export function Filters({ value, onSearch, placeholder, children }) {
	const [v, setV] = useState(value || "");
	useEffect(() => setV(value || ""), [value]);
	return (
		<form className="filters" role="search" onSubmit={e => { e.preventDefault(); onSearch(v.trim()); }}>
			{onSearch && <input className="input input-search" value={v} placeholder={placeholder} aria-label={placeholder} onChange={e => setV(e.target.value)} />}
			{children}
			{onSearch && <button className="btn" type="submit">{t("Search")}</button>}
			{onSearch && v && <button className="btn btn-link" type="button" onClick={() => { setV(""); onSearch(""); }}>{t("Clear")}</button>}
		</form>
	);
}

// sort what is loaded by clicking a header, again to flip
export function useSort(rows, init) {
	const [s, setS] = useState(init || null);
	const sorted = useMemo(() => {
		if (!rows || !s) return rows;
		const v = r => (r[s.k] === null || r[s.k] === undefined ? "" : r[s.k]);
		return rows.slice().sort((a, b) => {
			const x = v(a), y = v(b);
			const c = typeof x === "number" && typeof y === "number" ? x - y
				: String(x).localeCompare(String(y), undefined, { numeric: true, sensitivity: "base" });
			return c * s.dir;
		});
	}, [rows, s]);
	const th = (k, label, cls) => (
		<th className={(cls ? cls + " " : "") + "sortable" + (s && s.k === k ? (s.dir > 0 ? " sorted-asc" : " sorted-desc") : "")}
			aria-sort={s && s.k === k ? (s.dir > 0 ? "ascending" : "descending") : "none"}>
			<button type="button" onClick={() => setS(o => (o && o.k === k ? { k, dir: -o.dir } : { k, dir: 1 }))}>{label}</button>
		</th>
	);
	return [sorted, th];
}

export const rowOpen = href => e => {
	if (e.target.closest("a, button, input, select, textarea, label")) return;
	window.location.hash = href;
};

export function Tabs({ tabs, active, onChange }) {
	return (
		<div className="tabs" role="tablist">
			{tabs.filter(Boolean).map(x => (
				<button key={x.key} type="button" role="tab" aria-selected={active === x.key}
					className={"tab" + (active === x.key ? " active" : "")} onClick={() => onChange(x.key)}>
					{x.label}{x.count !== undefined && x.count !== null && <span className="tab-count">{num(x.count)}</span>}
				</button>
			))}
		</div>
	);
}

// --- dialogs (never window.confirm/alert/prompt)

export function Modal({ title, onClose, children, foot, wide }) {
	const ref = useRef(null);
	useEffect(() => {
		const prev = document.activeElement;
		const el = ref.current && ref.current.querySelector("[autofocus], input, select, textarea, button.btn");
		if (el) el.focus();
		return () => { if (prev && prev.focus) prev.focus(); };
	}, []);
	return (
		<div className="dlg-backdrop" onMouseDown={onClose}>
			<div className={"dlg" + (wide ? " dlg-wide" : "")} role="dialog" aria-modal="true" aria-label={title} ref={ref}
				onMouseDown={e => e.stopPropagation()} onKeyDown={e => { if (e.key === "Escape") onClose(); }}>
				<div className="dlg-title"><span>{title}</span><button type="button" className="dlg-x" aria-label={t("Close")} onClick={onClose} /></div>
				<div className="dlg-body">{children}</div>
				{foot && <div className="dlg-foot">{foot}</div>}
			</div>
		</div>
	);
}

// const [ask, dialog] = useConfirm(); if (await ask({ title, body, confirmText, danger })) ...; render {dialog}
export function useConfirm() {
	const [req, setReq] = useState(null);
	const ask = useCallback(opts => new Promise(resolve => setReq({ ...opts, resolve })), []);
	const done = ok => { if (req) req.resolve(ok); setReq(null); };
	const dialog = req ? (
		<Modal title={req.title || t("Confirm")} onClose={() => done(false)}
			foot={<>
				<button type="button" className={"btn" + (req.danger ? " btn-danger" : " btn-primary")} autoFocus onClick={() => done(true)}>{req.confirmText || t("OK")}</button>
				<button type="button" className="btn" onClick={() => done(false)}>{t("Cancel")}</button>
			</>}>
			<div className="dlg-message">
				<span className={"dlg-icon" + (req.danger ? " dlg-icon-warn" : " dlg-icon-ask")} aria-hidden="true" />
				<div className="dlg-text">{req.body}</div>
			</div>
		</Modal>
	) : null;
	return [ask, dialog];
}

// run an action with busy state + feedback bar
export function useAction() {
	const flash = useFlash();
	const [busy, setBusy] = useState(false);
	const run = useCallback(async (fn, okText) => {
		setBusy(true);
		try {
			const r = await fn();
			if (okText) flash(typeof okText === "function" ? okText(r) : okText);
			return r;
		} catch (e) {
			flash(e.message, "err");
			return undefined;
		} finally { setBusy(false); }
	}, [flash]);
	return [run, busy];
}

export function Mono({ children }) { return <span className="mono">{children}</span>; }

export function Section({ title, children }) {
	return <div className="section"><h3 className="section-title">{title}</h3>{children}</div>;
}
