import React, { useEffect, useState } from "react";
import { api, site, thumbUrl } from "../api";
import { t, num, robux, date, dateTime } from "../i18n";
import {
	PageHead, Box, Cols, Col, KV, Form, Row, Input, TextArea, Select, Check, Thumb, Status, Loading, Empty, ErrorBox, Pager, Filters,
	useConfirm, useLoad, useCan, useMe, useAction, rowOpen, Mono, Rerender
} from "../components/ui";
import { ASSET_TYPES, typeName } from "../types";

export default function Catalog({ q }) {
	const me = useMe();
	const can = useCan();
	const kw = q.get("q") || "";
	const type = q.get("type") || "";
	const filter = q.get("filter") || "";
	const sort = q.get("sort") || "";
	const [page, setPage] = useState(1);
	const size = (me.preferences && me.preferences.pageSize) || 50;
	const [d, err, reload] = useLoad(() => api("/items?page=" + page + "&pageSize=" + size + "&keyword=" + encodeURIComponent(kw) + (type ? "&assetTypeId=" + type : "") + "&filter=" + filter + "&sort=" + sort), [page, kw, type, filter, sort]);
	const [run] = useAction();
	const nav = (k, v) => {
		const n = new URLSearchParams(q.toString());
		if (v) n.set(k, v); else n.delete(k);
		window.location.hash = "catalog" + (n.toString() ? "?" + n.toString() : "");
	};
	const toggleSale = it => run(async () => { await api("/items/" + it.assetId, { method: "PUT", body: { isForSale: !it.isForSale } }); reload(); },
		it.isForSale ? t("{name} is off sale.", { name: it.name }) : t("{name} is on sale.", { name: it.name }));

	return (
		<>
			<PageHead crumbs={[{ label: t("Catalog") }, { label: t("Listings") }]} title={t("Listings")} sub={d ? t("Listings: {n}", { n: num(d.total) }) : null}>
				{can("catalog.edit") && <a className="btn btn-primary" href="#catalog/new">{t("New listing")}</a>}
			</PageHead>
			<Filters value={kw} placeholder={t("Name or asset id")} onSearch={v => nav("q", v)}>
				<select className="input input-auto" value={type} onChange={e => nav("type", e.target.value)} aria-label={t("Type")}>
					<option value="">{t("All types")}</option>
					{ASSET_TYPES.filter(x => x.shop).map(x => <option key={x.id} value={x.id}>{t(x.name)}</option>)}
				</select>
				<select className="input input-auto" value={filter} onChange={e => nav("filter", e.target.value)} aria-label={t("Filter")}>
					<option value="">{t("All listings")}</option>
					<option value="onsale">{t("On sale")}</option>
					<option value="offsale">{t("Off sale")}</option>
					<option value="free">{t("Free")}</option>
					<option value="limited">{t("Limited")}</option>
					<option value="featured">{t("Featured")}</option>
				</select>
				<select className="input input-auto" value={sort} onChange={e => nav("sort", e.target.value)} aria-label={t("Sort")}>
					<option value="">{t("Newest first")}</option>
					<option value="updated">{t("Recently updated")}</option>
					<option value="sales">{t("Best selling")}</option>
					<option value="price">{t("Highest price")}</option>
					<option value="name">{t("Name")}</option>
				</select>
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("No listings match.")}</Empty> : (
				<>
					<table className="grid">
						<thead><tr><th className="num">{t("Asset id")}</th><th className="cell-thumb" /><th>{t("Name")}</th><th>{t("Type")}</th><th className="num">{t("Price")}</th><th className="num">{t("Sold")}</th><th className="num">{t("Stock")}</th><th>{t("Sale")}</th><th /></tr></thead>
						<tbody>
							{d.data.map(it => (
								<tr key={it.assetId} className="clickable" onClick={rowOpen("catalog/" + it.assetId)}>
									<td className="num mono">{it.assetId}</td>
									<td className="cell-thumb"><Thumb kind="Asset" id={it.assetId} px={24} /></td>
									<td>
										<a href={"#catalog/" + it.assetId}>{it.name}</a>
										{it.isFeatured && <> <Status kind="blue">{t("Featured")}</Status></>}
										{(it.isLimited || it.isLimitedUnique) && <> <Status kind="blue">{it.isLimitedUnique ? t("Limited U") : t("Limited")}</Status></>}
									</td>
									<td className="small">{typeName(it.assetTypeId)}</td>
									<td className="num mono">{it.priceRobux === 0 ? t("Free") : num(it.priceRobux)}</td>
									<td className="num mono">{num(it.sales)}</td>
									<td className="num mono">{it.stock === null || it.stock === undefined ? "" : num(it.stock)}</td>
									<td>{it.isForSale ? <Status kind="good">{t("On sale")}</Status> : <Status>{t("Off sale")}</Status>}</td>
									<td className="actions">{can("catalog.edit") && <button type="button" className="btn btn-sm" onClick={() => toggleSale(it)}>{it.isForSale ? t("Take off sale") : t("Put on sale")}</button>}</td>
								</tr>
							))}
						</tbody>
					</table>
					<Pager page={page} total={d.total} size={size} onPage={setPage} />
				</>
			)}
		</>
	);
}

