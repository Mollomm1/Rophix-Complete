import React, { useEffect, useState } from "react";
import { api } from "../api";
import { t, num, dateTime } from "../i18n";
import { PageHead, Box, Form, Row, Input, Select, Check, Status, KV, Pager, useLoad, useAction, useConfirm } from "../components/ui";

// scans a roblox catalog search, keeps what 2021 can use and we don't list yet, imports that (Services/RobloxScraper.cs)
const STATE = { Running: "Running", Done: "Done", Failed: "Failed", Cancelled: "Cancelled" };
const stateKind = s => (s === "Done" ? "good" : s === "Failed" ? "bad" : s === "Cancelled" ? "grey" : "blue");
const robloxLink = e => "https://www.roblox.com/" + (e.kind === "Bundle" ? "bundles/" : "catalog/") + e.id;

// roblox's sort codes (catalog search SortType); relevance is roblox's own front page order
const SORTS = [["0", "Featured"], ["2", "Bestselling"], ["1", "Most favorited"], ["3", "Recently published"], ["5", "Price (high to low)"], ["4", "Price (low to high)"]];
const RANGES = [["5", "All time"], ["3", "Past week"], ["1", "Past day"]];

export default function Scraper() {
	const [f, setF] = useState({ taxonomy: "", creator: "", keyword: "", sortType: "0", sortAggregation: "5", currency: "robux", minPrice: "1", maxPrice: "", limitedOnly: false, url: "", maxPages: "" });
	const set = (k, v) => setF(x => ({ ...x, [k]: v }));
	const [open, setOpen] = useState(null);
	const [scans, , reload] = useLoad(() => api("/scraper/scans").then(d => d.data), []);
	const [cats] = useLoad(() => api("/scraper/categories").then(d => d.data).catch(() => []), []);
	const [run, busy] = useAction();
	const running = (scans || []).some(s => s.state === "Running");
	useEffect(() => {
		if (!running) return;
		const id = setInterval(reload, 3000);
		return () => clearInterval(id);
	}, [running]);

	const catOptions = [{ value: "", label: t("All") }].concat((cats || []).filter(c => c.taxonomy !== "tZsUsd2BqGViQrJ9Vs3Wah").flatMap(c =>
		[{ value: c.taxonomy, label: c.name }].concat(c.subcategories.map(sc => ({ value: sc.taxonomy, label: c.name + " › " + sc.name })))));
	const price = v => (v === "" || isNaN(parseInt(v, 10)) ? null : Math.max(0, parseInt(v, 10)));

	const start = () => run(async () => {
		const maxPages = price(f.maxPages) || null;
		const body = f.url.trim() ? { url: f.url.trim(), maxPages } : { maxPages,
			taxonomy: f.taxonomy, creator: f.creator.trim(), keyword: f.keyword.trim(), sortType: parseInt(f.sortType, 10),
			sortAggregation: parseInt(f.sortAggregation, 10), currency: f.currency, minPrice: price(f.minPrice), maxPrice: price(f.maxPrice), limitedOnly: f.limitedOnly
		};
		const s = await api("/scraper/scans", { method: "POST", body });
		setOpen(s.id);
		reload();
		return s;
	});

	return (
		<>
			<PageHead crumbs={[{ label: t("Content") }, { label: t("Roblox scraper") }]} title={t("Roblox scraper")} />
			<Box title={t("Scan")}>
				<Form onSubmit={start} foot={<button className="btn btn-primary" type="submit" disabled={busy}>{t("Scan")}</button>}>
					<Select label={t("Category")} value={f.taxonomy} onChange={v => set("taxonomy", v)} options={catOptions} disabled={!!f.url.trim()} />
					<Input label={t("Creator")} value={f.creator} onChange={v => set("creator", v)} placeholder={t("Everyone")} size="sm" disabled={!!f.url.trim()} />
					<Input label={t("Keyword")} value={f.keyword} onChange={v => set("keyword", v)} size="sm" disabled={!!f.url.trim()} />
					<Select label={t("Sort")} value={f.sortType} onChange={v => set("sortType", v)} options={SORTS.map(([v, l]) => ({ value: v, label: t(l) }))} disabled={!!f.url.trim()} />
					{(f.sortType === "1" || f.sortType === "2") && (
						<Select label={t("Time")} value={f.sortAggregation} onChange={v => set("sortAggregation", v)} options={RANGES.map(([v, l]) => ({ value: v, label: t(l) }))} disabled={!!f.url.trim()} />
					)}
					<Row label={t("Price")}>
						<span className="inline">
							<select className="input input-auto" value={f.currency} onChange={e => set("currency", e.target.value)} disabled={!!f.url.trim()}>
								<option value="robux">{t("Paid")}</option>
								<option value="free">{t("Free")}</option>
								<option value="any">{t("Any")}</option>
							</select>
							{f.currency === "robux" && <>
								<input className="input input-sm" type="number" min="1" value={f.minPrice} onChange={e => set("minPrice", e.target.value)} placeholder={t("Min")} aria-label={t("Lowest price")} disabled={!!f.url.trim()} />
								<span className="muted">-</span>
								<input className="input input-sm" type="number" min="1" value={f.maxPrice} onChange={e => set("maxPrice", e.target.value)} placeholder={t("No limit")} aria-label={t("Highest price")} disabled={!!f.url.trim()} />
							</>}
						</span>
					</Row>
					<Row label="">
						<Check checked={f.limitedOnly} onChange={v => set("limitedOnly", v)} disabled={!!f.url.trim()}>{t("Limited only")}</Check>
					</Row>
					<Input label={t("Stop after")} type="number" min="1" size="sm" value={f.maxPages} onChange={v => set("maxPages", v)} placeholder={t("No limit")}
						hint={t("Pages of 120 items.")} />
					<Input label={t("Or a catalog link")} value={f.url} onChange={v => set("url", v)} placeholder="https://www.roblox.com/catalog?..."
						hint={t("Filters in the link are kept. Items too new for 2021 (layered clothing, dynamic heads, makeup) and items already listed are left out.")} />
				</Form>
			</Box>
			<Box title={t("Scans")} flush>
				{!scans || scans.length === 0 ? <div className="pad muted">{t("No scans yet.")}</div> : (
					<table className="grid">
						<thead><tr><th>{t("State")}</th><th>{t("Review")}</th><th>{t("Started")}</th><th className="num">{t("Pages")}</th><th className="num">{t("Found")}</th><th className="num">{t("Too new")}</th><th className="num">{t("Already listed")}</th><th className="num">{t("New")}</th><th /></tr></thead>
						<tbody>{scans.map(s => <ScanRow key={s.id} scan={s} open={open === s.id} onToggle={() => setOpen(open === s.id ? null : s.id)} reload={reload} />)}</tbody>
					</table>
				)}
			</Box>
		</>
	);
}

