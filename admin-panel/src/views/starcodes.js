import React, { useEffect, useState } from "react";
import { api } from "../api";
import { t, num, dateTime } from "../i18n";
import { PageHead, Box, Cols, Col, Form, Input, Status, Loading, Empty, ErrorBox, Filters, useLoad, useCan, useAction, useConfirm, Thumb } from "../components/ui";

const money = cents => "$" + (cents / 100).toFixed(2);

// star codes: a creator gets 5% of the price of every purchase made with their code as Roblox Credit, paid on top by the site
export default function StarCodes({ q }) {
	const can = useCan();
	const search = q.get("q") || "";
	const [d, err, reload] = useLoad(() => api("/starcodes?search=" + encodeURIComponent(search)), [search]);
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	const nav = v => { window.location.hash = "starcodes" + (v ? "?q=" + encodeURIComponent(v) : ""); };

	async function toggle(s) {
		if (s.active && !await ask({ title: t("Turn star code off"), body: t("Nobody can use {code} while it's off.", { code: s.code }), confirmText: t("Turn off"), danger: true })) return;
		await run(async () => { await api("/starcodes/" + s.id + "/active", { method: "POST", body: { active: !s.active } }); reload(); }, s.active ? t("Turned off.") : t("Turned on."));
	}

	return (
		<>
			{dialog}
			<PageHead crumbs={[{ label: t("Payments") }, { label: t("Star codes") }]} title={t("Star codes")}
				sub={t("Purchases made with a star code pay its creator {pct} of the price as Rophix Credit, on top of what the buyer gets.", { pct: "5%" })} />
			{can("starcodes.manage") && <Cols><Col narrow><CreateForm onDone={reload} /></Col><Col /></Cols>}
			<Filters value={search} placeholder={t("Code, creator id or note")} onSearch={nav} />
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("No star codes.")}</Empty> : (
				<table className="grid">
					<thead><tr>
						<th>{t("Code")}</th><th className="cell-thumb" /><th>{t("Creator")}</th><th>{t("Status")}</th><th className="num">{t("Uses")}</th>
						<th className="num">{t("Credit paid")}</th><th>{t("Last used")}</th><th>{t("Note")}</th><th>{t("Made")}</th><th />
					</tr></thead>
					<tbody>
						{d.data.map(s => (
							<tr key={s.id}>
								<td className="mono">{s.code}</td>
								<td className="cell-thumb"><Thumb kind="AvatarHeadshot" id={s.userId} size="48x48" px={24} /></td>
								<td><a href={"#users/" + s.userId}>{s.userName || s.userId}</a></td>
								<td>{s.active ? <Status kind="good">{t("On")}</Status> : <Status kind="bad">{t("Off")}</Status>}</td>
								<td className="num mono">{num(s.uses)}</td>
								<td className="num mono">{money(s.cents)}</td>
								<td className="small nowrap">{s.lastUsed ? dateTime(s.lastUsed) : ""}</td>
								<td className="small">{s.note || ""}</td>
								<td className="small nowrap">{dateTime(s.created)}<div className="muted">{s.createdByName || s.createdBy}</div></td>
								<td className="actions">{can("starcodes.manage") && <button type="button" className="btn btn-sm" disabled={busy} onClick={() => toggle(s)}>{s.active ? t("Turn off") : t("Turn on")}</button>}</td>
							</tr>
						))}
					</tbody>
				</table>
			)}
		</>
	);
}

