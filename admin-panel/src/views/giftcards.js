import React, { useState } from "react";
import { api } from "../api";
import { t, num, dateTime } from "../i18n";
import {
	PageHead, Box, Cols, Col, KV, Form, Row, Input, Select, Status, Loading, Empty, ErrorBox, Pager, Filters, Notice, Modal,
	useLoad, useCan, useAction, useConfirm, Mono
} from "../components/ui";

// Roblox Cards (gift cards): credit ($) or Robux. Economy keeps only each code's hash, so a batch's codes are shown once,
// right after it is made (copy them or download the csv then)
const money = cents => "$" + (cents / 100).toFixed(2);
const worth = c => c.kind === "Robux" ? num(c.value) + " " + t("Rophux") : money(c.value);
const STATUS_KIND = { Unused: "good", Redeemed: "blue", Disabled: "bad", Expired: "warn" };

// PIN formats, as printed on the card; the list only knows the last 4
const FORMATS = [
	{ value: "RI", label: "RI-XXXX-XXXX-XXXX-XXXX" },
	{ value: "RB", label: "RBXXXXXXXXXXXX" },
	{ value: "Numeric", label: "1234567890" },
];
const masked = c => c.format === "Numeric" ? "······" + c.codeHint
	: c.format === "RB" ? "RB········" + c.codeHint
	: c.format === "RI" ? "RI-····-····-····-" + c.codeHint
	: "····-····-" + c.codeHint;