const BLANK = { assetId: "", name: "", description: "", assetTypeId: "8", priceRobux: "0", isForSale: true, isFeatured: false, isLimited: false, isLimitedUnique: false, stock: "", genres: "All" };

export function ItemEdit({ id }) {
	const can = useCan();
	const isNew = id === "new";
	const [bust, setBust] = useState(0);
	const [d, err, reload] = useLoad(() => (isNew ? Promise.resolve(null) : api("/items/" + id)), [id]);
	const [f, setF] = useState(null);
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	const set = (k, v) => setF(o => ({ ...o, [k]: v }));
	const editable = can("catalog.edit");

	useEffect(() => {
		if (isNew) {
			const pre = new URLSearchParams((window.location.hash.split("?")[1]) || "").get("asset") || "";
			setF({ ...BLANK, assetId: pre });
			if (pre) api("/assets/" + pre).then(x => setF(o => ({ ...o, name: o.name || x.asset.name, assetTypeId: String(x.asset.assetTypeId) }))).catch(() => { });
		} else if (d && d.item) {
			const it = d.item;
			setF({ ...BLANK, ...it, assetTypeId: String(it.assetTypeId), priceRobux: String(it.priceRobux), description: it.description || "", stock: it.stock === null || it.stock === undefined ? "" : String(it.stock), genres: it.genres || "All" });
		}
	}, [d, id]);

	const crumbs = [{ label: t("Catalog") }, { label: t("Listings"), href: "#catalog" }, { label: isNew ? t("New listing") : "#" + id }];
	if (err) return <><PageHead crumbs={crumbs} title={t("Item {id}", { id })} /><ErrorBox error={t("Asset {id} is not listed.", { id })} />{can("catalog.edit") && <div className="pad"><a className="btn" href={"#catalog/new?asset=" + id}>{t("Create listing")}</a></div>}</>;
	if (!f) return <><PageHead crumbs={crumbs} title={t("Item {id}", { id })} /><Loading /></>;

	const save = () => run(async () => {
		const aid = parseInt(f.assetId, 10);
		if (!aid) throw new Error(t("Asset id is required."));
		await api("/items/" + aid, {
			method: "PUT",
			body: {
				name: f.name, description: f.description, assetTypeId: Number(f.assetTypeId), priceRobux: Math.max(0, parseInt(f.priceRobux, 10) || 0),
				isForSale: f.isForSale, isFeatured: f.isFeatured, isLimited: f.isLimited, isLimitedUnique: f.isLimitedUnique, genres: f.genres,
				stock: f.stock === "" ? null : parseInt(f.stock, 10), clearStock: f.stock === ""
			}
		});
		if (isNew) window.location.hash = "catalog/" + aid; else reload();
	}, isNew ? t("Listed.") : t("Saved."));

	async function unlist() {
		if (!await ask({ title: t("Unlist"), body: t("Unlist {name}? Owners keep it and the asset stays stored.", { name: f.name }), confirmText: t("Unlist"), danger: true })) return;
		await run(async () => { await api("/items/" + id, { method: "DELETE" }); window.location.hash = "catalog"; }, t("Unlisted."));
	}

	return (
		<>
			{dialog}
			<PageHead crumbs={crumbs} title={isNew ? t("New listing") : f.name}>
				{!isNew && <a className="btn" href={"#assets/" + id}>{t("Asset")}</a>}
				{!isNew && <a className="btn" href={site("/catalog/" + id)} target="_blank" rel="noreferrer">{t("On site")}</a>}
			</PageHead>
			<Cols>
				<Col narrow>
					<Box title={t("Preview")} right={!isNew && Number(f.assetId) > 0 && <Rerender kind="Asset" id={f.assetId} probe={"/api/assets/" + f.assetId + "/thumbnail.png?size=420x420"} onDone={setBust} />}>
						<div className="center"><Thumb kind="Asset" id={Number(f.assetId) > 0 ? f.assetId : null} px={200} link bust={bust} /></div>
					</Box>
					{d && (
						<Box title={t("Sales")}>
							<KV rows={[
								[t("Sold"), num(d.item.sales)],
								[t("Revenue"), robux(d.revenue)],
								[t("Favorites"), num(d.favorites)],
								d.stats && [t("Remaining"), d.stats.numberRemaining === null ? null : num(d.stats.numberRemaining)],
								d.stats && [t("Average resale price"), d.stats.recentAveragePrice ? robux(d.stats.recentAveragePrice) : null],
								[t("Resellers"), num(d.resellers)],
								[t("Created"), date(d.item.created)],
								[t("Updated"), dateTime(d.item.updated)],
							]} />
						</Box>
					)}
				</Col>
				<Col>
					<Box title={t("Listing")}>
						<Form onSubmit={editable ? save : null} foot={editable && <>
							<button className="btn btn-primary" type="submit" disabled={busy}>{isNew ? t("Create listing") : t("Save")}</button>
							<a className="btn" href="#catalog">{t("Cancel")}</a>
							<span className="spacer" />
							{!isNew && <button className="btn btn-danger" type="button" onClick={unlist}>{t("Unlist")}</button>}
						</>}>
							{isNew
								? <Input label={t("Asset id")} size="sm" value={f.assetId} onChange={v => set("assetId", v.replace(/\D/g, ""))} autoFocus />
								: <Row label={t("Asset id")}><Mono>{id}</Mono></Row>}
							<Input label={t("Name")} value={f.name} onChange={v => set("name", v)} disabled={!editable} />
							<TextArea label={t("Description")} value={f.description} onChange={v => set("description", v)} disabled={!editable} />
							<Select label={t("Type")} value={f.assetTypeId} onChange={v => set("assetTypeId", v)} disabled={!editable}
								options={ASSET_TYPES.filter(x => x.shop).map(x => ({ value: String(x.id), label: t(x.name) }))} />
							<Input label={t("Price (R$)")} type="number" min="0" size="sm" value={f.priceRobux} onChange={v => set("priceRobux", v)} disabled={!editable} />
							<Input label={t("Stock")} type="number" min="0" size="sm" value={f.stock} onChange={v => set("stock", v)} hint={t("Blank for unlimited.")} disabled={!editable} />
							<Row label={t("Options")}>
								<div className="checks">
									<Check checked={f.isForSale} disabled={!editable} onChange={v => set("isForSale", v)}>{t("For sale")}</Check>
									<Check checked={f.isFeatured} disabled={!editable} onChange={v => set("isFeatured", v)}>{t("Featured")}</Check>
									<Check checked={f.isLimited} disabled={!editable} onChange={v => set("isLimited", v)}>{t("Limited")}</Check>
									<Check checked={f.isLimitedUnique} disabled={!editable} onChange={v => set("isLimitedUnique", v)}>{t("Limited U")}</Check>
								</div>
							</Row>
						</Form>
					</Box>
				</Col>
			</Cols>
		</>
	);
}

