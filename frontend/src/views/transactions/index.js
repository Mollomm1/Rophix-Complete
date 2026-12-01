import React, { useCallback, useEffect, useState } from "react";
import { Redirect } from "react-router-dom";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import Dropdown from "../catalog/components/dropdown";
import { slug } from "../catalog/constants";
import "../../styles/pages/transactions.css";

import { T, SITE_NAME } from "../../i18n";
// "Rophix.Transactions:*"
const TYPES = [
	{ key: "AffiliateSale", has: "HasAffiliateSale", label: "Commissions", verb: "Commission Rophux From" },
	{ key: "CurrencyPurchase", has: "HasCurrencyPurchase", label: "Currency Purchases", verb: "Currency Purchase" },
	{ key: "DevEx", has: "HasDevEx", label: "Developer Exchange", verb: "Cash Out" },
	{ key: "EngagementPayout", has: "HasEngagementPayout", label: "Premium Payouts", verb: "Premium Payout" },
	{ key: "GroupEngagementPayout", has: "HasGroupEngagementPayout", label: "Group Premium Payouts", verb: "Premium Payout from Group" },
	{ key: "GroupPayout", has: "HasGroupPayout", label: "Group Payouts", verb: "Group Payout" },
	{ key: "PendingRobux", has: "HasPendingRobux", label: "Pending Rophux", verb: "Pending Rophux" },
	{ key: "PremiumStipend", has: "HasPremiumStipend", label: "Premium Stipends", verb: "Premium Stipend" },
	{ key: "Purchase", has: "HasPurchase", label: "Purchases", verb: "Purchased" },
	{ key: "Sale", has: "HasSale", label: "Sales of Goods", verb: "Sold" },
	{ key: "TradeRobux", has: "HasTradeRobux", label: "Trades", verb: "Trade" },
	{ key: "CSAdjustment", has: "HasCSAdjustment", label: "Rophix Adjustments", verb: "Rophix Adjustment" },
];
const FRAMES = [
	{ key: "Day", label: "Past Day" },
	{ key: "Week", label: "Past 7 Days" },
	{ key: "Month", label: "Past 30 Days" },
	{ key: "Year", label: "Past Year" },
];
const INCOMING = [
	["PremiumStipend", "premiumStipendsTotal"], ["CurrencyPurchase", "currencyPurchasesTotal"], ["Sale", "salesTotal"],
	["EngagementPayout", "premiumPayoutsTotal"], ["GroupPayout", "groupPayoutsTotal"], ["GroupEngagementPayout", "groupPremiumPayoutsTotal"],
	["AffiliateSale", "affiliateSalesTotal"], ["TradeRobux", "tradeSystemEarningsTotal"],
];
const OUTGOING = [["Purchase", "purchasesTotal"], ["DevEx", "developerExchangeTotal"], ["TradeRobux", "tradeSystemCostsTotal", "Cost of Trades"]];
const PAGE = 10;
// labels/verbs above are the english source (site_en.json Rophix.Transactions), "Rophix.Transactions:*" keeps the namespace
const typeLabel = k => T("Rophix.Transactions:Label.Type." + k);
const typeVerb = k => T("Rophix.Transactions:Label.Verb." + k);
const frameLabel = k => T("Rophix.Transactions:Label.Frame." + k);

function Amount({ amount }) {
	return (
		<span className="amount-display">
			<span>{amount < 0 ? "-" : ""}</span>
			<span className="icon-robux-16x16" />
			<span>{Math.abs(amount || 0).toLocaleString()}</span>
		</span>
	);
}

function SummaryRow({ label, amount, bold }) {
	return (
		<tr>
			<td className={"summary-transaction-label" + (bold ? " font-bold" : "")}>{label}</td>
			<td className={"amount icon-robux-container" + (bold ? " font-bold" : "")}><Amount amount={amount} /></td>
		</tr>
	);
}

function When({ s }) {
	const d = new Date(s);
	if (isNaN(d)) return null;
	return (
		<>
			<div>{d.toLocaleDateString(undefined, { year: "2-digit", month: "2-digit", day: "2-digit" })}</div>
			<div>{d.toLocaleTimeString(undefined, { hour: "numeric", minute: "numeric" })}</div>
		</>
	);
}

function itemUrl(d) {
	if (d.type === "Bundle") return "/bundles/" + d.id + "/" + slug(d.name || "");
	if (d.type === "GamePass") return "/game-pass/" + d.id + "/" + slug(d.name || "");
	if (d.type === "Place" || d.type === "PrivateServer" || d.type === "GameVideo") return "/games/" + d.id + "/" + slug(d.name || "");
	return "/catalog/" + d.id + "/" + slug(d.name || "");
}

