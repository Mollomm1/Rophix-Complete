import React, { useMemo, useState } from "react";
import { api, upload, site } from "../api";
import { t, num, dateTime, date, bytes, robux } from "../i18n";
import {
	PageHead, Box, Cols, Col, KV, Form, Row, Input, TextArea, Select, Check, Thumb, Status, Loading, Empty, ErrorBox, Filters,
	useSort, rowOpen, useConfirm, useLoad, useCan, useAction, Mono, Tabs, Rerender
} from "../components/ui";
import { AssetPreview } from "../components/viewer";
import { ASSET_TYPES, typeName, isShop } from "../types";
import { ReviewStatus, Decision } from "./review";
import { AuditTable } from "./access";

export default function Assets({ q }) {
	const kw = q.get("q") || "";
	const type = q.get("type") || "";
	const review = q.get("review") || "";
	const creator = q.get("creator") || "";
	const local = q.get("local") === "1";
	const [rows, setRows] = useState(null);
	const [more, setMore] = useState(false);
	const base = "/assets?keyword=" + encodeURIComponent(kw) + (type ? "&assetTypeId=" + type : "") + (review ? "&moderationStatus=" + review : "") + (creator ? "&creatorId=" + creator : "") + (local ? "&localOnly=true" : "");
	const [, err, reload] = useLoad(() => api(base).then(d => { setRows(d.data); setMore(d.more); return d; }), [base]);
	const [run, busy] = useAction();
	const loadMore = () => run(async () => { const d = await api(base + "&after=" + rows[rows.length - 1].id); setRows(rows.concat(d.data)); setMore(d.more); });
	const listed = useMemo(() => rows && rows.map(a => ({ ...a, typeLabel: typeName(a.assetTypeId) })), [rows]);
	const [shown, th] = useSort(listed);
	const can = useCan();
	const nav = (k, v) => {
		const n = new URLSearchParams(q.toString());
		if (v) n.set(k, v); else n.delete(k);
		window.location.hash = "assets" + (n.toString() ? "?" + n.toString() : "");
	};

	return (
		<>
			<PageHead crumbs={[{ label: t("Content") }, { label: t("Assets") }]} title={t("Assets")}>
				{can("assets.upload") && <a className="btn btn-primary" href="#assets/upload">{t("Upload")}</a>}
			</PageHead>
			<Filters value={kw} placeholder={t("Name or asset id")} onSearch={v => nav("q", v)}>
				<select className="input input-auto" value={type} onChange={e => nav("type", e.target.value)} aria-label={t("Type")}>
					<option value="">{t("All types")}</option>
					{ASSET_TYPES.map(x => <option key={x.id} value={x.id}>{t(x.name)}</option>)}
				</select>
				<select className="input input-auto" value={review} onChange={e => nav("review", e.target.value)} aria-label={t("Review")}>
					<option value="">{t("Any review state")}</option>
					<option value="0">{t("Approved")}</option>
					<option value="1">{t("Pending review")}</option>
					<option value="2">{t("Rejected")}</option>
				</select>
				<Check checked={local} onChange={v => nav("local", v ? "1" : "")}>{t("Uploaded here")}</Check>
				{creator && <button type="button" className="btn btn-link" onClick={() => nav("creator", "")}>{t("Creator {id}", { id: creator })}</button>}
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !rows ? <Loading /> : rows.length === 0 ? <Empty>{t("No assets match.")}</Empty> : (
				<>
					<table className="grid">
						<thead><tr>{th("id", t("Asset id"), "num")}<th className="cell-thumb" />{th("name", t("Name"))}{th("typeLabel", t("Type"))}{th("creatorName", t("Creator"))}{th("currentVersion", t("Version"), "num")}{th("moderationStatus", t("Review"))}{th("created", t("Created"))}</tr></thead>
						<tbody>
							{shown.map(a => (
								<tr key={a.id} className={"clickable" + (a.moderationStatus === 2 ? " row-bad" : "")} onClick={rowOpen("assets/" + a.id)}>
									<td className="num mono"><a href={"#assets/" + a.id}>{a.id}</a></td>
									<td className="cell-thumb"><Thumb kind="Asset" id={a.id} px={24} /></td>
									<td>{a.name || <span className="muted">{t("(unnamed)")}</span>}{a.isUnlisted && <> <Status>{t("Unlisted")}</Status></>}</td>
									<td className="small">{a.typeLabel}</td>
									<td className="small">{a.creatorType === "Group" ? <a href={"#groups/" + a.creatorId}>{a.creatorName || a.creatorId}</a> : <a href={"#users/" + a.creatorId}>{a.creatorName || a.creatorId}</a>}</td>
									<td className="num mono">{a.currentVersion}</td>
									<td><ReviewStatus s={a.moderationStatus} /></td>
									<td className="small nowrap">{date(a.created)}</td>
								</tr>
							))}
						</tbody>
					</table>
					<div className="pager">
						<span className="pager-count">{t("Shown: {n}", { n: num(rows.length) })}</span>
						{more && <button type="button" className="btn btn-sm" disabled={busy} onClick={loadMore}>{t("Load more")}</button>}
					</div>
				</>
			)}
		</>
	);
}