// --- bundles

export function Bundles({ q }) {
	const can = useCan();
	const kw = q.get("q") || "";
	const [page, setPage] = useState(1);
	const [d, err, reload] = useLoad(() => api("/bundles?page=" + page + "&keyword=" + encodeURIComponent(kw)), [page, kw]);
	return (
		<>
			<PageHead crumbs={[{ label: t("Catalog") }, { label: t("Bundles") }]} title={t("Bundles")} sub={d ? t("Bundles: {n}", { n: num(d.total) }) : null}>
				{can("bundles.edit") && <a className="btn btn-primary" href="#bundles/new">{t("New bundle")}</a>}
			</PageHead>
			<Filters value={kw} placeholder={t("Name or bundle id")} onSearch={v => { window.location.hash = "bundles" + (v ? "?q=" + encodeURIComponent(v) : ""); }} />
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("No bundles match.")}</Empty> : (
				<>
					<table className="grid">
						<thead><tr><th className="num">{t("Id")}</th><th className="cell-thumb" /><th>{t("Name")}</th><th>{t("Type")}</th><th className="num">{t("Items")}</th><th className="num">{t("Price")}</th><th className="num">{t("Sold")}</th><th>{t("Sale")}</th></tr></thead>
						<tbody>
							{d.data.map(b => (
								<tr key={b.id} className="clickable" onClick={rowOpen("bundles/" + b.id)}>
									<td className="num mono">{b.id}</td>
									<td className="cell-thumb"><Thumb kind="BundleThumbnail" id={b.id} px={24} /></td>
									<td><a href={"#bundles/" + b.id}>{b.name}</a></td>
									<td className="small">{b.bundleType}</td>
									<td className="num mono">{b.items}</td>
									<td className="num mono">{b.priceRobux === 0 ? t("Free") : num(b.priceRobux)}</td>
									<td className="num mono">{num(b.sales)}</td>
									<td>{b.isForSale ? <Status kind="good">{t("On sale")}</Status> : <Status>{t("Off sale")}</Status>}</td>
								</tr>
							))}
						</tbody>
					</table>
					<Pager page={page} total={d.total} size={50} onPage={setPage} />
				</>
			)}
		</>
	);
}

