import React, { useEffect, useRef, useState } from "react";
import { T } from "../../../i18n";
import "./siteWarning.css";

const AGREED = "rophix.warningAgreed";
const HIDDEN = "rophix.warningHidden"; // do not show again
const CLOSED = "rophix.warningClosed"; // closed for this session

function get(store, key) {
	try { return window[store].getItem(key) === "1"; } catch (e) { return false; }
}
function set(store, key) {
	try { window[store].setItem(key, "1"); } catch (e) { /* private mode: it shows again next time */ }
}

const bold = text => <b>{text}</b>;

function XpWarningIcon() {
	return (
		<svg viewBox="0 0 32 32" aria-hidden="true">
			<defs>
				<linearGradient id="rvWarnFill" x1="0" y1="0" x2="0" y2="1">
					<stop offset="0" stopColor="#FFF7B0" />
					<stop offset="0.45" stopColor="#FFDD2E" />
					<stop offset="1" stopColor="#F0A800" />
				</linearGradient>
			</defs>
			<path d="M16 2.5c.9 0 1.6.5 2.1 1.3l12.6 22.4c.9 1.6-.2 3.3-2 3.3H3.3c-1.8 0-2.9-1.7-2-3.3L13.9 3.8c.5-.8 1.2-1.3 2.1-1.3z" fill="#9C6A00" />
			<path d="M16 4.3c.4 0 .7.2.9.6l12.3 21.8c.4.7-.1 1.5-.9 1.5H3.7c-.8 0-1.3-.8-.9-1.5L15.1 4.9c.2-.4.5-.6.9-.6z" fill="url(#rvWarnFill)" />
			<path d="M14.3 10.5h3.4l-.7 9.8h-2z" fill="#1A1A1A" />
			<circle cx="16" cy="24" r="1.9" fill="#1A1A1A" />
		</svg>
	);
}

function offsetFor(h) {
	return h
		? "body{padding-top:" + h + "px!important}" +
		".navbar-fixed-top,.rbx-header{top:" + h + "px!important}" +
		".rbx-left-col{margin-top:" + h + "px}"
		: "";
}

export default function SiteWarning() {
	const [agreed, setAgreed] = useState(() => get("localStorage", AGREED));
	const [strip, setStrip] = useState(() => !get("localStorage", HIDDEN) && !get("sessionStorage", CLOSED));
	const ref = useRef(null);

	useEffect(() => {
		const style = document.createElement("style");
		style.id = "rophix-warning-offset";
		document.head.appendChild(style);
		function fit() { style.textContent = offsetFor(strip && ref.current ? ref.current.offsetHeight : 0); }
		fit();
		window.addEventListener("resize", fit);
		return () => {
			window.removeEventListener("resize", fit);
			if (style.parentNode) style.parentNode.removeChild(style);
		};
	}, [strip]);

	useEffect(() => {
		if (agreed) return;
		function onKey(e) {
			if (e.key === "Escape" || e.key === "Esc" || e.key === "Enter") { e.preventDefault(); accept(); }
		}
		document.addEventListener("keydown", onKey);
		return () => document.removeEventListener("keydown", onKey);
	}, [agreed]);

	function accept() {
		set("localStorage", AGREED);
		setAgreed(true);
	}

	return (
		<>
			{strip && (
				<div id="rophix-warning-strip" ref={ref} role="note">
					<table cellSpacing="0" cellPadding="0"><tbody><tr>
						<td className="rv-ico"><span className="rv-tri" aria-hidden="true"><i /><em>!</em></span></td>
						<td><b>{T("Rophix.SiteWarning:Label.NotAffiliated")}</b> {T("Rophix.SiteWarning:Label.StripText", { startBold: bold })}</td>
						<td className="rv-x">
							<input type="button" value={T("Rophix.SiteWarning:Action.Close")} onClick={() => { set("sessionStorage", CLOSED); setStrip(false); }} />
							<input type="button" value={T("Rophix.SiteWarning:Action.DoNotShowAgain")} onClick={() => { set("localStorage", HIDDEN); setStrip(false); }} />
						</td>
					</tr></tbody></table>
				</div>
			)}
			{!agreed && (
				<div id="rophix-warning-gate" role="dialog" aria-modal="true" aria-labelledby="rophix-warning-title">
					<div className="rv-win">
						<div className="rv-title">
							<span>{T("Rophix.SiteWarning:Heading.ImportantNotice")}</span>
							<button type="button" className="rv-tbtn" aria-label={T("Rophix.SiteWarning:Action.Close")} onClick={accept}>&#215;</button>
						</div>
						<div className="rv-body">
							<table cellSpacing="0" cellPadding="0"><tbody><tr>
								<td className="rv-icon"><XpWarningIcon /></td>
								<td>
									<h1 id="rophix-warning-title">{T("Rophix.SiteWarning:Heading.NotAffiliated")}</h1>
									<p>{T("Rophix.SiteWarning:Description.Entering", { startBold: bold })}</p>
									<p>{T("Rophix.SiteWarning:Description.NotPhishing", { startBold: bold })}</p>
									<p className="rv-fine">{T("Rophix.SiteWarning:Description.Trademark")}</p>
								</td>
							</tr></tbody></table>
							<div className="rv-foot"><button type="button" className="rv-ok" autoFocus onClick={accept}>{T("Rophix.SiteWarning:Action.Understand")}</button></div>
						</div>
					</div>
				</div>
			)}
		</>
	);
}