export function AssetDetail({ id }) {
	const can = useCan();
	const [d, err, reload] = useLoad(() => api("/assets/" + id), [id]);
	const [tab, setTab] = useState("details");
	const [bust, setBust] = useState(0);
	const crumbs = [{ label: t("Content") }, { label: t("Assets"), href: "#assets" }, { label: "#" + id }];
	if (err && !d) return <><PageHead crumbs={crumbs} title={t("Asset {id}", { id })} /><ErrorBox error={err} onRetry={reload} /></>;
	if (!d) return <><PageHead crumbs={crumbs} title={t("Asset {id}", { id })} /><Loading /></>;
	const a = d.asset;
	return (
		<>
			<PageHead crumbs={crumbs} title={a.name || t("(unnamed)")} sub={typeName(a.assetTypeId)}>
				<a className="btn" href={"/api/assets/" + a.id + "/content?download=true"}>{t("Download")}</a>
				{isShop(a.assetTypeId) && <a className="btn" href={"#catalog/" + (d.listing ? a.id : "new?asset=" + a.id)}>{d.listing ? t("Listing") : t("Create listing")}</a>}
				{isShop(a.assetTypeId) && <a className="btn" href={site("/catalog/" + a.id)} target="_blank" rel="noreferrer">{t("On site")}</a>}
			</PageHead>
			<Tabs active={tab} onChange={setTab} tabs={[
				{ key: "details", label: t("Details") },
				{ key: "versions", label: t("Versions"), count: d.versions ? d.versions.length : null },
				can("audit.view") && { key: "audit", label: t("Admin history") },
			]} />
			{tab === "details" && (
				<Cols>
					<Col>
						<Box title={t("Preview")} right={<Rerender kind="Asset" id={a.id} probe={"/api/assets/" + a.id + "/thumbnail.png?size=420x420"} onDone={setBust} />}><AssetPreview key={bust} asset={a} preview={d.preview} /></Box>
					</Col>
					<Col>
						<Box title={t("Asset")}>
							<KV rows={[
								[t("Asset id"), <Mono>{a.id}</Mono>],
								[t("Type"), typeName(a.assetTypeId)],
								[t("Creator"), a.creatorType === 2 ? <a href={"#groups/" + a.creatorId}>{d.creatorName || a.creatorId}</a> : <a href={"#users/" + a.creatorId}>{d.creatorName || a.creatorId}</a>],
								[t("Origin"), a.isLocal ? t("Uploaded here") : t("Imported from Roblox")],
								[t("Created"), dateTime(a.created)],
								[t("Updated"), dateTime(a.updated)],
								[t("Version"), num(a.currentVersion)],
								[t("Library"), a.isUnlisted ? t("Unlisted") : t("Listed")],
								[t("Review"), <ReviewStatus s={a.moderationStatus} />],
								a.moderatedBy && [t("Reviewed by"), <><a href={"#users/" + a.moderatedBy}>{d.moderatorName || a.moderatedBy}</a> <span className="muted small">{dateTime(a.moderatedAt)}</span></>],
								a.moderationNote && [t("Note"), a.moderationNote],
								[t("Owners"), num(d.copies)],
								[t("Wearing it"), num(d.wearing)],
								d.listing && [t("Listing"), <a href={"#catalog/" + a.id}>{d.listing.isForSale ? t("On sale, {price}", { price: robux(d.listing.priceRobux) }) : t("Off sale")}</a>],
								d.preview && d.preview.references && d.preview.references.length > 0 && [t("Uses"), d.preview.references.map(r => <a key={r} className="sep-comma" href={"#assets/" + r}>{r}</a>)],
							]} />
						</Box>
						<Decision asset={a} preview={d.preview} onDone={reload} />
						{can("assets.edit") && <EditForm a={a} onDone={reload} />}
					</Col>
				</Cols>
			)}
			{tab === "versions" && <Versions a={a} versions={d.versions || []} onDone={reload} />}
			{tab === "audit" && <Box title={t("Admin actions on this asset")} flush><AuditTable filter={{ targetType: "asset", targetId: String(a.id) }} /></Box>}
		</>
	);
}