const DECISION = { Approved: "Approved", Rejected: "Rejected" };
const keyOf = e => e.kind + ":" + e.id;

function ScanRow({ scan, open, onToggle, reload }) {
	const [page, setPage] = useState(1);
	const [detail, setDetail] = useState(null);
	const [remove, setRemove] = useState(() => new Set()); // marked for removal, across pages
	const [forSale, setForSale] = useState(true);
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	const live = scan.state === "Running";
	const reviewable = scan.state === "Done" && !scan.decision && scan.newCount > 0;
	useEffect(() => {
		if (!open) return;
		let dead = false;
		api("/scraper/scans/" + scan.id + "?page=" + (page - 1)).then(d => { if (!dead) setDetail(d); }).catch(() => { });
		return () => { dead = true; };
	}, [open, page, scan.state, scan.newCount, scan.decision]);

	const toggle = k => setRemove(r => { const n = new Set(r); if (n.has(k)) n.delete(k); else n.add(k); return n; });
	const items = (detail && detail.items) || [];
	const pageAll = items.length > 0 && items.every(e => remove.has(keyOf(e)));
	const togglePage = () => setRemove(r => { const n = new Set(r); items.forEach(e => (pageAll ? n.delete(keyOf(e)) : n.add(keyOf(e)))); return n; });
	const keep = scan.newCount - remove.size;

	const approve = () => run(async () => {
		const r = await api("/scraper/scans/" + scan.id + "/approve", { method: "POST", body: { forSale, remove: [...remove] } });
		reload();
		return r;
	}, r => t("Import started. Items: {n}.", { n: num(r.assets + r.bundles) }));
	const reject = async () => {
		if (!await ask({ title: t("Reject"), body: t("Drop this list? Nothing from it gets imported."), confirmText: t("Reject"), danger: true })) return;
		await run(async () => { await api("/scraper/scans/" + scan.id + "/reject", { method: "POST" }); reload(); });
	};

	const review = scan.decision ? <Status kind={scan.decision === "Approved" ? "good" : "grey"}>{t(DECISION[scan.decision])}</Status>
		: scan.state === "Done" && scan.newCount > 0 ? <Status kind="warn">{t("Waiting")}</Status> : null;

	return (
		<>
			{dialog}
			<tr className={"clickable" + (open ? " row-sel" : "")} onClick={e => { if (!e.target.closest("button")) onToggle(); }}>
				<td><Status kind={stateKind(scan.state)} title={scan.error || undefined}>{t(STATE[scan.state] || scan.state)}</Status></td>
				<td>{review}</td>
				<td className="small nowrap">{dateTime(scan.created)}</td>
				<td className="num mono">{num(scan.pages)}{scan.pageLimit ? " / " + num(scan.pageLimit) : ""}</td>
				<td className="num mono">{num(scan.found)}</td>
				<td className="num mono">{num(scan.tooNew)}</td>
				<td className="num mono">{num(scan.listed)}</td>
				<td className="num mono">{num(scan.newCount)}</td>
				<td className="actions">
					<button type="button" className="btn btn-sm" onClick={onToggle}>{open ? t("Hide") : t("Open")}</button>
					{live && <button type="button" className="btn btn-sm" onClick={() => run(async () => { await api("/scraper/scans/" + scan.id + "/cancel", { method: "POST" }); reload(); })}>{t("Stop")}</button>}
				</td>
			</tr>
			{open && (
				<tr className="log-row">
					<td colSpan={9}>
						<div className="pad">
							<KV rows={[
								[t("Catalog link"), <a href={scan.url} target="_blank" rel="noreferrer" className="mono small">{scan.url}</a>],
								scan.error ? [t("Failed"), scan.error] : null,
								scan.decision === "Approved" ? [t("Removed"), num(scan.removed)] : null,
								scan.importJobId ? [t("Roblox import"), <a href="#import" className="mono">{scan.importJobId}</a>] : null
							]} />
							{reviewable && (
								<div className="inline" style={{ margin: "10px 0" }}>
									<button type="button" className="btn btn-primary" disabled={busy || keep <= 0} onClick={approve}>{t("Approve ({n})", { n: num(keep) })}</button>
									<button type="button" className="btn btn-danger" disabled={busy} onClick={reject}>{t("Reject")}</button>
									<Check checked={forSale} onChange={setForSale}>{t("For sale")}</Check>
									{remove.size > 0 && <span className="muted">{t("Marked for removal: {n}", { n: num(remove.size) })}</span>}
								</div>
							)}
							{items.length > 0 && (
								<table className="grid">
									<thead><tr>
										{reviewable && <th><input type="checkbox" checked={pageAll} onChange={togglePage} aria-label={t("Remove")} title={t("Remove")} /></th>}
										<th /><th>{t("Name")}</th><th>{t("Type")}</th><th className="num">{t("Price (R$)")}</th><th>{t("Created")}</th>
									</tr></thead>
									<tbody>
										{items.map(e => {
											const k = keyOf(e), out = remove.has(k);
											return (
												<tr key={k} className={out ? "row-off" : ""} style={out ? { opacity: 0.45, textDecoration: "line-through" } : undefined}>
													{reviewable && <td><input type="checkbox" checked={out} onChange={() => toggle(k)} aria-label={t("Remove")} /></td>}
													<td style={{ width: 52 }}><img src={"/api/scraper/thumb/" + e.kind + "/" + e.id} width="48" height="48" loading="lazy" alt="" onError={ev => { ev.currentTarget.style.visibility = "hidden"; }} /></td>
													<td><a href={robloxLink(e)} target="_blank" rel="noreferrer">{e.name}</a></td>
													<td className="small">{e.kind === "Bundle" ? t("Bundle") : t("Asset") + " " + e.assetType}</td>
													<td className="num mono">{num(e.price)}</td>
													<td className="small nowrap">{e.created ? dateTime(e.created) : ""}</td>
												</tr>
											);
										})}
									</tbody>
								</table>
							)}
							{detail && detail.newCount > detail.pageSize && <Pager page={page} total={detail.newCount} size={detail.pageSize} onPage={setPage} />}
						</div>
					</td>
				</tr>
			)}
		</>
	);
}
