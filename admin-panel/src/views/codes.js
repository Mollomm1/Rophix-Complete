import React, { useEffect, useState } from "react";
import { api } from "../api";
import { t, num, dateTime } from "../i18n";
import {
	PageHead, Box, Cols, Col, KV, Form, Row, Input, Status, Loading, Empty, ErrorBox, Pager, Filters, Notice, Modal, Thumb,
	useLoad, useCan, useAction, useConfirm
} from "../components/ui";

// Promo codes (a custom code, many uses, each account once) and toy codes (generated, single use, in batches like gift
// cards). Both give Robux and/or items and are redeemed on /redeem with the gift cards. Economy: BillingController.Codes.cs
const STATUS_KIND = { Active: "good", Unused: "good", Redeemed: "blue", Disabled: "bad", Expired: "warn", UsedUp: "grey" };
const STATUS_LABEL = { Active: "Active", Unused: "Unused", Redeemed: "Redeemed", Disabled: "Off", Expired: "Expired", UsedUp: "Used up" };
const MAX_ITEMS = 10;

const ids = text => Array.from(new Set((text.match(/\d+/g) || []).map(Number).filter(n => n > 0)));
const toIso = v => v ? new Date(v).toISOString() : null;

function Gives({ robux, items }) {
	return (
		<span className="code-gives">
			{robux > 0 && <span className="nowrap">{num(robux)} {t("Rophux")}</span>}
			{items.map(i => (
				<a key={i.assetId} className="code-item" href={"#assets/" + i.assetId} title={i.name}>
					<Thumb kind="Asset" id={i.assetId} px={20} /> {i.name}
				</a>
			))}
		</span>
	);
}

// asset ids, one per line or comma separated, with their names looked up as you type
function ItemsField({ value, onChange }) {
	const list = ids(value);
	const [names, setNames] = useState({});
	useEffect(() => {
		const todo = list.filter(id => names[id] === undefined).slice(0, MAX_ITEMS);
		if (!todo.length) return;
		const tm = setTimeout(() => todo.forEach(id =>
			api("/codes/asset/" + id).then(a => setNames(n => ({ ...n, [id]: a.name }))).catch(() => setNames(n => ({ ...n, [id]: false })))), 300);
		return () => clearTimeout(tm);
	}, [value]); // eslint-disable-line react-hooks/exhaustive-deps
	const bad = list.filter(id => names[id] === false);
	return (
		<Row label={t("Items")} hint={list.length > MAX_ITEMS ? t("Up to {n} items.", { n: MAX_ITEMS }) : bad.length ? t("No such asset: {ids}", { ids: bad.join(", ") }) : t("Asset ids, optional.")}>
			<textarea className="input mono" rows={2} value={value} onChange={e => onChange(e.target.value)} placeholder="1365767, 63690008" />
			{list.length > 0 && <div className="small muted">{list.slice(0, MAX_ITEMS).map(id => names[id] ? names[id] : names[id] === false ? "?" + id : "…").join(" · ")}</div>}
		</Row>
	);
}

function itemsOk(text) {
	const l = ids(text);
	return l.length <= MAX_ITEMS;
}

// ---- promo codes

