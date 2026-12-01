import React, { useMemo, useRef, useState } from "react";
import { t, num, date } from "../i18n";

// single series charts in the theme's chart colour (--chart). No legend needed for one series: the box title names it.

function niceMax(v) {
	if (v <= 0) return 4;
	const p = Math.pow(10, Math.floor(Math.log10(v)));
	const n = v / p;
	const step = n <= 1 ? 1 : n <= 2 ? 2 : n <= 2.5 ? 2.5 : n <= 5 ? 5 : 10;
	return step * p;
}

// daily columns with a hover tooltip; table view behind a toggle
export function DailyBars({ data, format, height, title }) {
	const [hover, setHover] = useState(null);
	const [table, setTable] = useState(false);
	const wrap = useRef(null);
	const fmt = format || num;
	const H = height || 160;
	const W = 600;
	const pad = { l: 44, r: 8, t: 8, b: 22 };
	const max = useMemo(() => niceMax(Math.max(0, ...data.map(d => d.value))), [data]);
	const total = useMemo(() => data.reduce((a, d) => a + d.value, 0), [data]);
	const n = data.length;
	const slot = (W - pad.l - pad.r) / Math.max(1, n);
	// thin marks: a bar takes about 60% of its day, never touching its neighbours
	const bw = Math.max(1, slot > 6 ? slot * 0.6 : slot - 1);
	const gap = slot - bw;
	const y = v => pad.t + (H - pad.t - pad.b) * (1 - v / max);
	const ticks = [0, max / 2, max];
	const labelEvery = Math.ceil(n / 6);

	function move(e) {
		const box = wrap.current.getBoundingClientRect();
		const x = ((e.clientX - box.left) / box.width) * W - pad.l;
		const i = Math.floor(x / slot);
		setHover(i >= 0 && i < n ? i : null);
	}

	return (
		<div className="chart">
			<div className="chart-head">
				<span className="chart-total">{t("Total {n}", { n: fmt(total) })}</span>
				<button type="button" className="btn btn-link btn-sm" onClick={() => setTable(v => !v)}>{table ? t("Chart") : t("Table")}</button>
			</div>
			{table ? (
				<div className="chart-table">
					<table className="grid">
						<thead><tr><th>{t("Date")}</th><th className="num">{title || t("Value")}</th></tr></thead>
						<tbody>{data.slice().reverse().map(d => <tr key={d.date}><td>{date(d.date + "T00:00:00Z")}</td><td className="num mono">{fmt(d.value)}</td></tr>)}</tbody>
					</table>
				</div>
			) : (
				<div className="chart-plot" ref={wrap} onMouseMove={move} onMouseLeave={() => setHover(null)}>
					<svg viewBox={"0 0 " + W + " " + H} preserveAspectRatio="none" width="100%" height={H} role="img" aria-label={title}>
						{ticks.map((v, i) => (
							<g key={i}>
								<line className="chart-grid" x1={pad.l} x2={W - pad.r} y1={y(v)} y2={y(v)} />
							</g>
						))}
						{data.map((d, i) => {
							const h = Math.max(0, H - pad.b - y(d.value));
							const x = pad.l + i * slot + gap / 2;
							return (
								<g key={d.date}>
									{d.value > 0 && <path className={"chart-bar" + (hover === i ? " hot" : "")}
										d={bar(x, H - pad.b - h, bw, h, Math.min(4, bw / 2))} />}
								</g>
							);
						})}
						{hover !== null && <line className="chart-cross" x1={pad.l + hover * slot + slot / 2} x2={pad.l + hover * slot + slot / 2} y1={pad.t} y2={H - pad.b} />}
					</svg>
					<div className="chart-ylabels" style={{ height: H }}>
						{ticks.map((v, i) => <span key={i} style={{ top: (y(v) / H) * 100 + "%" }}>{fmt(v)}</span>)}
					</div>
					<div className="chart-xlabels">
						{data.map((d, i) => (i % labelEvery === 0 || i === n - 1) && (i === n - 1 || n - 1 - i >= labelEvery / 2)
							? <span key={d.date} style={{ left: ((pad.l + i * slot + slot / 2) / W) * 100 + "%" }}>{shortDate(d.date)}</span> : null)}
					</div>
					{hover !== null && (
						<div className="chart-tip" style={{ left: ((pad.l + hover * slot + slot / 2) / W) * 100 + "%" }}>
							<div className="chart-tip-date">{date(data[hover].date + "T00:00:00Z")}</div>
							<div className="chart-tip-value">{fmt(data[hover].value)}</div>
						</div>
					)}
				</div>
			)}
		</div>
	);
}

// rounded top only, anchored on the baseline
function bar(x, y, w, h, r) {
	if (h <= 0) return "";
	r = Math.min(r, h);
	return "M" + x + "," + (y + h) + "V" + (y + r) + "Q" + x + "," + y + " " + (x + r) + "," + y + "H" + (x + w - r) + "Q" + (x + w) + "," + y + " " + (x + w) + "," + (y + r) + "V" + (y + h) + "Z";
}

function shortDate(d) {
	const x = new Date(d + "T00:00:00Z");
	return x.toLocaleDateString(undefined, { month: "short", day: "numeric", timeZone: "UTC" });
}

// ranked list with proportional bars: label, bar, value
export function RankBars({ rows, format, empty }) {
	const fmt = format || num;
	const max = Math.max(1, ...rows.map(r => r.value));
	if (!rows.length) return <div className="muted pad">{empty || t("No data yet.")}</div>;
	return (
		<table className="rank">
			<tbody>
				{rows.map((r, i) => (
					<tr key={i} title={r.label + ": " + fmt(r.value)}>
						<td className="rank-label">{r.href ? <a href={r.href}>{r.label}</a> : r.label}</td>
						<td className="rank-bar"><span style={{ width: Math.max(1, (r.value / max) * 100) + "%" }} /></td>
						<td className="rank-value num mono">{fmt(r.value)}</td>
					</tr>
				))}
			</tbody>
		</table>
	);
}

// a figure with its label (dashboard / statistics)
export function Figure({ label, value, href, sub, title }) {
	const body = (
		<>
			<span className="figure-value">{value === null || value === undefined ? "-" : value}</span>
			<span className="figure-label">{label}</span>
			{sub && <span className="figure-sub">{sub}</span>}
		</>
	);
	return href ? <a className="figure" href={href} title={title}>{body}</a> : <div className="figure" title={title}>{body}</div>;
}

export function Figures({ children }) {
	return <div className="figures">{children}</div>;
}
