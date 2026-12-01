import React, { useCallback, useEffect, useState } from "react";
import { useParams, useHistory, useLocation } from "react-router-dom";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import { Robux, TradeCard, sideValue, IconRemove, IconChevron } from "./shared";
import "../../styles/pages/trades.css";

import { T, SITE_NAME } from "../../i18n";

const PAGE = 10;

const TYPE_NAMES = { 8: "Hats", 41: "Hair", 42: "Face Accessories", 43: "Neck", 44: "Shoulder", 45: "Front", 46: "Back", 47: "Waist", 18: "Faces", 19: "Gear", 17: "Heads" };

function useCollectibles(api, userId) {
	const [items, setItems] = useState(null);
	useEffect(() => {
		if (!userId) return;
		let dead = false;
		(async () => {
			let all = [];
			let cursor = "";
			for (let i = 0; i < 10; i++) {
				const r = await api("inventory", "/v1/users/" + userId + "/assets/collectibles?limit=100&sortOrder=Desc" + (cursor ? "&cursor=" + cursor : "")).catch(() => null);
				if (!r) break;
				all = all.concat(r.data);
				if (!r.nextPageCursor) break;
				cursor = r.nextPageCursor;
			}
			const details = {};
			const ids = [...new Set(all.map(a => a.assetId))];
			for (let i = 0; i < ids.length; i += 100) {
				const d = await api("catalog", "/v1/catalog/items/details", "POST", { items: ids.slice(i, i + 100).map(id => ({ itemType: "Asset", id })) }).catch(() => null);
				((d && d.data) || []).forEach(x => { details[x.id] = x; });
			}
			const list = all.map(a => ({
				id: a.userAssetId, assetId: a.assetId, name: a.name, recentAveragePrice: a.recentAveragePrice, assetType: details[a.assetId] ? details[a.assetId].assetType : 0,
				serialNumber: details[a.assetId] && details[a.assetId].itemRestrictions.indexOf("LimitedUnique") !== -1 ? a.serialNumber : null
			}));
			if (!dead) setItems(list);
		})();
		return () => { dead = true; };
	}, [userId]);
	return items;
}

function InventoryPane({ title, items, picked, onPick, full }) {
	const [page, setPage] = useState(0);
	const [kind, setKind] = useState(0);
	const [dd, setDd] = useState(false);
	const kinds = items ? Array.from(new Set(items.map(a => a.assetType))).filter(k => TYPE_NAMES[k]).sort((x, y) => TYPE_NAMES[x].localeCompare(TYPE_NAMES[y])) : [];
	const list = items ? items.filter(a => !kind || a.assetType === kind) : [];
	const pages = Math.max(1, Math.ceil(list.length / PAGE));
	const shown = list.slice(page * PAGE, page * PAGE + PAGE);
	const pick = k => { setKind(k); setPage(0); setDd(false); };
	return (
		<div className="tr-inventory">
			<div className="tr-inventory-head">
				<h2 className="text-overflow">{title}</h2>
				<div className={"input-group-btn tr-filter" + (dd ? " open" : "")}>
					<button type="button" className="input-dropdown-btn" onClick={() => setDd(!dd)}>
						<span className="rbx-selection-label">{kind ? TYPE_NAMES[kind] : T("Feature.Trades:Label.AllAccessories")}</span>
						<span className="icon-down-16x16" />
					</button>
					<ul className="dropdown-menu" role="menu">
						<li><a onClick={() => pick(0)}>{T("Feature.Trades:Label.AllAccessories")}</a></li>
						{kinds.map(k => <li key={k}><a onClick={() => pick(k)}>{TYPE_NAMES[k]}</a></li>)}
					</ul>
				</div>
			</div>
			{items === null && <span className="spinner spinner-default" />}
			{items && list.length === 0 && <div className="tr-empty text-secondary">{T("Rophix.Trades:Label.NoTradableItems")}</div>}
			{list.length > 0 && (
				<ul className="tr-cards tr-inventory-cards">
					{shown.map(a => {
						const on = picked.some(p => p.id === a.id);
						return <TradeCard key={a.id} asset={a} selected={on} disabled={!on && full} onClick={() => onPick(a)} />;
					})}
				</ul>
			)}
			{list.length > 0 && (
				<div className="tr-pager">
					<button type="button" className="tr-pager-btn" disabled={page === 0} onClick={() => setPage(page - 1)}><IconChevron left /></button>
					<span>{T("CommonUI.Controls:Label.CurrentPage", { currentPage: page + 1 })}</span>
					<button type="button" className="tr-pager-btn" disabled={page >= pages - 1} onClick={() => setPage(page + 1)}><IconChevron /></button>
				</div>
			)}
		</div>
	);
}