export function PromoCodes({ q }) {
	const can = useCan();
	const search = q.get("q") || "";
	const [d, err, reload] = useLoad(() => api("/promocodes?search=" + encodeURIComponent(search)), [search]);
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	const [edit, setEdit] = useState(null);
	const [who, setWho] = useState(null);
	const nav = v => { window.location.hash = "promocodes" + (v ? "?q=" + encodeURIComponent(v) : ""); };

	async function toggle(p) {
		if (!p.disabled && !await ask({ title: t("Turn promo code off"), body: t("Nobody can redeem {code} while it's off.", { code: p.code }), confirmText: t("Turn off"), danger: true })) return;
		await run(async () => { await api("/promocodes/" + p.id, { method: "POST", body: { disabled: !p.disabled } }); reload(); }, p.disabled ? t("Turned on.") : t("Turned off."));
	}

	return (
		<>
			{dialog}
			<PageHead crumbs={[{ label: t("Payments") }, { label: t("Promo codes") }]} title={t("Promo codes")}
				sub={t("A code anyone can redeem once on the redeem page, for Rophux, items or both, until it runs out of uses or expires.")} />
			{can("promocodes.manage") && <Cols><Col narrow><PromoForm onDone={reload} /></Col><Col /></Cols>}
			<Filters value={search} placeholder={t("Code or note")} onSearch={nav} />
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("No promo codes.")}</Empty> : (
				<table className="grid">
					<thead><tr>
						<th>{t("Code")}</th><th>{t("Gives")}</th><th>{t("Status")}</th><th className="num">{t("Uses")}</th><th>{t("Expires")}</th>
						<th>{t("Last used")}</th><th>{t("Note")}</th><th>{t("Made")}</th><th />
					</tr></thead>
					<tbody>
						{d.data.map(p => (
							<tr key={p.id}>
								<td className="mono">{p.code}</td>
								<td><Gives robux={p.robux} items={p.items} /></td>
								<td><Status kind={STATUS_KIND[p.status]}>{t(STATUS_LABEL[p.status])}</Status></td>
								<td className="num mono"><a href="#" onClick={e => { e.preventDefault(); setWho(p); }}>{num(p.uses)}</a>{p.maxUses != null && <span className="muted"> / {num(p.maxUses)}</span>}</td>
								<td className="small nowrap">{p.expires ? dateTime(p.expires) : ""}</td>
								<td className="small nowrap">{p.lastUsed ? dateTime(p.lastUsed) : ""}</td>
								<td className="small">{p.note || ""}</td>
								<td className="small nowrap">{dateTime(p.created)}<div className="muted">{p.createdByName || p.createdBy}</div></td>
								<td className="actions">{can("promocodes.manage") && <>
									<button type="button" className="btn btn-sm" disabled={busy} onClick={() => setEdit(p)}>{t("Change")}</button>
									<button type="button" className="btn btn-sm" disabled={busy} onClick={() => toggle(p)}>{p.disabled ? t("Turn on") : t("Turn off")}</button>
								</>}</td>
							</tr>
						))}
					</tbody>
				</table>
			)}
			{edit && <PromoEdit p={edit} onClose={() => setEdit(null)} onDone={() => { setEdit(null); reload(); }} />}
			{who && <PromoUsers p={who} onClose={() => setWho(null)} />}
		</>
	);
}

function PromoForm({ onDone }) {
	const [f, setF] = useState({ code: "", robux: "", items: "", maxUses: "", expires: "", note: "" });
	const [run, busy] = useAction();
	const set = (k, v) => setF(x => ({ ...x, [k]: v }));
	const code = f.code.toUpperCase().replace(/[^A-Z0-9]/g, "");
	const robux = Math.max(0, parseInt(f.robux, 10) || 0);
	const uses = parseInt(f.maxUses, 10) || 0;
	const ok = code.length >= 2 && code.length <= 32 && (robux > 0 || ids(f.items).length > 0) && itemsOk(f.items) && (f.maxUses === "" || uses >= 1);
	const make = () => ok && run(async () => {
		const r = await api("/promocodes", { method: "POST", body: { code, robux, assetIds: ids(f.items), maxUses: f.maxUses === "" ? null : uses, expires: toIso(f.expires), note: f.note.trim() || null } });
		setF({ code: "", robux: "", items: "", maxUses: "", expires: "", note: "" });
		onDone();
		return r;
	}, r => t("Promo code {code} made.", { code: r.code }));
	return (
		<Box title={t("Make a promo code")}>
			<Form onSubmit={make} foot={<button className="btn btn-primary" type="submit" disabled={busy || !ok}>{t("Make promo code")}</button>}>
				<Input label={t("Code")} value={f.code} onChange={v => set("code", v)} maxLength={40} hint={code ? code : t("2 to 32 letters and digits.")} />
				<Input label={t("Rophux")} type="number" min="0" step="1" size="sm" value={f.robux} onChange={v => set("robux", v)} hint={t("Optional.")} />
				<ItemsField value={f.items} onChange={v => set("items", v)} />
				<Input label={t("Uses")} type="number" min="1" step="1" size="sm" value={f.maxUses} onChange={v => set("maxUses", v)} hint={t("How many accounts can redeem it. Empty: no limit.")} />
				<Row label={t("Expires")} hint={t("Optional.")}>
					<input className="input input-auto" type="datetime-local" value={f.expires} onChange={e => set("expires", e.target.value)} />
				</Row>
				<Input label={t("Note")} value={f.note} onChange={v => set("note", v)} maxLength={200} />
			</Form>
		</Box>
	);
}