function EditForm({ a, onDone }) {
	const [f, setF] = useState({ name: a.name, isUnlisted: a.isUnlisted });
	const [run, busy] = useAction();
	return (
		<Box title={t("Edit")}>
			<Form onSubmit={() => run(async () => { await api("/assets/" + a.id, { method: "PATCH", body: f }); onDone(); }, t("Saved."))}
				foot={<button className="btn btn-primary" type="submit" disabled={busy}>{t("Save")}</button>}>
				<Input label={t("Name")} value={f.name} onChange={v => setF({ ...f, name: v })} />
				<Row label={t("Library")}><Check checked={f.isUnlisted} onChange={v => setF({ ...f, isUnlisted: v })}>{t("Unlisted")}</Check></Row>
			</Form>
		</Box>
	);
}

function Versions({ a, versions, onDone }) {
	const can = useCan();
	const [ask, dialog] = useConfirm();
	const [run] = useAction();
	async function revert(v) {
		if (!await ask({ title: t("Revert"), body: t("Make version {v} the current version? This adds a new version with its content.", { v: v.version }), confirmText: t("Revert") })) return;
		await run(async () => { await api("/assets/" + a.id + "/revert", { method: "POST", body: { version: v.version } }); onDone(); }, t("Reverted."));
	}
	return (
		<>
		{can("assets.edit") && <NewVersion a={a} onDone={onDone} />}
		<Box title={t("Versions")} flush>
			{dialog}
			<table className="grid">
				<thead><tr><th className="num">{t("Version")}</th><th>{t("Created")}</th><th className="num">{t("Size")}</th><th>{t("Content hash")}</th><th /></tr></thead>
				<tbody>
					{versions.slice().reverse().map(v => (
						<tr key={v.id} className={v.version === a.currentVersion ? "row-sel" : ""}>
							<td className="num mono">{v.version}</td>
							<td className="small nowrap">{dateTime(v.created)}</td>
							<td className="num mono">{bytes(v.size)}</td>
							<td className="mono small">{v.contentHash}</td>
							<td className="actions">
								<a className="btn btn-sm" href={"/api/assets/" + a.id + "/content?download=true&version=" + v.version}>{t("Download")}</a>
								{can("assets.edit") && v.version !== a.currentVersion && <button type="button" className="btn btn-sm" onClick={() => revert(v)}>{t("Revert")}</button>}
							</td>
						</tr>
					))}
				</tbody>
			</table>
		</Box>
		</>
	);
}

// new content for this asset, swapped in as one step. expectedVersion is the version shown here: when someone changed
// the asset meanwhile the server answers 409 and nothing is stored on top
function NewVersion({ a, onDone }) {
	const [file, setFile] = useState(null);
	const [patch, setPatch] = useState(true);
	const [progress, setProgress] = useState(null);
	const [ask, dialog] = useConfirm();
	const [run, busy] = useAction();
	const [inputKey, setInputKey] = useState(0);

	async function go() {
		if (!file) return;
		if (!await ask({ title: t("Upload new version"), body: t("Replace the content of version {v} with {file}? The old versions stay and can be reverted to.", { v: a.currentVersion, file: file.name }), confirmText: t("Upload") })) return;
		await run(async () => {
			const form = new FormData();
			form.append("file", file);
			form.append("expectedVersion", String(a.currentVersion));
			form.append("patch", patch ? "true" : "false");
			setProgress(0);
			try {
				const r = await upload("/assets/" + a.id + "/versions", form, setProgress);
				setFile(null);
				setInputKey(k => k + 1);
				onDone();
				return r;
			} finally { setProgress(null); }
		}, r => t("Version {v} is now current.", { v: r.version }));
	}

	return (
		<Box title={t("Upload new version")}>
			{dialog}
			<Form onSubmit={go} foot={
				<button className="btn btn-primary" type="submit" disabled={busy || !file}>{progress !== null ? t("Uploading {p}%", { p: Math.round(progress * 100) }) : t("Upload")}</button>
			}>
				<Row label={t("File")} hint={t("Name, type, creator and listing stay as they are.")}>
					<input key={inputKey} type="file" className="input-file" onChange={e => setFile(e.target.files[0] || null)} />
					{file && <span className="muted small"> {bytes(file.size)}</span>}
				</Row>
				<Row label=""><Check checked={patch} onChange={setPatch}>{t("Rewrite asset links like uploads do")}</Check></Row>
			</Form>
		</Box>
	);
}