function CreateForm({ onDone }) {
	const [f, setF] = useState({ code: "", userId: "", note: "" });
	const [who, setWho] = useState(null);   // the creator's name, false when there's no such user
	const [run, busy] = useAction();
	const set = (k, v) => setF(x => ({ ...x, [k]: v }));
	const id = parseInt(f.userId, 10) || 0;
	useEffect(() => {
		setWho(null);
		if (id <= 0) return;
		const tm = setTimeout(() => api("/users/" + id).then(u => setWho(u.name)).catch(() => setWho(false)), 300);
		return () => clearTimeout(tm);
	}, [id]);
	const code = f.code.toUpperCase().replace(/[^A-Z0-9]/g, "");
	const ok = code.length >= 2 && code.length <= 32 && id > 0 && who;
	const make = () => ok && run(async () => {
		const r = await api("/starcodes", { method: "POST", body: { code, userId: id, note: f.note.trim() || null } });
		setF({ code: "", userId: "", note: "" });
		onDone();
		return r;
	}, r => t("Star code {code} made.", { code: r.code }));
	return (
		<Box title={t("Give a star code")}>
			<Form onSubmit={make} foot={<button className="btn btn-primary" type="submit" disabled={busy || !ok}>{t("Make star code")}</button>}>
				<Input label={t("Code")} value={f.code} onChange={v => set("code", v)} maxLength={32} hint={code ? code : t("2 to 32 letters and digits.")} />
				<Input label={t("Creator user id")} value={f.userId} inputMode="numeric" onChange={v => set("userId", v.replace(/\D/g, ""))}
					hint={who ? who : who === false ? t("No such user.") : null} />
				<Input label={t("Note")} value={f.note} onChange={v => set("note", v)} maxLength={200} />
			</Form>
		</Box>
	);
}

// Premium bought at checkout, renewed monthly from Roblox Credit (economy Premium.cs)
const SUB_KIND = { Active: "good", Lapsed: "warn", Ended: "grey" };

export function Subscriptions({ q }) {
	const status = q.get("status") || "";
	const [d, err, reload] = useLoad(() => api("/subscriptions?status=" + status), [status]);
	const nav = v => { window.location.hash = "subscriptions" + (v ? "?status=" + v : ""); };
	return (
		<>
			<PageHead crumbs={[{ label: t("Payments") }, { label: t("Premium") }]} title={t("Premium subscriptions")}
				sub={d ? Object.entries(d.counts).map(([k, n]) => t(k) + ": " + num(n)).join(", ") : null} />
			<Filters>
				<select className="input input-auto" value={status} onChange={e => nav(e.target.value)} aria-label={t("Status")}>
					<option value="">{t("All")}</option>
					<option value="Active">{t("Active")}</option>
					<option value="Lapsed">{t("Lapsed")}</option>
					<option value="Ended">{t("Ended")}</option>
				</select>
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("No subscriptions.")}</Empty> : (
				<table className="grid">
					<thead><tr>
						<th className="cell-thumb" /><th>{t("User")}</th><th>{t("Plan")}</th><th>{t("Status")}</th><th>{t("Renews")}</th>
						<th>{t("Renewal")}</th><th className="num">{t("Credit")}</th><th>{t("Since")}</th>
					</tr></thead>
					<tbody>
						{d.data.map(s => (
							<tr key={s.userId}>
								<td className="cell-thumb"><Thumb kind="AvatarHeadshot" id={s.userId} size="48x48" px={24} /></td>
								<td><a href={"#users/" + s.userId}>{s.userName || s.userId}</a></td>
								<td>{s.name} <span className="small muted">{money(s.price)}</span></td>
								<td><Status kind={SUB_KIND[s.status]}>{t(s.status)}</Status>{s.membershipOn !== (s.status === "Active") && <span className="small muted"> {t("(syncing)")}</span>}</td>
								<td className="small nowrap">{s.status === "Active" ? dateTime(s.renewsOn) : ""}</td>
								<td>{s.status !== "Active" ? "" : s.autoRenew ? t("On") : <Status kind="warn">{t("Cancelled")}</Status>}</td>
								<td className={"num mono" + (s.status === "Active" && s.autoRenew && s.credit < s.price ? " text-bad" : "")}>{money(s.credit)}</td>
								<td className="small nowrap">{dateTime(s.started)}</td>
							</tr>
						))}
					</tbody>
				</table>
			)}
		</>
	);
}