// stored as utc, edited in local time
function localInput(iso) {
	if (!iso) return "";
	const d = new Date(/Z$|[+-]\d\d:\d\d$/.test(iso) ? iso : iso + "Z");
	const p = n => String(n).padStart(2, "0");
	return d.getFullYear() + "-" + p(d.getMonth() + 1) + "-" + p(d.getDate()) + "T" + p(d.getHours()) + ":" + p(d.getMinutes());
}

function PromoEdit({ p, onClose, onDone }) {
	const [uses, setUses] = useState(p.maxUses == null ? "" : String(p.maxUses));
	const [expires, setExpires] = useState(localInput(p.expires));
	const [run, busy] = useAction();
	const n = parseInt(uses, 10) || 0;
	const ok = uses === "" || n >= 1;
	const save = () => ok && run(async () => {
		await api("/promocodes/" + p.id, { method: "POST", body: { maxUses: uses === "" ? null : n, unlimited: uses === "", expires: toIso(expires), noExpiry: !expires } });
		onDone();
	}, t("Saved."));
	return (
		<Modal title={p.code} onClose={onClose} foot={<>
			<button type="button" className="btn" onClick={onClose}>{t("Cancel")}</button>
			<button type="button" className="btn btn-primary" disabled={busy || !ok} onClick={save}>{t("Save")}</button>
		</>}>
			<Form onSubmit={save}>
				<Input label={t("Uses")} type="number" min="1" step="1" size="sm" value={uses} onChange={setUses}
					hint={t("Used {n} times so far. Empty: no limit.", { n: num(p.uses) })} />
				<Row label={t("Expires")} hint={t("Empty: never.")}>
					<input className="input input-auto" type="datetime-local" value={expires} onChange={e => setExpires(e.target.value)} />
				</Row>
			</Form>
		</Modal>
	);
}

function PromoUsers({ p, onClose }) {
	const [page, setPage] = useState(1);
	const [d, err, reload] = useLoad(() => api("/promocodes/" + p.id + "/redemptions?page=" + page), [page]);
	return (
		<Modal title={t("Redeemed {code}", { code: p.code })} onClose={onClose}>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("Nobody yet.")}</Empty> : (
				<>
					<table className="grid">
						<thead><tr><th className="cell-thumb" /><th>{t("User")}</th><th>{t("Date")}</th></tr></thead>
						<tbody>
							{d.data.map(r => (
								<tr key={r.userId}>
									<td className="cell-thumb"><Thumb kind="AvatarHeadshot" id={r.userId} size="48x48" px={24} /></td>
									<td><a href={"#users/" + r.userId} onClick={onClose}>{r.userName || r.userId}</a></td>
									<td className="small nowrap">{dateTime(r.created)}</td>
								</tr>
							))}
						</tbody>
					</table>
					<Pager page={page} total={d.total} size={50} onPage={setPage} />
				</>
			)}
		</Modal>
	);
}

// ---- toy codes

export function ToyCodes({ q, batchId }) {
	return batchId ? <ToyBatch key={batchId} id={batchId} q={q} /> : <ToyBatches />;
}

