import React, { useCallback, useEffect, useState } from "react";
import { useHistory } from "react-router-dom";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import Modal from "../../components/common/modal";
import { TYPES, Robux, TradeCard, shortDate, statusText, sideValue, openTradeWindow } from "./shared";
import "../../styles/pages/trades.css";

import { T, SITE_NAME } from "../../i18n";
const TYPE_KEYS = { Inbound: "Feature.Trades:Label.TradeStatusInbound", Outbound: "Feature.Trades:Label.TradeStatusOutbound", Completed: "Feature.Trades:Label.TradeStatusCompleted", Inactive: "Feature.Trades:Label.TradeStatusInactive" };
const typeName = t => (TYPE_KEYS[t] ? T(TYPE_KEYS[t]) : t);

export default function Trades() {
	const { user, refresh } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const history = useHistory();
	const api = useCallback((service, path, method, body) => apiCall(apiUrl(service, path), {
		method: method || "GET",
		body: body === undefined ? undefined : JSON.stringify(body)
	}), [apiUrl]);

	const [type, setType] = useState(() => {
		const h = (window.location.hash || "").replace(/^#!?\/?/, "").toLowerCase();
		return TYPES.find(t => t.toLowerCase() === h) || "Inbound";
	});
	const [ddOpen, setDdOpen] = useState(false);
	const [rows, setRows] = useState(null);
	const [cursor, setCursor] = useState(null);
	const [counts, setCounts] = useState({});
	const [selected, setSelected] = useState(null);
	const [detail, setDetail] = useState(null);
	const [busy, setBusy] = useState(false);
	const [confirm, setConfirm] = useState(null);
	const [alert, setAlert] = useState(null);

	const flash = (kind, text) => { setAlert({ kind, text }); setTimeout(() => setAlert(null), 4000); };

	const load = useCallback(async (t, more) => {
		const r = await api("trades", "/v1/trades/" + t + "?limit=25&sortOrder=Desc" + (more ? "&cursor=" + more : "")).catch(() => null);
		const data = (r && r.data) || [];
		setRows(prev => (more ? (prev || []).concat(data) : data));
		setCursor(r ? r.nextPageCursor : null);
		if (!more) setSelected(data[0] ? data[0].id : null);
	}, [api]);

	const loadCounts = useCallback(() => {
		Promise.all(["Inbound", "Outbound"].map(t => api("trades", "/v1/trades/" + t + "/count").catch(() => null)))
			.then(([a, b]) => setCounts({ Inbound: a ? a.count : 0, Outbound: b ? b.count : 0 }));
	}, [api]);

	useEffect(() => {
		document.title = "Trades - " + SITE_NAME;
		const onHash = () => {
			const h = (window.location.hash || "").replace(/^#!?\/?/, "").toLowerCase();
			const t = TYPES.find(x => x.toLowerCase() === h);
			if (t) setType(t);
		};
		window.addEventListener("hashchange", onHash);
		const onMsg = e => {
			if (e.origin !== window.location.origin || !e.data || e.data.type !== "rophix:trade-sent") return;
			window.dispatchEvent(new Event("rophix:trades"));
			if (window.location.hash.toLowerCase() === "#!/outbound") window.location.reload();
			else window.location.hash = "#!/outbound";
		};
		window.addEventListener("message", onMsg);
		return () => { window.removeEventListener("hashchange", onHash); window.removeEventListener("message", onMsg); };
	}, []);

	useEffect(() => {
		if (!user) return;
		setRows(null);
		setDetail(null);
		window.history.replaceState(null, "", "/trades#!/" + type.toLowerCase());
		load(type);
		loadCounts();
	}, [type, user && user.id]);

	useEffect(() => {
		if (!selected) { setDetail(null); return; }
		let dead = false;
		setDetail(null);
		api("trades", "/v1/trades/" + selected).then(d => { if (!dead) setDetail(d); }).catch(() => {});
		return () => { dead = true; };
	}, [selected]);

	async function act(kind) {
		setBusy(true);
		try {
			await api("trades", "/v1/trades/" + detail.id + "/" + kind, "POST", {});
			flash("success", kind === "accept" ? T("Rophix.Trades:Label.TradeAccepted") : T("Rophix.Trades:Label.TradeDeclined"));
			setConfirm(null);
			if (kind === "accept") refresh();
			await load(type);
			loadCounts();
			window.dispatchEvent(new Event("rophix:trades"));
		} catch (e) {
			setConfirm(null);
			flash("warning", (e && e.message) || T("Rophix.Trades:Label.AnErrorOccurredWhileProcessingThis"));
		}
		setBusy(false);
	}

	if (!user) return null;

	const mine = detail ? detail.offers[0] : null;
	const theirs = detail ? detail.offers[1] : null;
	const incoming = detail && detail.isActive && type === "Inbound";
	const outgoing = detail && detail.isActive && type === "Outbound";

	const sections = !detail ? [] : detail.status === "Completed" ? [["Items you received", theirs], ["Items you gave", mine]]
		: detail.isActive ? [["Items you will receive", theirs], ["Items you will give", mine]]
		: [["Items you would have received", theirs], ["Items you would have given", mine]];
	const sub = !detail ? "" : detail.status === "Open" ? "Expires on " + shortDate(detail.expiration) : statusText(detail, type) + " · " + shortDate(detail.created);

	return (
		<div className="trades-page tr-list-page">
			<div className="alert-system-feedback">
				<div className={"alert alert-" + (alert ? alert.kind : "success") + (alert ? " on" : "")}>{alert ? alert.text : ""}</div>
			</div>
			<div className="tr-list-body">
			<div className="tr-list-col">
				<div className="tr-list-head">
					<h1>{T("Feature.Trades:Heading.TradesList")}</h1>
					<div className={"input-group-btn tr-type" + (ddOpen ? " open" : "")}>
						<button type="button" className="input-dropdown-btn" onClick={() => setDdOpen(!ddOpen)}>
							<span className="rbx-selection-label">{typeName(type)}{counts[type] ? " (" + counts[type] + ")" : ""}</span>
							<span className="icon-down-16x16" />
						</button>
						<ul className="dropdown-menu" role="menu">
							{TYPES.map(t => (
								<li key={t}><a onClick={() => { setType(t); setDdOpen(false); }}>{typeName(t)}{counts[t] ? " (" + counts[t] + ")" : ""}</a></li>
							))}
						</ul>
					</div>
				</div>
				<a className="tr-howto" href="https://en.help.roblox.com/hc/en-us/articles/203313340" target="_blank" rel="noopener noreferrer">{T("Feature.Trades:Label.HowToTrade")}</a>
				<div className="tr-rows">
					{rows === null && <span className="spinner spinner-default" />}
					{rows && rows.length === 0 && <div className="tr-empty text-secondary">{T("Rophix.Trades:Message.NoTrades", { type: typeName(type).toLowerCase() })}</div>}
					{rows && rows.length > 0 && (
						<ul className="tr-row-list">
							{rows.map(t => (
								<li key={t.id} className={"tr-row" + (t.id === selected ? " selected" : "")} onClick={() => setSelected(t.id)}>
									<span className="tr-row-avatar"><Thumb kind="headshot" id={t.user.id} size="48x48" alt={t.user.name} /></span>
									<div className="tr-row-text">
										<div className="tr-row-name text-overflow">{t.user.displayName || t.user.name}</div>
										<div className="tr-row-status text-overflow">{statusText(t, type)}</div>
									</div>
									<div className="tr-row-date">{shortDate(t.created)}</div>
								</li>
							))}
						</ul>
					)}
					{cursor && <button className="btn-control-sm btn-full-width tr-more" onClick={() => load(type, cursor)}>{T("Feature.ServerList:Action.LoadMore")}</button>}
				</div>
			</div>

			<div className="tr-detail-col">
				{selected && !detail && <span className="spinner spinner-default" />}
				{detail && (
					<div className="tr-detail">
						<h1 className="tr-detail-title text-overflow">{T("Rophix.Trades:Label.TradeWith")} <a href={"/users/" + detail.user.id + "/profile"}>{detail.user.displayName || detail.user.name}</a></h1>
						<div className="tr-detail-sub">{sub}</div>
						{sections.map(([label, offer], i) => (
							<div key={label} className={"tr-offer" + (i ? " tr-offer-second" : "")}>
								<h2 className="tr-offer-heading">{label}</h2>
								<ul className="tr-cards tr-offer-cards">
									{offer.userAssets.map(a => <TradeCard key={a.id} asset={a} link />)}
								</ul>
								{offer.robux > 0 && <div className="tr-total tr-plus"><span>{T("Rophix.Trades:Label.Robux")}</span><Robux amount={offer.robux} /></div>}
								<div className="tr-total"><span>{T("Feature.Trades:Label.TotalValue")}</span><Robux amount={sideValue(offer.userAssets, offer.robux)} /></div>
							</div>
						))}
						{(incoming || outgoing) && (
							<div className="tr-actions">
								{incoming && <button className="btn-primary-md" disabled={busy} onClick={() => setConfirm("accept")}>{T("CommonUI.Controls:Action.Accept")}</button>}
								{incoming && <button className="btn-control-md" disabled={busy} onClick={() => openTradeWindow(detail.user.id, detail.id)}>{T("Feature.Trades:Action.CounterTrade")}</button>}
								<button className="btn-control-md" disabled={busy} onClick={() => setConfirm("decline")}>{incoming ? T("CommonUI.Controls:Action.Decline") : T("Authentication.Login:Action.Cancel")}</button>
							</div>
						)}
					</div>
				)}
			</div>
			</div>

			{confirm && (
				<Modal
					title={confirm === "accept" ? T("Rophix.Trades:Label.AcceptTrade") : incoming ? T("Rophix.Trades:Label.DeclineTrade") : T("Rophix.Trades:Label.CancelTrade")}
					className="modal-window"
					onClose={() => setConfirm(null)}
					footer={(
						<div className="modal-buttons">
							<button className={(confirm === "accept" ? "btn-primary-md" : "btn-alert-md") + " modal-button"} disabled={busy} onClick={() => act(confirm)}>
								{confirm === "accept" ? T("Feature.Trades:Action.AcceptTrade") : incoming ? T("CommonUI.Controls:Action.Decline") : T("Rophix.Trades:Label.CancelTrade")}
							</button>
							<button className="btn-control-md modal-button" onClick={() => setConfirm(null)}>{T("Feature.Chat:Label.Close")}</button>
						</div>
					)}
				>
					<div className="modal-message">
						{confirm === "accept"
							? (mine.robux > 0 ? T("Rophix.Trades:Description.AcceptTradeRobux", { count: mine.userAssets.length, robux: <Robux amount={mine.robux} /> }) : T("Rophix.Trades:Description.AcceptTrade", { count: mine.userAssets.length }))
							: incoming ? T("Feature.Trades:Message.DeclineTrade") : T("Rophix.Trades:Label.AreYouSureYouWantTo2")}
					</div>
				</Modal>
			)}
		</div>
	);
}