export function BundleNew() {
	const can = useCan();
	const [f, setF] = useState({ name: "", description: "", bundleType: "BodyParts", priceRobux: "0", isForSale: false });
	const [items, setItems] = useState([]);
	const [add, setAdd] = useState("");
	const [run, busy] = useAction();
	const set = (k, v) => setF(o => ({ ...o, [k]: v }));
	const crumbs = [{ label: t("Catalog") }, { label: t("Bundles"), href: "#bundles" }, { label: t("New bundle") }];
	if (!can("bundles.edit")) return <><PageHead crumbs={crumbs} title={t("New bundle")} /><ErrorBox error={t("You can't create bundles.")} /></>;

	// one or more ids, split on anything that isn't a digit
	const addAssets = () => run(async () => {
		const ids = add.split(/\D+/).filter(Boolean).map(Number).filter(x => x > 0 && !items.some(i => i.assetId === x));
		if (ids.length === 0) return;
		const found = [];
		for (const aid of ids) {
			let x;
			try { x = await api("/assets/" + aid); } catch { throw new Error(t("Asset {id} does not exist, upload or import it first.", { id: aid })); }
			found.push({ assetId: aid, name: x.asset.name, assetTypeId: x.asset.assetTypeId });
		}
		setItems(o => [...o, ...found.filter(n => !o.some(i => i.assetId === n.assetId))]);
		setAdd("");
	});

	const save = () => run(async () => {
		if (!f.name.trim()) throw new Error(t("Name is required."));
		if (items.length === 0) throw new Error(t("Add at least one asset."));
		const r = await api("/bundles", {
			method: "POST",
			body: { name: f.name, description: f.description, bundleType: f.bundleType, priceRobux: Math.max(0, parseInt(f.priceRobux, 10) || 0), isForSale: f.isForSale, assetIds: items.map(i => i.assetId) }
		});
		window.location.hash = "bundles/" + r.bundleId;
	}, t("Bundle created."));

	return (
		<>
			<PageHead crumbs={crumbs} title={t("New bundle")} />
			<Cols>
				<Col narrow>
					<Box title={t("Bundle")}>
						<Form onSubmit={save} foot={<>
							<button className="btn btn-primary" type="submit" disabled={busy}>{t("Create bundle")}</button>
							<a className="btn" href="#bundles">{t("Cancel")}</a>
						</>}>
							<Input label={t("Name")} value={f.name} onChange={v => set("name", v)} autoFocus />
							<TextArea label={t("Description")} value={f.description} onChange={v => set("description", v)} />
							<Select label={t("Type")} value={f.bundleType} onChange={v => set("bundleType", v)}
								options={[{ value: "BodyParts", label: t("Body parts") }, { value: "AnimationPack", label: t("Animation pack") }]} />
							<Input label={t("Price (R$)")} type="number" min="0" size="sm" value={f.priceRobux} onChange={v => set("priceRobux", v)} />
							<Row label={t("Options")}>
								<div className="checks"><Check checked={f.isForSale} onChange={v => set("isForSale", v)}>{t("For sale")}</Check></div>
							</Row>
						</Form>
					</Box>
				</Col>
				<Col>
					<Box title={t("Items")} flush>
						<Form onSubmit={addAssets} foot={<button className="btn" type="submit" disabled={busy || !add.trim()}>{t("Add")}</button>}>
							<Input label={t("Asset ids")} value={add} onChange={setAdd} hint={t("One or more, separated by spaces or commas.")} />
						</Form>
						{items.length === 0 ? <Empty>{t("No items yet.")}</Empty> : (
							<table className="grid">
								<tbody>
									{items.map(i => (
										<tr key={i.assetId}>
											<td className="cell-thumb"><Thumb kind="Asset" id={i.assetId} px={24} /></td>
											<td><a href={"#assets/" + i.assetId} target="_blank" rel="noreferrer">{i.name}</a></td>
											<td className="small">{typeName(i.assetTypeId)}</td>
											<td className="num mono">{i.assetId}</td>
											<td className="actions"><button type="button" className="btn btn-sm" onClick={() => setItems(o => o.filter(x => x.assetId !== i.assetId))}>{t("Remove")}</button></td>
										</tr>
									))}
								</tbody>
							</table>
						)}
					</Box>
				</Col>
			</Cols>
		</>
	);
}