export default function TradeWindow() {
	const { id } = useParams();
	const partnerId = Number(id);
	const location = useLocation();
	const counterId = Number(new URLSearchParams(location.search).get("counter")) || null;
	const history = useHistory();
	const { user } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const api = useCallback((service, path, method, body) => apiCall(apiUrl(service, path), {
		method: method || "GET",
		body: body === undefined ? undefined : JSON.stringify(body)
	}), [apiUrl]);

	const [partner, setPartner] = useState(null);
	const [can, setCan] = useState(null);
	const [meta, setMeta] = useState({ maxItemsPerSide: 4, tradeSystemMaxRobuxPercent: 0.5, tradeSystemRobuxFee: 0.3, minValueRatio: 0.5 });
	const [offer, setOffer] = useState([]);
	const [request, setRequest] = useState([]);
	const [offerRobux, setOfferRobux] = useState("");
	const [requestRobux, setRequestRobux] = useState("");
	const [busy, setBusy] = useState(false);
	const [error, setError] = useState("");

	const mine = useCollectibles(api, user && user.id);
	const theirs = useCollectibles(api, partnerId);

	useEffect(() => {
		document.title = "Trade - " + SITE_NAME;
		api("users", "/v1/users/" + partnerId).then(setPartner).catch(() => setPartner(false));
		api("trades", "/v1/users/" + partnerId + "/can-trade-with").then(setCan).catch(() => setCan({ canTrade: false, status: "Unknown" }));
		api("trades", "/v1/trades/metadata").then(setMeta).catch(() => {});
	}, [partnerId]);

	useEffect(() => {
		if (!counterId) return;
		api("trades", "/v1/trades/" + counterId).then(d => {
			setOffer(d.offers[0].userAssets.map(a => ({ ...a })));
			setRequest(d.offers[1].userAssets.map(a => ({ ...a })));
			setOfferRobux(d.offers[0].robux ? String(d.offers[0].robux) : "");
			setRequestRobux(d.offers[1].robux ? String(d.offers[1].robux) : "");
		}).catch(() => {});
	}, [counterId]);

	const toggle = (list, setList) => a => {
		setError("");
		if (list.some(p => p.id === a.id)) setList(list.filter(p => p.id !== a.id));
		else if (list.length < meta.maxItemsPerSide) setList(list.concat(a));
	};

	const num = v => Math.max(0, parseInt(v, 10) || 0);
	const maxRobux = items => Math.floor(sideValue(items, 0) * meta.tradeSystemMaxRobuxPercent);
	const afterFee = v => Math.floor(num(v) * (1 - meta.tradeSystemRobuxFee));

	async function send() {
		setBusy(true);
		setError("");
		const body = {
			offers: [
				{ userId: user.id, userAssetIds: offer.map(a => a.id), robux: num(offerRobux) },
				{ userId: partnerId, userAssetIds: request.map(a => a.id), robux: num(requestRobux) }
			]
		};
		try {
			await api("trades", counterId ? "/v1/trades/" + counterId + "/counter" : "/v1/trades/send", "POST", body);
			window.dispatchEvent(new Event("rophix:trades"));
			history.push("/trades#!/outbound");
		} catch (e) {
			setError((e && e.message) || T("Rophix.Trades:Label.AnErrorOccurredWhileSendingThis"));
		}
		setBusy(false);
	}

	if (!user) return null;
	if (partner === false) return <div className="trades-page tr-window"><div className="tr-empty text-secondary">{T("Rophix.Inventory:Label.ThisUserDoesNotExist")}</div></div>;

	const blocked = can && !can.canTrade;
	const ready = offer.length > 0 && request.length > 0 && !busy && !blocked;
	const partnerName = partner ? partner.displayName || partner.name : "";

	function Side({ label, items, setItems, robux, setRobux, cap, fee }) {
		return (
			<div className="tr-side">
				<h2>{label}</h2>
				<ul className="tr-slots">
					{items.map(a => (
						<li key={a.id} className="tr-slot filled">
							<span className="tr-slot-thumb"><Thumb kind="asset" id={a.assetId} size="150x150" alt={a.name} /></span>
							<div className="tr-slot-text">
								<div className="tr-slot-name text-overflow" title={a.name}>{a.name}</div>
								<Robux amount={a.recentAveragePrice} />
							</div>
							<button type="button" className="tr-slot-remove" title={T("CommonUI.Controls:Action.Remove")} onClick={() => toggle(items, setItems)(a)}><IconRemove /></button>
						</li>
					))}
					{Array.from({ length: Math.max(0, meta.maxItemsPerSide - items.length) }).map((_, i) => (
						<li key={"e" + i} className={"tr-slot" + (i === 0 ? " next" : "")} />
					))}
				</ul>
				<div className="tr-robux-input">
					<span className="icon-robux-gray-16x16" />
					<input type="text" inputMode="numeric" value={robux} placeholder={T("Feature.Trades:Label.PlusRobuxAmount")} title={T("Feature.Catalog:Label.Filter.PriceMax") + " " + cap.toLocaleString("en-US")}
						onChange={e => { setError(""); const v = e.target.value.replace(/[^0-9]/g, ""); setRobux(v === "" ? "" : String(Math.min(cap, num(v)))); }} />
				</div>
				{fee && num(robux) > 0 && <div className="tr-fee"><span>{T("Rophix.Trades:Label.After")} {Math.round(meta.tradeSystemRobuxFee * 100)}{T("Rophix.Trades:Label.Fee")}</span><Robux amount={afterFee(robux)} gray /></div>}
				<div className="tr-total"><span>{T("Feature.Trades:Label.TotalValue")}</span><Robux amount={sideValue(items, fee ? afterFee(robux) : num(robux))} /></div>
			</div>
		);
	}

	return (
		<div className="trades-page tr-window">
			<a className="tr-back" href="/trades"><IconChevron left /> {T("Feature.Trades:Action.BackToTrades")}</a>
			<h1 className="tr-window-title text-overflow">{counterId ? T("Rophix.Trades:Heading.CounterOfferTo", { username: partnerName }) : T("Rophix.Trades:Heading.TradeWithUser", { username: partnerName })}</h1>
			{blocked && (
				<div className="tr-empty text-secondary">
					{can.status === "CannotTradeWithSelf" ? T("Rophix.Trades:Label.YouCanTTradeWithYourself") : T("Rophix.Trades:Label.YouCanTTradeWithThis")}
				</div>
			)}
			{!blocked && (
				<div className="tr-window-body">
					<div className="tr-window-left">
						<InventoryPane title={partnerName ? T("Feature.Trades:Label.TheirInventory", { username: partnerName }) : T("Feature.Item:Action.Inventory")} items={theirs} picked={request} onPick={toggle(request, setRequest)} full={request.length >= meta.maxItemsPerSide} />
						<InventoryPane title={T("Feature.Inventory:Heading.MyInventory")} items={mine} picked={offer} onPick={toggle(offer, setOffer)} full={offer.length >= meta.maxItemsPerSide} />
					</div>
					<div className="tr-window-right">
						{Side({ label: T("Feature.Trades:Label.YourRequest"), items: request, setItems: setRequest, robux: requestRobux, setRobux: setRequestRobux, cap: maxRobux(request), fee: false })}
						{Side({ label: T("Feature.Trades:Label.YourOffer"), items: offer, setItems: setOffer, robux: offerRobux, setRobux: setOfferRobux, cap: maxRobux(offer), fee: true })}
						{error && <p className="text-error tr-error">{error}</p>}
						<button className="btn-primary-md btn-full-width tr-send" disabled={!ready} onClick={send}>{counterId ? T("Rophix.Trades:Label.SendCounter") : T("Feature.Trades:Label.RequestTrade")}</button>
					</div>
				</div>
			)}
		</div>
	);
}