export default function GiftCards({ q }) {
	const can = useCan();
	const status = q.get("status") || "";
	const search = q.get("q") || "";
	const batch = q.get("batch") || "";
	const [page, setPage] = useState(1);
	const [made, setMade] = useState(null);
	const [d, err, reload] = useLoad(() => api("/giftcards?page=" + page + "&status=" + status + "&search=" + encodeURIComponent(search) + "&batch=" + encodeURIComponent(batch)), [page, status, search, batch]);
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	const nav = (k, v) => {
		const n = new URLSearchParams(q.toString());
		if (v) n.set(k, v); else n.delete(k);
		window.location.hash = "giftcards" + (n.toString() ? "?" + n.toString() : "");
	};

	async function toggle(c) {
		const off = !c.disabled;
		if (off && !await ask({ title: t("Turn card off"), body: t("Nobody can redeem it while it's off."), confirmText: t("Turn off"), danger: true })) return;
		await run(async () => { await api("/giftcards/" + c.id + "/disabled", { method: "POST", body: { disabled: off } }); reload(); }, off ? t("Turned off.") : t("Turned on."));
	}

	async function killBatch(b) {
		if (!await ask({ title: t("Turn batch off"), body: t("Turn off every unused card of batch {batch}?", { batch: b }), confirmText: t("Turn off"), danger: true })) return;
		await run(async () => { const r = await api("/giftcards/batches/" + encodeURIComponent(b) + "/disable", { method: "POST" }); reload(); return r; }, r => t("Cards turned off: {n}.", { n: num(r.disabled) }));
	}

	const s = d && d.stats;
	return (
		<>
			{dialog}
			<PageHead crumbs={[{ label: t("Payments") }, { label: t("Gift cards") }]} title={t("Gift cards")} sub={d ? t("Cards: {n}", { n: num(d.total) }) : null} />
			<Cols>
				{can("giftcards.create") && <Col narrow><CreateForm onMade={r => { setMade(r); reload(); }} /></Col>}
				<Col>
					<Box title={t("Totals")}>
						{!s ? <Loading /> : <KV rows={[
							[t("Cards made"), num(s.cards)],
							[t("Redeemed"), num(s.redeemed)],
							[t("Credit"), money(s.creditRedeemed) + " / " + money(s.creditIssued) + " " + t("redeemed")],
							[t("Rophux"), num(s.robuxRedeemed) + " / " + num(s.robuxIssued) + " " + t("redeemed")],
						]} />}
					</Box>
				</Col>
			</Cols>
			<Filters value={search} placeholder={t("Last 4 of the code, note, batch, card or user id")} onSearch={v => nav("q", v)}>
				<select className="input input-auto" value={status} onChange={e => nav("status", e.target.value)} aria-label={t("Status")}>
					<option value="">{t("All")}</option>
					<option value="unused">{t("Unused")}</option>
					<option value="redeemed">{t("Redeemed")}</option>
					<option value="disabled">{t("Off")}</option>
					<option value="expired">{t("Expired")}</option>
				</select>
				{batch && <button type="button" className="btn btn-sm" onClick={() => nav("batch", "")}>{t("Batch {batch}", { batch })} ✕</button>}
				{batch && can("giftcards.manage") && <button type="button" className="btn btn-sm btn-danger" disabled={busy} onClick={() => killBatch(batch)}>{t("Turn batch off")}</button>}
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("No cards.")}</Empty> : (
				<>
					<table className="grid">
						<thead><tr>
							<th className="num">{t("Id")}</th><th>{t("Code")}</th><th>{t("Worth")}</th><th>{t("Status")}</th><th>{t("Redeemed by")}</th>
							<th>{t("Note")}</th><th>{t("Batch")}</th><th>{t("Made")}</th><th>{t("Expires")}</th><th />
						</tr></thead>
						<tbody>
							{d.data.map(c => (
								<tr key={c.id}>
									<td className="num mono">{c.id}</td>
									<td className="mono nowrap">{masked(c)}</td>
									<td>{worth(c)}</td>
									<td><Status kind={STATUS_KIND[c.status]}>{t(c.status === "Disabled" ? "Off" : c.status)}</Status></td>
									<td>{c.redeemedBy ? <><a href={"#users/" + c.redeemedBy}>{c.redeemedByName || c.redeemedBy}</a> <span className="small muted">{dateTime(c.redeemed)}</span></> : ""}</td>
									<td className="small">{c.note || ""}</td>
									<td className="small mono"><a href={"#giftcards?batch=" + encodeURIComponent(c.batch || "")}>{c.batch}</a></td>
									<td className="small nowrap">{dateTime(c.created)}<div className="muted">{c.createdByName || c.createdBy}</div></td>
									<td className="small nowrap">{c.expires ? dateTime(c.expires) : ""}</td>
									<td className="actions">
										{can("giftcards.manage") && !c.redeemedBy && (
											<button type="button" className="btn btn-sm" disabled={busy} onClick={() => toggle(c)}>{c.disabled ? t("Turn on") : t("Turn off")}</button>
										)}
									</td>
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

function CreateForm({ onMade }) {
	const [f, setF] = useState({ kind: "Credit", format: "RI", value: "10", count: "1", note: "", expires: "" });
	const [run, busy] = useAction();
	const set = (k, v) => setF(x => ({ ...x, [k]: v }));
	const count = Math.max(0, parseInt(f.count, 10) || 0);
	const value = f.kind === "Robux" ? Math.round(Number(f.value) || 0) : Math.round((Number(f.value) || 0) * 100);
	const ok = count >= 1 && count <= 1000 && value > 0;
	const make = () => ok && run(async () => {
		const r = await api("/giftcards", {
			method: "POST",
			body: { kind: f.kind, format: f.format, value, count, note: f.note.trim() || null, expires: f.expires ? new Date(f.expires).toISOString() : null }
		});
		onMade(r);
		return r;
	}, r => t("Cards made: {n}.", { n: num(r.cards.length) }));
	return (
		<Box title={t("Make cards")}>
			<Form onSubmit={make} foot={<button className="btn btn-primary" type="submit" disabled={busy || !ok}>{count > 1 ? t("Make {n} cards", { n: num(count) }) : t("Make card")}</button>}>
				<Select label={t("Kind")} value={f.kind} onChange={v => set("kind", v)}
					options={[{ value: "Credit", label: t("Rophix Credit ($)") }, { value: "Robux", label: t("Rophux") }]} />
				<Input label={f.kind === "Robux" ? t("Rophux") : t("Amount ($)")} type="number" min={f.kind === "Robux" ? "1" : "0.01"} step={f.kind === "Robux" ? "1" : "0.01"} size="sm"
					value={f.value} onChange={v => set("value", v)} />
				<Select label={t("PIN format")} value={f.format} onChange={v => set("format", v)} options={FORMATS} />
				<Input label={t("How many")} type="number" min="1" max="1000" size="sm" value={f.count} onChange={v => set("count", v)} hint={t("Up to 1000 at a time.")} />
				<Input label={t("Note")} value={f.note} onChange={v => set("note", v)} maxLength={200} hint={t("Who they're for, a giveaway ...")} />
				<Row label={t("Expires")} hint={t("Optional. Unredeemed cards stop working then.")}>
					<input className="input input-auto" type="datetime-local" value={f.expires} onChange={e => set("expires", e.target.value)} />
				</Row>
			</Form>
		</Box>
	);
}

// the only time the codes exist outside the people who get them
function MadeCodes({ r, onClose }) {
	const text = r.cards.map(c => c.code).join("\n");
	const csv = () => {
		const val = r.kind === "Robux" ? r.value + " Rophux" : money(r.value);
		const rows = ["id,code,worth,batch"].concat(r.cards.map(c => [c.id, c.code, val, r.batch].join(",")));
		const a = document.createElement("a");
		a.href = URL.createObjectURL(new Blob([rows.join("\r\n")], { type: "text/csv" }));
		a.download = "giftcards-" + r.batch + ".csv";
		a.click();
		setTimeout(() => URL.revokeObjectURL(a.href), 1000);
	};
	return (
		<Modal title={t("New cards")} onClose={onClose} wide foot={<>
			<button type="button" className="btn" onClick={() => navigator.clipboard && navigator.clipboard.writeText(text)}>{t("Copy")}</button>
			<button type="button" className="btn" onClick={csv}>{t("Download CSV")}</button>
			<button type="button" className="btn btn-primary" onClick={onClose}>{t("Done")}</button>
		</>}>
			<Notice kind="warn">{t("Save these codes now: they are not stored and can't be shown again.")}</Notice>
			<p className="small muted">{t("Batch {batch}, {n} cards, each worth {worth}.", { batch: r.batch, n: num(r.cards.length), worth: r.kind === "Robux" ? num(r.value) + " Rophux" : money(r.value) })}</p>
			<textarea className="input mono" readOnly rows={Math.min(14, r.cards.length + 1)} value={text} style={{ width: "100%" }} onFocus={e => e.target.select()} />
		</Modal>
	);
}