function ToyBatches() {
	const can = useCan();
	const [page, setPage] = useState(1);
	const [made, setMade] = useState(null);
	const [d, err, reload] = useLoad(() => api("/toycodes/batches?page=" + page), [page]);
	const s = d && d.stats;
	return (
		<>
			<PageHead crumbs={[{ label: t("Payments") }, { label: t("Toy codes") }]} title={t("Toy codes")}
				sub={t("Single-use codes made in batches, like the ones in a toy's box. Every code of a batch gives the same Rophux and items.")} />
			<Cols>
				{can("toycodes.create") && <Col narrow><ToyForm onMade={r => { setMade(r); reload(); }} /></Col>}
				<Col>
					<Box title={t("Totals")}>
						{!s ? <Loading /> : <KV rows={[
							[t("Codes made"), num(s.codes)],
							[t("Redeemed"), num(s.redeemed || 0)],
							[t("Rophux given"), num(s.robuxRedeemed)],
						]} />}
					</Box>
				</Col>
			</Cols>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("No toy codes.")}</Empty> : (
				<>
					<table className="grid">
						<thead><tr>
							<th>{t("Batch")}</th><th>{t("Gives")}</th><th className="num">{t("Redeemed")}</th><th>{t("Expires")}</th><th>{t("Note")}</th><th>{t("Made")}</th>
						</tr></thead>
						<tbody>
							{d.data.map(b => (
								<tr key={b.id}>
									<td className="small mono"><a href={"#toycodes/" + b.id}>{b.batch}</a></td>
									<td><Gives robux={b.robux} items={b.items} /></td>
									<td className="num mono">{num(b.redeemed)} / {num(b.count)}{b.off > 0 && <div className="small text-bad">{t("{n} off", { n: num(b.off) })}</div>}</td>
									<td className="small nowrap">{b.expires ? dateTime(b.expires) : ""}</td>
									<td className="small">{b.note || ""}</td>
									<td className="small nowrap">{dateTime(b.created)}<div className="muted">{b.createdByName || b.createdBy}</div></td>
								</tr>
							))}
						</tbody>
					</table>
					<Pager page={page} total={d.total} size={50} onPage={setPage} />
				</>
			)}
			{made && <MadeCodes r={made} onClose={() => setMade(null)} />}
		</>
	);
}

function ToyForm({ onMade }) {
	const [f, setF] = useState({ count: "10", robux: "", items: "", expires: "", note: "" });
	const [run, busy] = useAction();
	const set = (k, v) => setF(x => ({ ...x, [k]: v }));
	const count = Math.max(0, parseInt(f.count, 10) || 0);
	const robux = Math.max(0, parseInt(f.robux, 10) || 0);
	const ok = count >= 1 && count <= 1000 && (robux > 0 || ids(f.items).length > 0) && itemsOk(f.items);
	const make = () => ok && run(async () => {
		const r = await api("/toycodes", { method: "POST", body: { count, robux, assetIds: ids(f.items), expires: toIso(f.expires), note: f.note.trim() || null } });
		onMade(r);
		return r;
	}, r => t("Codes made: {n}.", { n: num(r.codes.length) }));
	return (
		<Box title={t("Make toy codes")}>
			<Form onSubmit={make} foot={<button className="btn btn-primary" type="submit" disabled={busy || !ok}>{count > 1 ? t("Make {n} codes", { n: num(count) }) : t("Make code")}</button>}>
				<Input label={t("How many")} type="number" min="1" max="1000" size="sm" value={f.count} onChange={v => set("count", v)} hint={t("Up to 1000 at a time.")} />
				<Input label={t("Rophux")} type="number" min="0" step="1" size="sm" value={f.robux} onChange={v => set("robux", v)} hint={t("Optional.")} />
				<ItemsField value={f.items} onChange={v => set("items", v)} />
				<Row label={t("Expires")} hint={t("Optional. Unredeemed codes stop working then.")}>
					<input className="input input-auto" type="datetime-local" value={f.expires} onChange={e => set("expires", e.target.value)} />
				</Row>
				<Input label={t("Note")} value={f.note} onChange={v => set("note", v)} maxLength={200} hint={t("The toy line, a giveaway ...")} />
			</Form>
		</Box>
	);
}

