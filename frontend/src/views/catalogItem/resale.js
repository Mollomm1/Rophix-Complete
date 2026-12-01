import React, { useEffect, useRef, useState } from "react";
import Highcharts from "highcharts";
import Thumb from "../../components/common/thumb";
import "../../styles/pages/catalog/resale.css";

import { T } from "../../i18n";

const DAY_OPTIONS = [30, 90, 180];
const COLORS = { lineColor: "#02b757", verticalBarColor: "#b8b8b8", borderColor: "#757575", pointColor: "#fff" };

const commas = n => Number(n).toLocaleString("en-US");
const formatNumber = n => (n > 0 ? commas(n) : "N/A");

function abbreviated(n) {
	if (n < 10000) return commas(n);
	if (n < 1e6) return Math.floor(n / 1e3) + "K";
	if (n < 1e9) return Math.floor(n / 1e5) / 10 + "M";
	return Math.floor(n / 1e8) / 10 + "B";
}

const minusDays = d => { const t = new Date(); t.setDate(t.getDate() - d); return t.getTime(); };

const toSeries = points => points.slice().reverse().map(p => [new Date(p.date).getTime(), p.value]);

function base(height, days) {
	return {
		chart: { backgroundColor: "transparent", marginLeft: 50, height },
		title: { text: "" },
		legend: { enabled: false },
		tooltip: {
			backgroundColor: COLORS.borderColor,
			borderColor: COLORS.borderColor,
			pointFormat: "<span style=\"color:" + COLORS.pointColor + "\">{point.y}</span>",
			headerFormat: ""
		},
		xAxis: { type: "datetime", max: new Date().getTime(), min: minusDays(days), tickLength: 0 },
		credits: { enabled: false }
	};
}

function Chart({ points, days, kind }) {
	const el = useRef(null);
	const chart = useRef(null);
	useEffect(() => {
		const o = kind === "line" ? base(130, days) : base(50, days);
		if (kind === "line") {
			o.colors = [COLORS.lineColor];
			o.xAxis.labels = { format: "{value:%m/%d}" };
			o.yAxis = { title: { text: "" }, labels: { formatter: function () { return abbreviated(this.value); } } };
		} else {
			o.chart.type = "column";
			o.colors = [COLORS.verticalBarColor];
			o.xAxis.labels = { enabled: false };
			o.yAxis = { gridLineWidth: 0, minorGridLineWidth: 0, title: { text: "" }, labels: { enabled: false } };
			o.plotOptions = { series: { pointWidth: 1 } };
		}
		o.chart.renderTo = el.current;
		o.series = [{ data: toSeries(points) }];
		chart.current = new Highcharts.Chart(o);
		return () => { if (chart.current) chart.current.destroy(); chart.current = null; };
	}, [points, kind]);
	useEffect(() => {
		if (chart.current) chart.current.xAxis[0].update({ min: minusDays(days) });
	}, [days]);
	return <div ref={el} />;
}

function DataPane({ data }) {
	const [days, setDays] = useState(DAY_OPTIONS[DAY_OPTIONS.length - 1]);
	const [open, setOpen] = useState(false);
	const chartData = data.priceDataPoints.length > 0 && data.volumeDataPoints.length > 0;
	const historical = data.recentAveragePrice > 0;
	return (
		<>
			{historical && (
				<div className="section-content price-volume-charts-container">
					{chartData && (
						<div className={"input-group-btn price-chart-range-dropdown" + (open ? " open" : "")}>
							<button type="button" className="input-dropdown-btn" onClick={() => setOpen(!open)}>
								<span className="rbx-selection-label">{T("Rophix.Catalog:Label.DaysCount", { days: days })}</span>
								<span className="icon-down-16x16" />
							</button>
							<ul className="dropdown-menu" role="menu">
								{DAY_OPTIONS.map(d => (
									<li key={d}><a onClick={() => { setDays(d); setOpen(false); }}>{T("Rophix.Catalog:Label.DaysCount", { days: d })}</a></li>
								))}
							</ul>
						</div>
					)}
					{chartData && (
						<div className="price-chart-legend">
							<div className="line" />
							<div className="text-pastname legend-text">{T("Feature.PrivateSales:Label.RecentAveragePrice")}</div>
							<div className="line volume" />
							<div className="text-pastname legend-text">{T("Feature.PrivateSales:Label.Volume")}</div>
						</div>
					)}
					{chartData && <Chart kind="line" points={data.priceDataPoints} days={days} />}
					{chartData && <Chart kind="bar" points={data.volumeDataPoints} days={days} />}
					<div className="clearfix">
						<div className="price-chart-info-container clearfix">
							<div className="text-label">{T("Feature.PrivateSales:Label.QuantitySold")}</div>
							<div id="item-quantity-sold" className="text-lead info-content">{formatNumber(data.sales)}</div>
						</div>
						<div className="price-chart-info-container clearfix">
							<div className="text-label">{T("Feature.Catalog:Label.OriginalPrice")}</div>
							<div id="item-original-price" className="info-content">
								<span id="original-price-robux-icon" className="icon-robux-20x20" />
								<span className="text-robux">{formatNumber(data.originalPrice)}</span>
							</div>
						</div>
						<div className="price-chart-info-container clearfix">
							<div className="text-label">{T("Feature.Catalog:Label.AveragePrice")}</div>
							<div className="info-content">
								<span className="icon-robux-20x20" />
								<span id="item-average-price" className="text-robux">{formatNumber(data.recentAveragePrice)}</span>
							</div>
						</div>
					</div>
				</div>
			)}
			{!historical && <div id="no-price-chart-data" className="section-content-off">{T("Rophix.Catalog:Label.SalesDataNotAvailable")}</div>}
		</>
	);
}

