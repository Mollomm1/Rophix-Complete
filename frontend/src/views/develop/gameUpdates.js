import React, { useEffect, useLayoutEffect, useRef, useState } from "react";
import ReactDOM from "react-dom";
import { apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import "../../styles/pages/develop/gameUpdates.css";

import { T } from "../../i18n";
const MAX = 60;
const PAGE = 10;
const WEEK = 7 * 24 * 3600 * 1000;
const DEVICES = ["Desktop", "Tablet", "Phone"];

const day = d => d.toLocaleDateString("en-US", { year: "numeric", month: "short", day: "numeric" });
const time = d => d.toLocaleTimeString("en-US", { hour: "numeric", minute: "2-digit" });

function row(m) {
	const views = isNaN(m.impressions) || m.impressions < 0 ? "-" : m.impressions;
	const rate = n => isNaN(m.impressions) || isNaN(n) || n <= 0 || m.impressions <= 0 ? "-" : (n / m.impressions * 100).toFixed(1) + "%";
	return { sent: new Date(m.createdOn), sender: m.creatorName, senderId: m.creatorId, content: m.content, views, playRate: rate(m.plays), unfollowRate: rate(m.unfollows) };
}

function Dialog({ cssClass, title, children, accept, decline, onAccept, onClose }) {
	return ReactDOM.createPortal((
		<div>
			<div className={"modal fade in modal-confirmation " + cssClass} role="dialog" style={{ display: "block" }}>
				<div className="modal-dialog">
					<div className="modal-content">
						<div className="modal-header">
							<button type="button" className="close" onClick={onClose}><span aria-hidden="true"><span className="icon-close" /></span><span className="sr-only">{T("Feature.Chat:Label.Close")}</span></button>
							<h5 className="modal-title">{title}</h5>
						</div>
						<div className="modal-body">
							<div className="modal-top-body"><div className="modal-message">{children}</div></div>
							{(accept || decline) && (
								<div className="modal-btns">
									{accept && <a href="" id="confirm-btn" className="btn-primary-md" onClick={e => { e.preventDefault(); onAccept(); }}><span>{accept}</span></a>}
									{decline && <a href="" id="decline-btn" className="btn-control-md" onClick={e => { e.preventDefault(); onClose(); }}><span>{decline}</span></a>}
								</div>
							)}
						</div>
					</div>
				</div>
			</div>
			<div className="modal-backdrop fade in" />
		</div>
	), document.body);
}

function PreviewPanel({ universeId, name, text, filtered, overflow, panelRef }) {
	const now = new Date();
	return (
		<div className="game-update-preview-panel" ref={panelRef}>
			<div className="preview-error">
				{filtered && <div className="filtered-error" style={{ display: "block" }}><span className="icon-remove" />{T("Rophix.Develop:Label.YourMessageWasBlockedByOur")}</div>}
				{!filtered && overflow && <div className="truncated-warning" style={{ display: "block" }}><span className="truncated-warning-icon"><span className="icon-warning-orange" /></span>{T("Rophix.Develop:Label.YourMessageWillBeTruncated")}</div>}
			</div>
			{DEVICES.map(dev => (
				<div key={dev} className={"device " + dev.toLowerCase() + " playable" + (overflow && overflow[dev] ? " overflow" : "")}>
					<div className="device-name"><span>{dev}</span><span className="truncated-warning-icon"><span className="icon-warning-orange" /></span></div>
					<div className="preview-box">
						<div className="game-icon"><Thumb kind="gameicon" id={universeId} size="150x150" alt="" /></div>
						{dev === "Desktop" ? <div className="play-button"><a className="btn-primary-xs">{T("Common.VisitGame:Label.Play")}</a></div> : <div className="more"><span className="icon-more-gray-vertical" /></div>}
						{dev !== "Phone" && <div className="not-playable-message">{T("Rophix.Develop:Label.NotPlayableOnThisDevice")}</div>}
						<div className="preview-text"><span className="game-name">{name}</span>: <span className="update-message">{text}</span></div>
						<div className="preview-date">{day(now)} | {time(now)}</div>
						{dev === "Phone" && <div className="not-playable-message">{T("Rophix.Develop:Label.NotPlayableOnThisDevice")}</div>}
					</div>
				</div>
			))}
		</div>
	);
}

export default function GameUpdatesTab({ universeId, universeName }) {
	const { apiUrl } = useConfigStore();
	const [text, setText] = useState("");
	const [atLimit, setAtLimit] = useState(false);
	const [touched, setTouched] = useState(false);
	const [history, setHistory] = useState(null);
	const [page, setPage] = useState(1);
	const [bar, setBar] = useState(null);
	const [dialog, setDialog] = useState(null);
	const measureRef = useRef(null);
	const [measureText, setMeasureText] = useState(null);
	const measured = useRef(null);
	const barTimer = useRef(null);
	const api = (path, opts) => apiCall(apiUrl("develop", "/v1/gameUpdateNotifications/" + path), opts);

	useEffect(() => {
		api(String(universeId)).then(r => setHistory((r || []).map(row))).catch(() => setHistory([]));
		return () => clearTimeout(barTimer.current);
	}, [universeId]);

	const last = history && history.length ? history.reduce((a, b) => (b.sent > a ? b.sent : a), history[0].sent) : null;
	const enabled = !last || Date.now() - last.getTime() >= WEEK;

	const counter = !touched ? MAX + " character limit" : text.length === 0 ? MAX + " character limit." : atLimit ? MAX + " character maximum." : text.length + "/" + MAX;

	useLayoutEffect(() => {
		if (measureText === null || !measureRef.current) return;
		const over = {};
		let any = false;
		measureRef.current.querySelectorAll(".device").forEach((d, i) => {
			const p = d.querySelector(".preview-text");
			const o = p.scrollWidth > p.clientWidth || p.scrollHeight > p.clientHeight;
			over[DEVICES[i]] = o;
			any = any || o;
		});
		measured.current.resolve(any ? over : null);
		setMeasureText(null);
	}, [measureText]);
	const measure = t => new Promise(resolve => { measured.current = { resolve }; setMeasureText(t); });

	function showBar(kind, msg) {
		clearTimeout(barTimer.current);
		setBar({ kind, text: msg });
		if (kind === "success") barTimer.current = setTimeout(() => setBar(null), 3000);
	}

	async function filter() {
		return api("filter", { method: "POST", body: JSON.stringify(text.trim()) });
	}

	async function preview() {
		if (!text.trim()) return;
		setBar(null);
		try {
			const r = await filter();
			const overflow = r.isFiltered ? null : await measure(r.filteredGameUpdateText);
			setDialog({ kind: "preview", text: r.filteredGameUpdateText, filtered: r.isFiltered, overflow });
		} catch (e) { showBar("error", T("Rophix.Develop:Label.TextFilterIsNotAvailablePlease")); }
	}

	async function send() {
		if (!text.trim()) return;
		setBar(null);
		try {
			const r = await filter();
			const overflow = r.isFiltered ? null : await measure(r.filteredGameUpdateText);
			setDialog({ kind: "confirm", text: r.filteredGameUpdateText, filtered: r.isFiltered, overflow });
		} catch (e) { showBar("error", T("Rophix.Develop:Label.TextFilterIsNotAvailablePlease")); }
	}

	async function confirm(d) {
		setDialog(null);
		if (d.filtered) return;
		showBar("sending", "Sending...");
		try {
			const m = await api(String(universeId), { method: "POST", body: JSON.stringify(d.text) });
			setHistory(h => [row(m)].concat(h || []));
			setPage(1);
			setText("");
			setTouched(false);
			showBar("success", "Sent");
		} catch (e) {
			showBar("error", (e && e.message) || T("Rophix.Develop:Label.ErrorSendingGameUpdatePleaseTry"));
		}
	}

	const total = history ? history.length : 0;
	const pages = Math.max(1, Math.ceil(total / PAGE));
	const cur = Math.min(page, pages);
	const first = (cur - 1) * PAGE;
	const shown = history ? history.slice(first, first + PAGE) : [];

	return (
		<div className="configure-section">
			<div className="configure-game-update">
				<div className="headline">
					<h2>{T("Rophix.Develop:Label.GameUpdates")}</h2>
					<span className="tooltip-container" title={T("Rophix.Develop:Label.YouCanSendGameUpdateNotifications")}><span className="icon-moreinfo-16x16" /></span>
				</div>
				{bar && (
					<div className={"game-update-sent-message " + bar.kind} style={{ display: "block" }}>
						<a className="close-icon icon-close-white" onClick={() => setBar(null)} />
						<span className="message">{bar.text}</span>
					</div>
				)}
				<div className="game-update-input-container">
					<div className="game-update-messages">
						<div className="last-sent">{!enabled && last ? " " + T("Rophix.Develop:Message.LastGameUpdate", { gameName: universeName, date: day(last) }) : ""}</div>
						<span className="frequency">{T("Rophix.Develop:Label.YouCanOnlySendOneGame")}</span>
					</div>
					<div className="game-update-input-control">
						<textarea className={"form-control game-update-input-text text" + (atLimit ? " limit-reached" : "")} id="game-update-input" maxLength={MAX} disabled={!enabled}
							placeholder={T("Rophix.Develop:Label.TellYourGameSFollowersWhat")} value={text}
							onChange={e => { setText(e.target.value); setTouched(true); if (e.target.value.length < MAX) setAtLimit(false); }}
							onKeyPress={e => { if (e.charCode && text.length >= MAX) setAtLimit(true); }}
							onBlur={() => setAtLimit(false)} />
						<div id="game-update-content-length" className={"game-update-content-length" + (atLimit ? " limit-reached" : "")}>{counter}</div>
						<div className="game-update-buttons">
							<a className="btn-control-sm game-update-button preview-button" disabled={!enabled} onClick={() => enabled && preview()}>{T("Feature.ItemConfiguration:Label.Preview")}</a>
							<a className="btn-secondary-sm game-update-button send-button" disabled={!enabled} onClick={() => enabled && send()}>{T("Feature.Chat:Action.Send")}</a>
						</div>
					</div>
				</div>
				{history === null && <div className="history-spinner spinner spinner-sm" style={{ display: "block" }} />}
				{history && total === 0 && <div className="no-history-data-message" style={{ display: "block" }}>{T("Rophix.Develop:Label.NoGameUpdateHistory")}</div>}
				{history && total > 0 && (
					<div className="game-update-history-container" style={{ display: "block" }}>
						<div className="game-update-history-section-header">
							<span className="section-title">{T("Rophix.Develop:Label.History")}</span>
							<span className="result-index">{T("Rophix.Develop:Label.ResultRange", { from: first + 1, to: first + shown.length, total: total })}</span>
						</div>
						<table className="game-update-history-table">
							<colgroup><col className="col-date" /><col className="col-sender" /><col className="col-message" /></colgroup>
							<colgroup className="col-group-stats"><col className="col-vws" /><col className="col-pr" /><col className="col-ur" /></colgroup>
							<thead>
								<tr>
									<th className="col-date">{T("CommonUI.Controls:Birthdaypicker.Label.Date")}</th>
									<th className="col-sender">{T("Rophix.Develop:Label.Sender")}</th>
									<th className="col-message">{T("Feature.Profile:Action.Message")}</th>
									<th className="col-vws"><span>{T("Feature.Groups:Heading.AnnouncementViews")}</span> <span className="tooltip-container" title={T("Rophix.Develop:Label.ViewsNumberOfPeopleWhoHave")}><span className="icon-moreinfo-16x16" /></span></th>
									<th className="col-pr"><span>{T("Rophix.Develop:Label.PlayRate")}</span> <span className="tooltip-container" title={T("Rophix.Develop:Label.PlayRatePercentageOfPeopleWho")}><span className="icon-moreinfo-16x16" /></span></th>
									<th className="col-ur"><span>{T("Rophix.Develop:Label.UnfollowRate")}</span> <span className="tooltip-container" title={T("Rophix.Develop:Label.UnfollowRatePercentageOfPeopleWho")}><span className="icon-moreinfo-16x16" /></span></th>
								</tr>
							</thead>
							<tbody>
								{shown.map((h, i) => (
									<tr key={first + i}>
										<td className="col-date">{day(h.sent)}<br />{time(h.sent)}</td>
										<td className="col-sender"><a className="text-link" href={"/users/" + h.senderId + "/profile"}><span>{h.sender}</span></a></td>
										<td className="col-message">{h.content}</td>
										<td className="col-vws">{h.views}</td>
										<td className="col-pr">{h.playRate}</td>
										<td className="col-ur">{h.unfollowRate}</td>
									</tr>
								))}
							</tbody>
						</table>
						<div className="game-update-history-pager">
							<a className="pager-link pager-first" disabled={cur <= 1} onClick={() => cur > 1 && setPage(1)}><span className="pager-link-icon" /></a>
							<a className="pager-link pager-prev" disabled={cur <= 1} onClick={() => cur > 1 && setPage(cur - 1)}><span className="pager-link-icon" /></a>
							<span className="pager-index">{T("Rophix.Common:Label.XOfY", { current: cur, total: pages })}</span>
							<a className="pager-link pager-next" disabled={cur >= pages} onClick={() => cur < pages && setPage(cur + 1)}><span className="pager-link-icon" /></a>
							<a className="pager-link pager-last" disabled={cur >= pages} onClick={() => cur < pages && setPage(pages)}><span className="pager-link-icon" /></a>
						</div>
					</div>
				)}
				{/* off screen copy for the truncation check */}
				{measureText !== null && (
					<div className="game-update-preview-container" style={{ display: "block", visibility: "hidden", position: "absolute", left: -10000, top: 0 }}>
						<PreviewPanel universeId={universeId} name={universeName} text={measureText} panelRef={measureRef} />
					</div>
				)}
			</div>
			{dialog && dialog.kind === "preview" && (
				<Dialog cssClass="game-update-preview-modal" title={T("Feature.ItemConfiguration:Label.Preview")} accept={dialog.filtered ? null : T("Feature.Groups:Action.Send")} decline={dialog.filtered ? null : T("Authentication.Login:Action.Cancel")}
					onAccept={() => setDialog({ ...dialog, kind: "confirm" })} onClose={() => setDialog(null)}>
					<div className="game-update-preview-container" style={{ display: "block" }}>
						<PreviewPanel universeId={universeId} name={universeName} text={dialog.text} filtered={dialog.filtered} overflow={dialog.overflow} />
					</div>
				</Dialog>
			)}
			{dialog && dialog.kind === "confirm" && (
				<Dialog cssClass="game-update-send-confirm-modal" accept={dialog.filtered ? T("Feature.Groups:Action.OK") : T("Feature.Groups:Action.Send")} decline={dialog.filtered ? null : T("Authentication.Login:Action.Cancel")}
					onAccept={() => confirm(dialog)} onClose={() => setDialog(null)}>
					{dialog.filtered ? (
						<div className="filtered-confirm">
							<div><h3>{T("Rophix.Develop:Label.FailedToSendGameUpdate")}</h3></div>
							<div className="filtered-error"><span className="icon-remove" />{T("Rophix.Develop:Label.YourMessageWasBlockedByOur")} <a className="preview-link" onClick={() => setDialog({ ...dialog, kind: "preview" })}>{T("Feature.ItemConfiguration:Label.Preview")}</a></div>
						</div>
					) : (
						<div className="send-confirm">
							<div><h3>{T("Rophix.Develop:Label.SendGameUpdate")}</h3></div>
							<div className="confirm-message">{T("Rophix.Develop:Label.YouWillNotBeAbleTo")}</div>
							{dialog.overflow && <div className="truncated-warning" style={{ display: "block" }}><span className="icon-warning-orange" />{T("Rophix.Develop:Label.YourMessageWillBeTruncated")} <a className="preview-link" onClick={() => setDialog({ ...dialog, kind: "preview" })}>{T("Feature.ItemConfiguration:Label.Preview")}</a></div>}
						</div>
					)}
				</Dialog>
			)}
		</div>
	);
}
