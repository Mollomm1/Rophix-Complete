import React from "react";
import Thumb from "../../components/common/thumb";
import { slug } from "../catalog/constants";

import { T } from "../../i18n";

export const TYPES = ["Inbound", "Outbound", "Completed", "Inactive"];

export function openTradeWindow(userId, counterId) {
	window.location.href = "/users/" + userId + "/trade" + (counterId ? "?counter=" + counterId : "");
}

export const fmt = n => Number(n || 0).toLocaleString("en-US");

export function Robux({ amount, gray }) {
	return <span className="trade-robux"><span className={gray ? "icon-robux-gray-16x16" : "icon-robux-16x16"} />{" "}<span className="text-robux">{fmt(amount)}</span></span>;
}

export function shortDate(d) {
	const t = new Date(d);
	return (t.getMonth() + 1) + "/" + t.getDate() + "/" + String(t.getFullYear()).slice(2);
}

// status text under a trade row
export function statusText(t, type) {
	if (t.status === "Open") {
		const days = Math.max(0, Math.ceil((new Date(t.expiration) - Date.now()) / 864e5));
		return T(type === "Outbound" ? "Rophix.Trades:Label.PendingExpiresIn" : "Rophix.Trades:Label.ExpiresIn", { days: days });
	}
	const k = { RejectedDueToError: "Rophix.Trades:Label.StatusRejected", Countered: "Feature.Trades:Label.TradeStatusCountered", Declined: "Feature.Trades:Label.TradeStatusDeclined", Expired: "Feature.Trades:Label.TradeStatusExpired", Completed: "Feature.Trades:Label.TradeStatusCompleted", Processing: "Feature.Trades:Label.TradeStatusProcessing" }[t.status];
	return k ? T(k) : t.status;
}

export const IconLimited = () => (
	<svg className="tr-icon-limited" viewBox="0 0 16 16" width="14" height="14" aria-hidden="true">
		<path fill="currentColor" d="M8 0l1.6 5.2L15 6.4l-4.2 3.3L12.1 15 8 12l-4.1 3 1.3-5.3L1 6.4l5.4-1.2z" />
	</svg>
);
export const IconCheck = () => (
	<svg viewBox="0 0 16 16" width="16" height="16" aria-hidden="true"><path fill="none" stroke="currentColor" strokeWidth="2.4" d="M3 8.5l3.2 3.2L13 4.8" /></svg>
);
export const IconRemove = () => (
	<svg viewBox="0 0 20 20" width="22" height="22" aria-hidden="true">
		<circle cx="10" cy="10" r="8.5" fill="none" stroke="currentColor" strokeWidth="1.6" />
		<path stroke="currentColor" strokeWidth="1.6" d="M6.8 6.8l6.4 6.4M13.2 6.8l-6.4 6.4" />
	</svg>
);
export const IconChevron = ({ left }) => (
	<svg viewBox="0 0 16 16" width="14" height="14" aria-hidden="true"><path fill="none" stroke="currentColor" strokeWidth="1.6" d={left ? "M10 3L5 8l5 5" : "M6 3l5 5-5 5"} /></svg>
);

export function TradeCard({ asset, onClick, selected, disabled, link }) {
	const name = link
		? <a className="tr-card-name" href={"/catalog/" + asset.assetId + "/" + slug(asset.name)} title={asset.name}>{asset.name}</a>
		: <div className="tr-card-name" title={asset.name}>{asset.name}</div>;
	return (
		<li className={"tr-card" + (selected ? " selected" : "") + (disabled ? " disabled" : "") + (onClick ? " clickable" : "")}
			onClick={onClick && !disabled ? onClick : undefined}>
			<div className="tr-card-thumb">
				<Thumb kind="asset" id={asset.assetId} size="150x150" alt={asset.name} />
				<span className="tr-card-limited"><IconLimited />{asset.serialNumber ? <span>#{asset.serialNumber}</span> : null}</span>
				{selected && onClick && <span className="tr-card-check"><IconCheck /></span>}
			</div>
			{name}
			<div className="tr-card-price"><Robux amount={asset.recentAveragePrice} /></div>
		</li>
	);
}

// value of a side: rap + robux
export const sideValue = (assets, robux) => assets.reduce((s, a) => s + (a.recentAveragePrice || 0), 0) + (robux || 0);