function ToyBatch({ id, q }) {
	const can = useCan();
	const search = q.get("q") || "";
	const [page, setPage] = useState(1);
	const [d, err, reload] = useLoad(() => api("/toycodes/batches/" + id + "?page=" + page + "&search=" + encodeURIComponent(search)), [page, search]);
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	const nav = v => { window.location.hash = "toycodes/" + id + (v ? "?q=" + encodeURIComponent(v) : ""); };

	async function toggle(c) {
		await run(async () => { await api("/toycodes/" + c.id + "/disabled", { method: "POST", body: { disabled: !c.disabled } }); reload(); }, c.disabled ? t("Turned on.") : t("Turned off."));
	}
	async function killBatch() {
		if (!await ask({ title: t("Turn batch off"), body: t("Turn off every unused code of this batch?"), confirmText: t("Turn off"), danger: true })) return;
		await run(async () => { const r = await api("/toycodes/batches/" + id + "/disable", { method: "POST" }); reload(); return r; }, r => t("Codes turned off: {n}.", { n: num(r.disabled) }));
	}

	return (
		<>
			{dialog}
			<PageHead crumbs={[{ label: t("Payments") }, { label: t("Toy codes"), href: "#toycodes" }, { label: t("Batch") }]} title={t("Toy code batch")}
				sub={d ? t("Codes: {n}", { n: num(d.total) }) : null} />
			<Filters value={search} placeholder={t("Last 4 of the code, code or user id")} onSearch={nav}>
				{can("toycodes.manage") && <button type="button" className="btn btn-sm btn-danger" disabled={busy} onClick={killBatch}>{t("Turn batch off")}</button>}
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("No codes.")}</Empty> : (
				<>
					<table className="grid">
						<thead><tr><th className="num">{t("Id")}</th><th>{t("Code")}</th><th>{t("Status")}</th><th>{t("Redeemed by")}</th><th /></tr></thead>
						<tbody>
							{d.data.map(c => {
								const st = c.redeemedBy ? "Redeemed" : c.disabled ? "Disabled" : "Unused";
								return (
									<tr key={c.id}>
										<td className="num mono">{c.id}</td>
										<td className="mono">····-····-{c.codeHint}</td>
										<td><Status kind={STATUS_KIND[st]}>{t(STATUS_LABEL[st])}</Status></td>
										<td>{c.redeemedBy ? <><a href={"#users/" + c.redeemedBy}>{c.redeemedByName || c.redeemedBy}</a> <span className="small muted">{dateTime(c.redeemed)}</span></> : ""}</td>
										<td className="actions">{can("toycodes.manage") && !c.redeemedBy &&
											<button type="button" className="btn btn-sm" disabled={busy} onClick={() => toggle(c)}>{c.disabled ? t("Turn on") : t("Turn off")}</button>}</td>
									</tr>
								);
							})}
						</tbody>
					</table>
					<Pager page={page} total={d.total} size={100} onPage={setPage} />
				</>
			)}
		</>
	);
}

// the only time the codes exist outside the people who get them
function MadeCodes({ r, onClose }) {
	const text = r.codes.map(c => c.code).join("\n");
	const gives = [r.robux > 0 ? num(r.robux) + " Rophux" : null].concat(r.items.map(i => i.name)).filter(Boolean).join(", ");
	const csv = () => {
		const cell = v => /[",\n]/.test(v) ? '"' + v.replace(/"/g, '""') + '"' : v;
		const rows = ["id,code,gives,batch"].concat(r.codes.map(c => [c.id, c.code, cell(gives), r.batch].join(",")));
		const a = document.createElement("a");
		a.href = URL.createObjectURL(new Blob([rows.join("\r\n")], { type: "text/csv" }));
		a.download = "toycodes-" + r.batch + ".csv";
		a.click();
		setTimeout(() => URL.revokeObjectURL(a.href), 1000);
	};
	return (
		<Modal title={t("New toy codes")} onClose={onClose} wide foot={<>
			<button type="button" className="btn" onClick={() => navigator.clipboard && navigator.clipboard.writeText(text)}>{t("Copy")}</button>
			<button type="button" className="btn" onClick={csv}>{t("Download CSV")}</button>
			<button type="button" className="btn btn-primary" onClick={onClose}>{t("Done")}</button>
		</>}>
			<Notice kind="warn">{t("Save these codes now: they are not stored and can't be shown again.")}</Notice>
			<p className="small muted">{t("Batch {batch}, {n} codes, each gives {gives}.", { batch: r.batch, n: num(r.codes.length), gives })}</p>
			<textarea className="input mono" readOnly rows={Math.min(14, r.codes.length + 1)} value={text} style={{ width: "100%" }} onFocus={e => e.target.select()} />
		</Modal>
	);
}