export default function Transactions() {
	const { user } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const api = useCallback(path => apiCall(apiUrl("economy", path), { method: "GET" }), [apiUrl]);
	const [has, setHas] = useState(null);
	const [type, setType] = useState("Summary");
	const [frame, setFrame] = useState("Month");
	const [summary, setSummary] = useState(null);
	const [rows, setRows] = useState(null);
	const [cursors, setCursors] = useState([""]); // page stack for prev/next
	const [next, setNext] = useState(null);
	const [names, setNames] = useState({});

	useEffect(() => { document.title = "Transactions - " + SITE_NAME; }, []);

	useEffect(() => {
		if (!user) return;
		api("/v2/users/" + user.id + "/transaction-types").then(setHas).catch(() => setHas({}));
	}, [user && user.id]);

	useEffect(() => {
		if (!user || type !== "Summary") return;
		setSummary(null);
		api("/v2/users/transaction-totals?timeFrame=" + frame + "&transactionType=summary").then(setSummary).catch(() => setSummary({}));
	}, [user && user.id, type, frame]);

	const cursor = cursors[cursors.length - 1];
	useEffect(() => {
		if (!user || type === "Summary") return;
		setRows(null);
		api("/v2/users/transactions?transactionType=" + type + "&limit=" + PAGE + (cursor ? "&cursor=" + cursor : ""))
			.then(r => { setRows(r.data || []); setNext(r.nextPageCursor || null); })
			.catch(() => { setRows([]); setNext(null); });
	}, [user && user.id, type, cursor]);

	useEffect(() => {
		(rows || []).filter(r => r.agent && r.agent.id && !r.agent.name && names[r.agent.type + r.agent.id] == null).forEach(r => {
			const k = r.agent.type + r.agent.id;
			setNames(n => ({ ...n, [k]: "" }));
			const path = r.agent.type === "Group" ? apiUrl("groups", "/v1/groups/" + r.agent.id) : apiUrl("users", "/v1/users/" + r.agent.id);
			apiCall(path, { method: "GET" }).then(u => setNames(n => ({ ...n, [k]: u.name }))).catch(() => {});
		});
	}, [rows]);

	if (!user) return <Redirect to="/login?ReturnUrl=%2Ftransactions" />;

	const used = TYPES.filter(t => has && has[t.has]);
	const label = k => (TYPES.some(t => t.key === k) ? typeLabel(k) : undefined);
	const current = TYPES.find(t => t.key === type);

	function pick(t) { setType(t); setCursors([""]); }

	function describe(r) {
		const vt = TYPES.find(t => t.key === r.transactionType) || current;
		const verb = vt ? typeVerb(vt.key) : "";
		if (!r.details || !r.details.id) return verb;
		return <>{verb} <a className="text-link text-overflow" href={itemUrl(r.details)}>{r.details.name || T("Rophix.Transactions:Label.Item")}</a></>;
	}

	function source(r) {
		if (!r.agent || !r.agent.id) return null;
		const name = r.agent.name || names[r.agent.type + r.agent.id] || "";
		const href = r.agent.type === "Group" ? "/groups/" + r.agent.id : "/users/" + r.agent.id + "/profile";
		return (
			<div className="avatar-card">
				<div className={"avatar avatar-headshot-xs " + (r.agent.type === "Group" ? "group-icon" : "avatar-headshot")}>
					<a className="avatar-card-link" href={href}>
						<span className="thumbnail-2d-container avatar-card-image"><Thumb kind={r.agent.type === "Group" ? "group" : "headshot"} id={r.agent.id} size="48x48" /></span>
					</a>
				</div>
				<div className="avatar-card-caption">
					<a href={href} className="avatar-card-name text-name text-overflow">{name}</a>
				</div>
			</div>
		);
	}

	const s = summary || {};
	const adj = s.csAdjustmentTotal || 0;
	const hasType = k => !!(has && has[(TYPES.find(t => t.key === k) || {}).has]);

	return (
		<div id="transactions-web-app">
			<div className="user-transactions-container">
				<div className="container-header">
					<h1>{T("CommonUI.Features:Label.MyMoney")}</h1>
					<h2 className="transactions-title-with-input">
						<a href={"/users/" + user.id + "/profile"}>{user.username}</a>
						<div className="balance-label icon-robux-container">
							<span>{T("Rophix.Transactions:Label.MyBalance")} <span className="icon-robux-16x16" />{(user.robux || 0).toLocaleString()}</span>
							<a className="btn-growth-md btn-more" href="/upgrades/robux">{T("CommonUI.Controls:Action.BuyRobux")}</a>
						</div>
					</h2>
				</div>

				<div className="dropdown-container container-header">
					<div className="transaction-type-dropdown dropdown-btn">
						<label className="font-caption-header text">{T("Rophix.Transactions:Label.TypeOfTransaction")}</label>
						<Dropdown
							className="dropdown btn-group"
							label={type === "Summary" ? T("Rophix.Transactions:Label.Summary") : label(type)}
							items={[{ key: "Summary", label: T("Rophix.Transactions:Label.Summary"), active: type === "Summary" }].concat(used.map(t => ({ key: t.key, label: typeLabel(t.key), active: type === t.key })))}
							onPick={it => pick(it.key)}
						/>
					</div>
					{type === "Summary" && (
						<div className="transaction-date-dropdown dropdown-btn">
							<label className="font-caption-header text">{T("Rophix.Transactions:Label.DateRange")}</label>
							<Dropdown
								className="dropdown btn-group"
								label={frameLabel(frame)}
								items={FRAMES.map(f => ({ ...f, label: frameLabel(f.key), active: f.key === frame }))}
								onPick={it => setFrame(it.key)}
							/>
						</div>
					)}
				</div>

				{type === "Summary" ? (
					!summary || !has ? <span className="spinner spinner-default" /> : (
						<div className="summary">
							<h2>{T("CommonUI.Controls:Label.Summary")}</h2>
							<table className="table summary">
								<tbody>
									<tr className="border-bottom">
										<th className="incoming-robux-label">{T("Rophix.Transactions:Label.IncomingRobux")}</th>
										<th className="amount">{T("Feature.Groups:Heading.Amount")}</th>
									</tr>
									{INCOMING.filter(([k]) => hasType(k)).map(([k, key]) => <SummaryRow key={key} label={label(k)} amount={s[key]} />)}
									{hasType("CSAdjustment") && adj >= 0 && <SummaryRow label={typeLabel("CSAdjustment")} amount={adj} />}
									<SummaryRow label={T("Rophix.Transactions:Label.Total")} amount={s.incomingRobuxTotal} bold />
								</tbody>
							</table>
							<table className="table summary">
								<tbody>
									<tr className="border-bottom">
										<th className="outgoing-robux-label">{T("Rophix.Transactions:Label.OutgoingRobux")}</th>
										<th className="amount">{T("Feature.Groups:Heading.Amount")}</th>
									</tr>
									{OUTGOING.filter(([k]) => hasType(k)).map(([k, key, name]) => <SummaryRow key={key} label={name ? T("Rophix.Transactions:Label.CostOfTrades") : label(k)} amount={s[key]} />)}
									{hasType("CSAdjustment") && adj < 0 && <SummaryRow label={typeLabel("CSAdjustment")} amount={adj} />}
									<SummaryRow label={T("Rophix.Transactions:Label.Total")} amount={s.outgoingRobuxTotal} bold />
								</tbody>
							</table>
						</div>
					)
				) : rows === null ? <span className="spinner spinner-default" /> : rows.length === 0 ? (
					<div className="section-content-off">{T("Rophix.Transactions:Label.YouHaveNotYetCompletedAny")}</div>
				) : (
					<div className="transactions-container">
						<table className="table table-striped transactions">
							<tbody>
								<tr>
									<th className="date">{T("CommonUI.Controls:Birthdaypicker.Label.Date")}</th>
									<th className="user">{T("Rophix.Transactions:Label.Source")}</th>
									<th className="item">{T("Feature.GameDetails:Heading.Description")}</th>
									<th className="amount">{T("Feature.Groups:Heading.Amount")}</th>
								</tr>
								{rows.map(r => (
									<tr key={r.id} className={r.isPending ? "pending" : undefined}>
										<td className="date"><When s={r.created} /></td>
										<td className="user">{source(r)}</td>
										<td className="item"><span>{describe(r)}</span></td>
										<td className="amount icon-robux-container"><Amount amount={r.currency.amount} /></td>
									</tr>
								))}
							</tbody>
						</table>
						{(cursors.length > 1 || next) && (
							<div className="pager-holder">
								<ul className="pager">
									<li className={"pager-prev" + (cursors.length > 1 ? "" : " disabled")}>
										<button type="button" className="pager-btn" disabled={cursors.length < 2} onClick={() => setCursors(c => c.slice(0, -1))}><span className="icon-left" /></button>
									</li>
									<li className="pager-cur"><span>{cursors.length}</span></li>
									<li className={"pager-next" + (next ? "" : " disabled")}>
										<button type="button" className="pager-btn" disabled={!next} onClick={() => setCursors(c => c.concat([next]))}><span className="icon-right" /></button>
									</li>
								</ul>
							</div>
						)}
					</div>
				)}
			</div>
		</div>
	);
}