// resellers-pane + resellers-list
function Resellers({ data, rows, me, canLoadMore, loadMore, loading, onBuy, onRemove, removing }) {
	return (
		<div className="remove-panel section-content">
			<div className="resellers">
				<ul className="vlist">
					{rows.map(r => (
						<li key={r.userAssetId} className="reseller-item list-item">
							<a className="list-header reseller-item-avatar" href={"/users/" + r.seller.id + "/profile"}>
								<span className="thumbnail-2d-container avatar-card-image"><Thumb kind="headshot" id={r.seller.id} size="48x48" alt={r.seller.name} /></span>
							</a>
							<div className="resale-info">
								<a className="text-name username" href={"/users/" + r.seller.id + "/profile"}>{r.seller.name}</a>
								<span className="separator">-</span>
								{r.serialNumber
									? <span className="font-caption-body serial-number">{T("Rophix.Catalog:Label.SerialOf", { serial: commas(r.serialNumber), total: formatNumber(data.assetStock) })}</span>
									: <span className="font-caption-body serial-number">{T("Feature.Item:Label.SerialNotAvailable")}</span>}
								<div className="reseller-price-container">
									<span className="icon-robux-16x16" />
									<span className="icon-robux-28x28" />
									<span className="text-robux">{formatNumber(r.price)}</span>
								</div>
							</div>
							{r.seller.id !== me && (
								<button className="PurchaseButton reseller-purchase-button btn-min-width btn-buy-md" onClick={() => onBuy(r)}>{T("Feature.Item:Action.Buy")}</button>
							)}
							{r.seller.id === me && (
								<button className="remove-sale btn-control-md btn-min-width" disabled={!!removing[r.userAssetId]} onClick={() => onRemove(r)}>{T("Feature.Item:Action.Remove")}</button>
							)}
						</li>
					))}
				</ul>
				{loading && <span className="spinner spinner-default" />}
			</div>
			{canLoadMore && <button className="btn-control-sm see-more-resellers" type="button" onClick={loadMore}>{T("CommonUI.Controls:Action.SeeMore")}</button>}
			{!loading && rows.length === 0 && <div className="section-content-off">{T("Rophix.Catalog:Label.SorryNoOneIsPrivatelySelling")}</div>}
		</div>
	);
}

export default function ResalePane({ data, failed, reload, loggedIn, me, resellers, onBuy, onRemove, removing, tab, setTab }) {
	return (
		<div className="rbx-tabs-horizontal resale-pricechart-tabs">
			{data && loggedIn && (
				<div>
					<ul id="horizontal-tabs" className="nav nav-tabs" role="tablist">
						<li className={"rbx-tab" + (tab === "priceChart" ? " active" : "")}>
							<a className="rbx-tab-heading" onClick={() => setTab("priceChart")}><span className="text-lead">{T("Feature.PrivateSales:Heading.PriceChart")}</span></a>
						</li>
						<li className={"rbx-tab" + (tab === "resellers" ? " active" : "")}>
							<a className="rbx-tab-heading" onClick={() => setTab("resellers")}><span className="text-lead">{T("Feature.Catalog:Heading.Resellers")}</span></a>
						</li>
					</ul>
					<div className="tab-content rbx-tab-content">
						<div id="price-chart" className={"tab-pane price-chart-section" + (tab === "priceChart" ? " active" : "")}>
							<div className="container-header"><h3>{T("Feature.PrivateSales:Heading.PriceChart")}</h3></div>
							<DataPane data={data} />
						</div>
						<div id="resellers" className={"tab-pane resellers-container" + (tab === "resellers" ? " active" : "")}>
							<div className="container-header"><h3>{T("Feature.Catalog:Heading.Resellers")}</h3></div>
							<Resellers data={data} me={me} onBuy={onBuy} onRemove={onRemove} removing={removing} {...resellers} />
						</div>
					</div>
				</div>
			)}
			{data && !loggedIn && (
				<div className="tab-content rbx-tab-content">
					<div className="container-header"><h3>{T("Feature.PrivateSales:Heading.PriceChart")}</h3></div>
					<DataPane data={data} />
				</div>
			)}
			{!data && !failed && <div className="section-content price-chart-spinner"><span className="spinner spinner-default" /></div>}
			{failed && (
				<div className="section-content-off">
					<span>{T("Rophix.Catalog:Label.FailedToLoadResaleData")}</span>
					<a className="refresh-link-icon" onClick={reload} />
				</div>
			)}
		</div>
	);
}