export function Upload() {
	const can = useCan();
	const [file, setFile] = useState(null);
	const [f, setF] = useState({ name: "", assetTypeId: "8", assetId: "", list: true, price: "0", forSale: true, description: "", unlisted: false });
	const [progress, setProgress] = useState(null);
	const [run, busy] = useAction();
	const shop = isShop(Number(f.assetTypeId));
	const set = (k, v) => setF(o => ({ ...o, [k]: v }));
	const baseName = file ? file.name.replace(/\.[^.]+$/, "") : "";

	const go = () => run(async () => {
		if (f.assetId) {
			// an existing asset gets an atomic new version (keeps its name, creator, listing); an id we don't have yet
			// falls through to the plain upload, which creates it under that id
			const vf = new FormData();
			vf.append("file", file);
			setProgress(0);
			try {
				const r = await upload("/assets/" + f.assetId + "/versions", vf, setProgress);
				window.location.hash = "assets/" + f.assetId;
				return { assetId: f.assetId, ...r };
			} catch (e) {
				if (e.status !== 404) throw e;
			} finally { setProgress(null); }
		}
		const form = new FormData();
		form.append("file", file);
		form.append("name", f.name || baseName);
		form.append("assetTypeId", f.assetTypeId);
		if (f.assetId) form.append("assetId", f.assetId);
		form.append("list", shop && f.list && can("catalog.edit") ? "true" : "false");
		form.append("price", f.price || "0");
		form.append("forSale", f.forSale ? "true" : "false");
		form.append("description", f.description);
		form.append("unlisted", !shop && f.unlisted ? "true" : "false");
		setProgress(0);
		try {
			const r = await upload("/assets/upload", form, setProgress);
			window.location.hash = r.listing ? "catalog/" + r.assetId : "assets/" + r.assetId;
			return r;
		} finally { setProgress(null); }
	}, r => t("Stored as asset {id}.", { id: r.assetId }));

	return (
		<>
			<PageHead crumbs={[{ label: t("Content") }, { label: t("Assets"), href: "#assets" }, { label: t("Upload") }]} title={t("Upload")} />
			<Box title={t("File")}>
				<Form onSubmit={() => file && go()} foot={<>
					<button className="btn btn-primary" type="submit" disabled={busy || !file}>{progress !== null ? t("Uploading {p}%", { p: Math.round(progress * 100) }) : t("Upload")}</button>
					<a className="btn" href="#assets">{t("Cancel")}</a>
				</>}>
					<Row label={t("File")} hint={t("rbxm, rbxmx, mesh, png, jpg or ogg")}>
						<input type="file" className="input-file" onChange={e => setFile(e.target.files[0] || null)} />
						{file && <span className="muted small"> {bytes(file.size)}</span>}
					</Row>
					<Input label={t("Name")} value={f.name} placeholder={baseName} onChange={v => set("name", v)} />
					<Select label={t("Type")} value={f.assetTypeId} onChange={v => set("assetTypeId", v)} options={ASSET_TYPES.map(x => ({ value: String(x.id), label: t(x.name) }))} />
					<Input label={t("New version of")} size="sm" value={f.assetId} onChange={v => set("assetId", v.replace(/\D/g, ""))} placeholder={t("Asset id")} hint={t("Blank makes a new asset.")} />
					{!shop && <Row label={t("Library")}><Check checked={f.unlisted} onChange={v => set("unlisted", v)}>{t("Unlisted")}</Check></Row>}
					{shop && can("catalog.edit") && <>
						<Row label={t("Avatar shop")}><Check checked={f.list} onChange={v => set("list", v)}>{t("Create a listing")}</Check></Row>
						{f.list && <>
							<Input label={t("Price (R$)")} type="number" min="0" size="sm" value={f.price} onChange={v => set("price", v)} />
							<TextArea label={t("Description")} value={f.description} onChange={v => set("description", v)} rows={3} />
							<Row label=""><Check checked={f.forSale} onChange={v => set("forSale", v)}>{t("For sale")}</Check></Row>
						</>}
					</>}
				</Form>
			</Box>
		</>
	);
}