export function BundleDetail({ id }) {
	const can = useCan();
	const [b, err, reload] = useLoad(() => api("/bundles/" + id), [id]);
	const [row, , reloadRow] = useLoad(() => api("/bundles?keyword=" + id).then(d => d.data.find(x => String(x.id) === String(id)) || null), [id]);
	const [bust, setBust] = useState(0);
	const [price, setPrice] = useState("");
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	useEffect(() => { if (row) setPrice(String(row.priceRobux)); }, [row]);
	const crumbs = [{ label: t("Catalog") }, { label: t("Bundles"), href: "#bundles" }, { label: "#" + id }];
	if (err) return <><PageHead crumbs={crumbs} title={t("Bundle {id}", { id })} /><ErrorBox error={err} onRetry={reload} /></>;
	if (!b) return <><PageHead crumbs={crumbs} title={t("Bundle {id}", { id })} /><Loading /></>;

	async function remove() {
		if (!await ask({ title: t("Delete bundle"), body: t("Delete {name}? Its items stay listed on their own.", { name: b.name }), confirmText: t("Delete"), danger: true })) return;
		await run(async () => { await api("/bundles/" + id, { method: "DELETE" }); window.location.hash = "bundles"; }, t("Deleted."));
	}

	return (
		<>
			{dialog}
			<PageHead crumbs={crumbs} title={b.name} sub={b.bundleType}>
				<a className="btn" href={site("/bundles/" + id)} target="_blank" rel="noreferrer">{t("On site")}</a>
				{can("bundles.edit") && <button type="button" className="btn btn-danger" onClick={remove}>{t("Delete")}</button>}
			</PageHead>
			<Cols>
				<Col narrow>
					<Box title={t("Preview")} right={<Rerender kind="Bundle" id={id} probe={thumbUrl("BundleThumbnail", id, "420x420")} onDone={setBust} />}><div className="center"><Thumb kind="BundleThumbnail" id={id} size="420x420" px={200} link bust={bust} /></div></Box>
					{row && can("bundles.edit") && (
						<Box title={t("Sale")}>
							<Form onSubmit={() => run(async () => { await api("/bundles/" + id, { method: "PATCH", body: { isForSale: row.isForSale, priceRobux: Number(price) || 0 } }); reloadRow(); }, t("Saved."))}
								foot={<>
									<button type="submit" className="btn btn-primary" disabled={busy}>{t("Save price")}</button>
									<button type="button" className="btn" disabled={busy} onClick={() => run(async () => { await api("/bundles/" + id, { method: "PATCH", body: { isForSale: !row.isForSale } }); reloadRow(); }, t("Saved."))}>{row.isForSale ? t("Take off sale") : t("Put on sale")}</button>
								</>}>
								<Input label={t("Price (R$)")} type="number" min="0" size="sm" value={price} onChange={setPrice} />
							</Form>
						</Box>
					)}
				</Col>
				<Col>
					<Box title={t("Items")} flush>
						<table className="grid">
							<tbody>
								{b.items.map(i => (
									<tr key={i.assetId} className="clickable" onClick={rowOpen("assets/" + i.assetId)}>
										<td className="cell-thumb"><Thumb kind="Asset" id={i.assetId} px={24} /></td>
										<td><a href={"#assets/" + i.assetId}>{i.name}</a></td>
										<td className="small">{typeName(i.assetTypeId)}</td>
										<td className="num mono">{i.assetId}</td>
									</tr>
								))}
							</tbody>
						</table>
					</Box>
				</Col>
			</Cols>
		</>
	);
}
