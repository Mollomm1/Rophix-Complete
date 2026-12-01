import React, { useEffect, useMemo, useState } from "react";
import { api, site, thumbUrl } from "../api";
import { t, num, robux, date, dateTime, ago } from "../i18n";
import {
	PageHead, Box, Cols, Col, KV, Form, Row, Input, TextArea, Select, Check, Thumb, Status, Loading, Empty, ErrorBox, Pager, Filters,
	useFlash, useSort, rowOpen, useConfirm, useLoad, useCan, useMe, useAction, Tabs, Notice, Mono, Rerender
} from "../components/ui";
import { Viewer3d } from "../components/viewer";
import { typeName, ASSET_TYPES } from "../types";
import { AuditTable } from "./access";

// what a punishment means right now
export function modKind(m) {
	if (!m) return "good";
	if (m.type === "Delete" || (m.endDate && new Date(m.endDate + (String(m.endDate).endsWith("Z") ? "" : "Z")) > new Date())) return "bad";
	return "warn";
}

const PUNISH = { Reminder: "Reminder", Warn: "Warning", Warning: "Warning", Ban1Day: "Banned 1 day", Ban3Days: "Banned 3 days", Ban7Days: "Banned 7 days", Ban14Days: "Banned 14 days", Delete: "Deleted" };
export const punishName = type => t(PUNISH[type] || type);

export function modLabel(m) {
	if (!m) return t("Active");
	if (m.type === "Delete") return m.purgedAt ? t("Deleted, purged") : t("Deleted");
	if (m.endDate) return modKind(m) === "bad" ? punishName(m.type) : t("Ban ended, not reactivated");
	return punishName(m.type);
}

export function ModStatus({ m }) {
	return <Status kind={modKind(m)} title={m && m.reason ? m.reason : undefined}>{modLabel(m)}</Status>;
}

// --- list

export default function Users({ q }) {
	const me = useMe();
	const keyword = q.get("q") || "";
	const filter = q.get("filter") || "";
	const sort = q.get("sort") || "";
	const [page, setPage] = useState(1);
	const size = (me.preferences && me.preferences.pageSize) || 50;
	const [data, err, reload] = useLoad(() => api("/users?page=" + page + "&pageSize=" + size + "&keyword=" + encodeURIComponent(keyword) + "&filter=" + filter + "&sort=" + sort), [page, keyword, filter, sort]);
	const listed = useMemo(() => data && data.data.map(u => ({ ...u, statusLabel: modLabel(u.moderation) })), [data]);
	const [rows, th] = useSort(listed);
	const nav = (k, v) => {
		const n = new URLSearchParams(q.toString());
		if (v) n.set(k, v); else n.delete(k);
		window.location.hash = "users" + (n.toString() ? "?" + n.toString() : "");
	};

	return (
		<>
			<PageHead crumbs={[{ label: t("Users") }, { label: t("User search") }]} title={t("User search")} sub={data ? t("Users: {n}", { n: num(data.total) }) : null} />
			<Filters value={keyword} placeholder={t("Id, username, display name or Discord")} onSearch={v => nav("q", v)}>
				<select className="input input-auto" value={filter} onChange={e => nav("filter", e.target.value)} aria-label={t("Filter")}>
					<option value="">{t("Everyone")}</option>
					<option value="moderated">{t("Moderated")}</option>
					<option value="premium">{t("Premium")}</option>
					<option value="unclaimed">{t("Unclaimed")}</option>
					<option value="admins">{t("Admins")}</option>
					<option value="discord">{t("Discord linked")}</option>
				</select>
				<select className="input input-auto" value={sort} onChange={e => nav("sort", e.target.value)} aria-label={t("Sort")}>
					<option value="">{t("Newest first")}</option>
					<option value="oldest">{t("Oldest first")}</option>
					<option value="name">{t("Username")}</option>
				</select>
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !data ? <Loading /> : data.data.length === 0 ? <Empty>{t("No users match.")}</Empty> : (
				<>
					<table className="grid">
						<thead><tr>{th("id", t("Id"), "num")}<th className="cell-thumb" />{th("name", t("Username"))}{th("displayName", t("Display name"))}{th("discordUsername", t("Discord"))}{th("robux", t("Rophux"), "num")}{th("created", t("Created"))}{th("statusLabel", t("Status"))}</tr></thead>
						<tbody>
							{rows.map(u => (
								<tr key={u.id} className={"clickable" + (u.moderation && modKind(u.moderation) === "bad" ? " row-bad" : "")} onClick={rowOpen("users/" + u.id)}>
									<td className="num mono">{u.id}</td>
									<td className="cell-thumb"><Thumb kind="AvatarHeadshot" id={u.id} size="48x48" px={24} /></td>
									<td><a href={"#users/" + u.id}>{u.name}</a></td>
									<td>{u.displayName}</td>
									<td>{u.discordId ? <DiscordLink id={u.discordId} name={u.discordUsername} /> : null}</td>
									<td className="num mono">{num(u.robux)}</td>
									<td className="small">{date(u.created)}</td>
									<td>
										<ModStatus m={u.moderation} />
										{u.premium && <> <Status kind="blue">{t("Premium")}</Status></>}
										{!u.claimed && <> <Status>{t("Unclaimed")}</Status></>}
									</td>
								</tr>
							))}
						</tbody>
					</table>
					<Pager page={page} total={data.total} size={size} onPage={setPage} />
				</>
			)}
		</>
	);
}

// --- one user

export function UserDetail({ id, tab }) {
	const can = useCan();
	const [u, err, reload] = useLoad(() => api("/users/" + id), [id]);
	const active = tab || "overview";
	const go = k => { window.location.hash = "users/" + id + (k === "overview" ? "" : "/" + k); };
	const crumbs = [{ label: t("Users"), href: "#users" }, { label: u ? u.name : "#" + id }];

	if (err && !u) return <><PageHead crumbs={crumbs} title={t("User {id}", { id })} /><ErrorBox error={err} onRetry={reload} /></>;
	if (!u) return <><PageHead crumbs={crumbs} title={t("User {id}", { id })} /><Loading /></>;

	return (
		<>
			<PageHead crumbs={crumbs} title={u.name} sub={u.displayName !== u.name ? u.displayName : null}>
				<a className="btn" href={site("/users/" + u.id + "/profile")} target="_blank" rel="noreferrer">{t("Profile")}</a>
			</PageHead>
			{u.moderation && modKind(u.moderation) !== "good" && (
				<Notice kind={modKind(u.moderation) === "bad" ? "err" : "warn"}>
					{modLabel(u.moderation)}{u.moderation.endDate && modKind(u.moderation) === "bad" ? ", " + t("until {when}", { when: dateTime(u.moderation.endDate) }) : ""}{u.moderation.reason ? ". " + t("Reason: {reason}", { reason: u.moderation.reason }) : ""}
				</Notice>
			)}
			<Tabs active={active} onChange={go} tabs={[
				{ key: "overview", label: t("Overview") },
				{ key: "moderation", label: t("Moderation"), count: u.counts.punishments },
				{ key: "economy", label: t("Economy"), count: u.counts.transactions },
				{ key: "inventory", label: t("Inventory"), count: u.counts.items },
				{ key: "social", label: t("Social") },
				{ key: "creations", label: t("Creations"), count: (u.games || []).length },
				can("audit.view") && { key: "audit", label: t("Admin history") },
			]} />
			{active === "overview" && <Overview u={u} reload={reload} />}
			{active === "moderation" && <ModerationTab u={u} reload={reload} />}
			{active === "economy" && <EconomyTab u={u} reload={reload} />}
			{active === "inventory" && <InventoryTab u={u} reload={reload} />}
			{active === "social" && <SocialTab u={u} />}
			{active === "creations" && <CreationsTab u={u} />}
			{active === "audit" && <Box title={t("Admin actions on this user")} flush><AuditTable filter={{ targetType: "user", targetId: String(u.id) }} /></Box>}
		</>
	);
}

function Overview({ u, reload }) {
	const can = useCan();
	const [show3d, setShow3d] = useState(false);
	const [bust, setBust] = useState(0);
	const gender = { 2: t("Male"), 3: t("Female") }[u.gender] || t("Unknown");
	return (
		<Cols>
			<Col narrow>
				<Box title={t("Avatar")} right={<><Rerender kind="User" id={u.id} probe={thumbUrl("Avatar", u.id, "420x420")} onDone={setBust} /> <button type="button" className="btn btn-sm" onClick={() => setShow3d(v => !v)}>{show3d ? t("2D") : t("3D")}</button></>}>
					<div className="center">
						{show3d ? <Viewer3d key={bust} src={"/users/" + u.id + "/avatar-3d"} size={260} /> : <Thumb kind="Avatar" id={u.id} size="420x420" px={260} link bust={bust} />}
					</div>
				</Box>
				<Wearing u={u} />
			</Col>
			<Col>
				<Box title={t("Account")}>
					<KV rows={[
						[t("User id"), <Mono>{u.id}</Mono>],
						[t("Username"), u.name],
						[t("Display name"), u.displayName],
						[t("Created"), dateTime(u.created) + " (" + ago(u.created) + ")"],
						[t("Rophux"), <Mono>{robux(u.robux)}</Mono>],
						[t("Status"), <ModStatus m={u.moderation} />],
						[t("Membership"), u.premium ? <Status kind="blue">{t("Premium since {when}", { when: date(u.premiumSince) })}</Status> : t("None")],
						[t("Login"), u.claimed ? t("Has a password") : <Status>{t("Imported, no password")}</Status>],
						[t("Discord"), u.discordId ? <>
							<DiscordLink id={u.discordId} name={u.discordUsername} /> <Mono>{u.discordId}</Mono>
							{u.discordAccounts > 1 && <> <a href={"#discord/" + u.discordId}><Status kind="warn">{t("Accounts linked: {n}", { n: num(u.discordAccounts) })}</Status></a></>}
						</> : <span className="muted">{t("Not linked")}</span>],
						u.isAdmin && [t("Panel access"), <a href="#admins">{t("Admin")}</a>],
						[t("Birthdate"), u.birthdate],
						[t("Gender"), gender],
						[t("Language"), u.locale],
						[t("Site theme"), u.theme],
						[t("Blurb"), u.description ? <span className="prewrap">{u.description}</span> : null],
						u.servers && u.servers.length > 0 && [t("In game"), u.servers.map(s => <div key={s.id}><a href={"#games/" + s.universeId}>{t("Place {id}", { id: s.placeId })}</a> <span className="muted small mono">{s.id}</span></div>)],
					]} />
				</Box>
				{can("users.edit") && <RenameForm u={u} onDone={reload} />}
				{can("users.password") && <PasswordForm u={u} onDone={reload} />}
				{can("users.membership") && <MembershipForm u={u} onDone={reload} />}
				{can("users.message") && <MessageForm u={u} />}
				{can("users.badges") || can("users.view") ? <RobloxBadges u={u} /> : null}
			</Col>
		</Cols>
	);
}

function Wearing({ u }) {
	const [d] = useLoad(() => api("/users/" + u.id + "/wearing"), [u.id]);
	return (
		<Box title={t("Wearing")} flush>
			{!d ? <Loading /> : d.data.length === 0 ? <div className="pad muted">{t("Nothing.")}</div> : (
				<table className="grid">
					<tbody>
						{d.data.map(a => (
							<tr key={a.assetId}>
								<td className="cell-thumb"><Thumb kind="Asset" id={a.assetId} px={24} /></td>
								<td><a href={"#assets/" + a.assetId}>{a.name}</a></td>
								<td className="small muted">{typeName(a.assetTypeId)}</td>
							</tr>
						))}
					</tbody>
				</table>
			)}
		</Box>
	);
}

function RenameForm({ u, onDone }) {
	const [f, setF] = useState({ username: u.name, displayName: u.displayName });
	const [run, busy] = useAction();
	const changed = f.username.trim() !== u.name || f.displayName.trim() !== u.displayName;
	return (
		<Box title={t("Names")}>
			<Form onSubmit={() => changed && run(async () => {
				await api("/users/" + u.id + "/rename", { method: "POST", body: { username: f.username.trim() !== u.name ? f.username.trim() : "", displayName: f.displayName.trim() !== u.displayName ? f.displayName.trim() : "" } });
				onDone();
			}, t("Saved."))} foot={<button className="btn btn-primary" type="submit" disabled={busy || !changed}>{t("Save")}</button>}>
				<Input label={t("Username")} value={f.username} onChange={v => setF({ ...f, username: v })} maxLength={20} />
				<Input label={t("Display name")} value={f.displayName} onChange={v => setF({ ...f, displayName: v })} maxLength={20} />
			</Form>
		</Box>
	);
}

function PasswordForm({ u, onDone }) {
	const [pw, setPw] = useState("");
	const [run, busy] = useAction();
	return (
		<Box title={u.claimed ? t("Password") : t("Claim account")}>
			<Form onSubmit={() => pw.length >= 8 && run(async () => { await api("/users/" + u.id + "/password", { method: "POST", body: { password: pw } }); setPw(""); onDone(); },
				u.claimed ? t("Password changed for {name}.", { name: u.name }) : t("Claimed {name}.", { name: u.name }))}
				foot={<button className="btn btn-primary" type="submit" disabled={busy || pw.length < 8}>{u.claimed ? t("Set password") : t("Claim")}</button>}>
				<Input label={t("New password")} value={pw} onChange={setPw} autoComplete="new-password" hint={pw && pw.length < 8 ? t("At least 8 characters.") : null} />
			</Form>
		</Box>
	);
}

function MembershipForm({ u, onDone }) {
	const [run, busy] = useAction();
	return (
		<Box title={t("Membership")}>
			<Form>
				<Row label={t("Premium")}>
					<Check checked={u.premium} disabled={busy} onChange={v => run(async () => { await api("/users/" + u.id + "/membership", { method: "PUT", body: { premium: v } }); onDone(); }, v ? t("Premium on.") : t("Premium off."))}>
						{t("Has Premium")}
					</Check>
				</Row>
			</Form>
		</Box>
	);
}

function MessageForm({ u }) {
	const [f, setF] = useState({ subject: "", body: "" });
	const [run, busy] = useAction();
	return (
		<Box title={t("Send system message")}>
			<Form onSubmit={() => run(async () => { await api("/users/" + u.id + "/message", { method: "POST", body: f }); setF({ subject: "", body: "" }); }, t("Message sent."))}
				foot={<button className="btn btn-primary" type="submit" disabled={busy || !f.subject.trim() || !f.body.trim()}>{t("Send")}</button>}>
				<Input label={t("Subject")} value={f.subject} onChange={v => setF({ ...f, subject: v })} maxLength={100} />
				<TextArea label={t("Message")} value={f.body} onChange={v => setF({ ...f, body: v })} maxLength={5000} />
			</Form>
		</Box>
	);
}

// 2021 roblox badges; automatic ones only show their state
function RobloxBadges({ u }) {
	const can = useCan();
	const [rows, , reload] = useLoad(() => api("/users/" + u.id + "/roblox-badges").then(d => d.data || []), [u.id]);
	const [run, busy] = useAction();
	return (
		<Box title={t("Rophix badges")}>
			{!rows ? <Loading /> : (
				<div className="checks checks-grid">
					{rows.map(b => (
						<Check key={b.id} checked={b.held} disabled={b.automatic || busy || !can("users.badges")}
							onChange={() => run(async () => { await api("/users/" + u.id + "/roblox-badges/" + b.id, { method: b.granted ? "DELETE" : "POST" }); reload(); },
								b.granted ? t("Removed {badge}.", { badge: b.name }) : t("Awarded {badge}.", { badge: b.name }))}>
							{b.name}{b.automatic && <span className="muted"> ({t("automatic")})</span>}
						</Check>
					))}
				</div>
			)}
		</Box>
	);
}

// --- moderation tab

const REASONS = ["Inappropriate Content", "Harassment", "Bullying", "Discrimination", "Dating", "Exploiting", "Scamming",
	"Spam", "Personal Information", "Inappropriate Username", "Impersonation", "Profanity", "Other"];

function ModerationTab({ u, reload }) {
	const can = useCan();
	const [hist, , reloadHist] = useLoad(() => api("/users/" + u.id + "/punishments"), [u.id]);
	const done = () => { reload(); reloadHist(); };
	return (
		<>
			<Cols>
				<Col>{can("users.moderate") && <ModerateForm u={u} onDone={done} />}</Col>
				<Col>{can("servers.manage") && <KickForm u={u} />}</Col>
			</Cols>
			<History hist={hist} onDone={done} />
		</>
	);
}

function ModerateForm({ u, onDone }) {
	const me = useMe();
	const [types] = useLoad(() => api("/punishment-types").then(d => d.data || []), []);
	const [f, setF] = useState({ type: "Warning", reason: "", offensiveItem: "", moderatorNote: "" });
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	const self = String(u.id) === String(me.id);
	const tp = types && types.find(x => x.name === f.type);
	const harsh = f.type === "Delete" || /^Ban/.test(f.type);

	async function go() {
		if (!await ask({
			title: t("Moderate {name}", { name: u.name }),
			body: f.type === "Delete" ? t("Delete {name}? Their data is purged after the hold period and can not be restored.", { name: u.name }) : t("Apply {action} to {name}?", { action: punishName(f.type), name: u.name }),
			confirmText: t("Apply"), danger: harsh
		})) return;
		await run(async () => {
			await api("/users/" + u.id + "/punish", { method: "POST", body: f });
			setF({ type: f.type, reason: "", offensiveItem: "", moderatorNote: "" });
			onDone();
		}, t("Moderation applied to {name}.", { name: u.name }));
	}

	return (
		<Box title={t("Moderate")}>
			{dialog}
			{self ? <div className="muted">{t("You can not moderate yourself.")}</div> : (
				<Form onSubmit={go} foot={<button className={"btn " + (harsh ? "btn-danger" : "btn-primary")} type="submit" disabled={busy || !types}>{t("Apply")}</button>}>
					<Select label={t("Action")} value={f.type} onChange={v => setF({ ...f, type: v })} options={(types || []).map(x => ({ value: x.name, label: punishName(x.name) }))}
						hint={tp && tp.days ? t("Ends {when}", { when: dateTime(new Date(Date.now() + tp.days * 864e5)) }) : null} />
					<Row label={t("Reason")}>
						<input className="input" list="mod-reasons" value={f.reason} onChange={e => setF({ ...f, reason: e.target.value })} />
						<datalist id="mod-reasons">{REASONS.map(r => <option key={r} value={r} />)}</datalist>
					</Row>
					<Input label={t("Offensive item")} value={f.offensiveItem} onChange={v => setF({ ...f, offensiveItem: v })} />
					<TextArea label={t("Note to user")} value={f.moderatorNote} onChange={v => setF({ ...f, moderatorNote: v })} rows={3} />
				</Form>
			)}
		</Box>
	);
}

function KickForm({ u }) {
	const [msg, setMsg] = useState("");
	const [run, busy] = useAction();
	return (
		<Box title={t("Kick from games")}>
			{(!u.servers || u.servers.length === 0) && <div className="muted pad-b">{t("Not in a game right now.")}</div>}
			<Form onSubmit={() => run(() => api("/users/" + u.id + "/kick", { method: "POST", body: { message: msg } }), r => t("Servers kicked from: {n}.", { n: num(r.kicked) }))}
				foot={<button className="btn" type="submit" disabled={busy}>{t("Kick")}</button>}>
				<Input label={t("Message")} value={msg} onChange={setMsg} placeholder={t("You were kicked by a moderator.")} />
			</Form>
		</Box>
	);
}

function History({ hist, onDone }) {
	const can = useCan();
	const rows = useMemo(() => hist && hist.data.map(p => ({ ...p, state: p.pardonedAt ? "Pardoned" : p.reactivatedAt ? "Acknowledged" : "Active" })), [hist]);
	const [sorted, th] = useSort(rows);
	const [ask, dialog] = useConfirm();
	const [run] = useAction();

	async function pardon(p) {
		if (!await ask({ title: t("Pardon"), body: t("Pardon this punishment? The user gets access back right away."), confirmText: t("Pardon") })) return;
		await run(async () => { await api("/punishments/" + p.id + "/pardon", { method: "POST" }); onDone(); }, t("Pardoned."));
	}

	return (
		<Box title={t("Moderation history")} flush>
			{dialog}
			{!hist ? <Loading /> : hist.data.length === 0 ? <div className="pad muted">{t("No moderation history.")}</div> : (
				<table className="grid">
					<thead><tr>{th("id", t("Id"), "num")}{th("created", t("Date"))}{th("type", t("Action"))}{th("reason", t("Reason"))}{th("offensiveItem", t("Offensive item"))}{th("moderatorNote", t("Note"))}{th("moderatorId", t("By"), "num")}{th("endDate", t("Ends"))}{th("state", t("State"))}<th /></tr></thead>
					<tbody>
						{sorted.map(p => (
							<tr key={p.id} className={p.active ? "row-bad" : ""}>
								<td className="num mono">{p.id}</td>
								<td className="small nowrap">{dateTime(p.created)}</td>
								<td>{punishName(p.type)}</td>
								<td>{p.reason || ""}</td>
								<td className="small">{p.offensiveItem || ""}</td>
								<td className="small">{p.moderatorNote || ""}</td>
								<td className="num mono"><a href={"#users/" + p.moderatorId}>{p.moderatorId}</a></td>
								<td className="small nowrap">{p.endDate ? dateTime(p.endDate) : p.purgedAt ? t("Purged {when}", { when: dateTime(p.purgedAt) }) : p.purgeAfter ? t("Purges {when}", { when: dateTime(p.purgeAfter) }) : ""}</td>
								<td>{p.pardonedAt ? <Status title={dateTime(p.pardonedAt)}>{t("Pardoned")}</Status> : p.reactivatedAt ? <Status title={dateTime(p.reactivatedAt)}>{t("Acknowledged")}</Status> : <Status kind="bad">{t("Active")}</Status>}</td>
								<td className="actions">{p.active && !p.purgedAt && can("users.moderate") && <button type="button" className="btn btn-sm" onClick={() => pardon(p)}>{t("Pardon")}</button>}</td>
							</tr>
						))}
					</tbody>
				</table>
			)}
		</Box>
	);
}

// --- economy tab

function EconomyTab({ u, reload }) {
	const can = useCan();
	const [page, setPage] = useState(1);
	const [type, setType] = useState("");
	const [d, , reloadTx] = useLoad(() => api("/users/" + u.id + "/transactions?page=" + page + "&type=" + encodeURIComponent(type)), [u.id, page, type]);
	return (
		<>
			{can("users.robux") && <RobuxForm u={u} onDone={() => { reload(); reloadTx(); }} />}
			<Box title={t("Transactions")} flush right={d && d.types && (
				<select className="input input-auto" value={type} onChange={e => { setType(e.target.value); setPage(1); }} aria-label={t("Type")}>
					<option value="">{t("All types")}</option>
					{d.types.map(x => <option key={x} value={x}>{x}</option>)}
				</select>
			)}>
				<TxTable d={d} />
				{d && <Pager page={page} total={d.total} size={50} onPage={setPage} />}
			</Box>
		</>
	);
}

export function TxTable({ d, showUser }) {
	if (!d) return <Loading />;
	if (!d.data.length) return <div className="pad muted">{t("No transactions.")}</div>;
	return (
		<table className="grid">
			<thead><tr><th className="num">{t("Id")}</th><th>{t("Date")}</th>{showUser && <th>{t("User")}</th>}<th>{t("Type")}</th><th className="num">{t("Amount")}</th><th>{t("Item")}</th><th>{t("Other party")}</th></tr></thead>
			<tbody>
				{d.data.map(r => {
					const x = r.tx || r;
					return (
						<tr key={x.id}>
							<td className="num mono">{x.id}</td>
							<td className="small nowrap">{dateTime(x.created)}</td>
							{showUser && <td><a href={"#users/" + x.userId}>{r.userName || x.userId}</a></td>}
							<td>{x.type}{x.isPending && <> <Status kind="warn">{t("Pending")}</Status></>}</td>
							<td className={"num mono" + (x.amount < 0 ? " text-bad" : "")}>{num(x.amount)}</td>
							<td>{x.itemId ? <a href={"#assets/" + x.itemId}>{x.itemName || x.itemId}</a> : x.itemName || ""}{x.itemType && <span className="muted small"> {x.itemType}</span>}</td>
							<td>{x.agentId ? (x.agentType === "Group" ? <a href={"#groups/" + x.agentId}>{x.agentName || x.agentId}</a> : <a href={"#users/" + x.agentId}>{x.agentName || x.agentId}</a>) : x.agentName || ""}</td>
						</tr>
					);
				})}
			</tbody>
		</table>
	);
}

function RobuxForm({ u, onDone }) {
	const [amount, setAmount] = useState("");
	const [reason, setReason] = useState("");
	const [run, busy] = useAction();
	const go = sign => {
		const n = Math.abs(parseInt(amount, 10) || 0) * sign;
		if (!n) return;
		run(async () => {
			const r = await api("/users/" + u.id + "/robux", { method: "POST", body: { amount: n, reason } });
			setAmount(""); setReason("");
			onDone();
			return r;
		}, r => t("Balance is now {robux}.", { robux: robux(r && r.robux) }));
	};
	return (
		<Box title={t("Adjust Rophux")} right={<Mono>{robux(u.robux)}</Mono>}>
			<Form onSubmit={() => go(1)} foot={<>
				<button className="btn btn-primary" type="submit" disabled={busy || !amount}>{t("Add")}</button>
				<button className="btn" type="button" disabled={busy || !amount} onClick={() => go(-1)}>{t("Remove")}</button>
			</>}>
				<Input label={t("Amount")} type="number" min="1" size="sm" value={amount} onChange={setAmount} />
				<Input label={t("Reason")} value={reason} onChange={setReason} />
			</Form>
		</Box>
	);
}

// --- inventory tab

function InventoryTab({ u, reload }) {
	const can = useCan();
	const [page, setPage] = useState(1);
	const [type, setType] = useState("");
	const [kw, setKw] = useState("");
	const [d, , reloadInv] = useLoad(() => api("/users/" + u.id + "/inventory?page=" + page + (type ? "&assetTypeId=" + type : "") + "&keyword=" + encodeURIComponent(kw)), [u.id, page, type, kw]);
	const [ask, dialog] = useConfirm();
	const [run] = useAction();

	async function revoke(a) {
		if (!await ask({ title: t("Take item"), body: t("Take {item} away from {name}?", { item: a.name, name: u.name }), confirmText: t("Take"), danger: true })) return;
		await run(async () => { await api("/users/" + u.id + "/items/" + a.id, { method: "DELETE" }); reloadInv(); reload(); }, t("Taken."));
	}

	return (
		<>
			{dialog}
			{can("users.items") && <GrantForm u={u} onDone={() => { reloadInv(); reload(); }} />}
			<Box title={t("Inventory")} flush>
				<Filters value={kw} placeholder={t("Name or asset id")} onSearch={v => { setKw(v); setPage(1); }}>
					<select className="input input-auto" value={type} onChange={e => { setType(e.target.value); setPage(1); }} aria-label={t("Type")}>
						<option value="">{t("All types")}</option>
						{ASSET_TYPES.filter(x => x.shop).map(x => <option key={x.id} value={x.id}>{t(x.name)}</option>)}
					</select>
				</Filters>
				{!d ? <Loading /> : d.data.length === 0 ? <div className="pad muted">{t("No items.")}</div> : (
					<table className="grid">
						<thead><tr><th className="num">{t("Copy")}</th><th className="cell-thumb" /><th>{t("Item")}</th><th>{t("Type")}</th><th className="num">{t("Serial")}</th><th>{t("Acquired")}</th><th /></tr></thead>
						<tbody>
							{d.data.map(a => (
								<tr key={a.id}>
									<td className="num mono">{a.id}</td>
									<td className="cell-thumb"><Thumb kind="Asset" id={a.assetId} px={24} /></td>
									<td><a href={"#assets/" + a.assetId}>{a.name}</a>{a.isLimited && <> <Status kind="blue">{t("Limited")}</Status></>}</td>
									<td className="small">{typeName(a.assetTypeId)}</td>
									<td className="num mono">{a.serialNumber || ""}</td>
									<td className="small nowrap">{date(a.created)}</td>
									<td className="actions">{can("users.items") && <button type="button" className="btn btn-sm" onClick={() => revoke(a)}>{t("Take")}</button>}</td>
								</tr>
							))}
						</tbody>
					</table>
				)}
				{d && <Pager page={page} total={d.total} size={60} onPage={setPage} />}
			</Box>
		</>
	);
}

function GrantForm({ u, onDone }) {
	const [assetId, setAssetId] = useState("");
	const [run, busy] = useAction();
	return (
		<Box title={t("Give item")}>
			<Form onSubmit={() => assetId && run(async () => { await api("/users/" + u.id + "/grant", { method: "POST", body: { assetId: Number(assetId) } }); setAssetId(""); onDone(); }, t("Given."))}
				foot={<button className="btn btn-primary" type="submit" disabled={busy || !assetId}>{t("Give")}</button>}>
				<Row label={t("Asset id")}>
					<span className="inline">
						<input className="input input-sm" value={assetId} inputMode="numeric" onChange={e => setAssetId(e.target.value.replace(/\D/g, ""))} />
						{Number(assetId) > 0 && <Thumb kind="Asset" id={assetId} px={30} />}
					</span>
				</Row>
			</Form>
		</Box>
	);
}

// --- social / creations

function SocialTab({ u }) {
	const c = u.counts;
	return (
		<Cols>
			<Col>
				<Box title={t("Activity")}>
					<KV rows={[
						[t("Friends"), num(c.friends)], [t("Followers"), num(c.followers)], [t("Following"), num(c.following)],
						[t("Private messages sent"), num(c.messagesSent)], [t("Chat messages sent"), num(c.chatMessages)], [t("Trades"), num(c.trades)],
						[t("Games played"), num(c.plays)], [t("Badges"), num(c.badges)], [t("Uploads"), num(c.assets)],
					]} />
				</Box>
				<Box title={t("Username history")} flush>
					{u.usernameHistory.length === 0 ? <div className="pad muted">{t("Never changed.")}</div> : (
						<table className="grid"><tbody>{u.usernameHistory.map((h, i) => <tr key={i}><td>{h.username}</td><td className="small">{dateTime(h.changedAt)}</td><td className="small muted">{h.cause}</td></tr>)}</tbody></table>
					)}
				</Box>
				<Box title={t("Display name history")} flush>
					{u.displayNameHistory.length === 0 ? <div className="pad muted">{t("Never changed.")}</div> : (
						<table className="grid"><tbody>{u.displayNameHistory.map((h, i) => <tr key={i}><td>{h.displayName}</td><td className="small">{dateTime(h.changedAt)}</td><td className="small muted">{h.cause}</td></tr>)}</tbody></table>
					)}
				</Box>
			</Col>
			<Col>
				<Box title={t("Groups")} flush>
					{u.groups.length === 0 ? <div className="pad muted">{t("Not in any groups.")}</div> : (
						<table className="grid">
							<thead><tr><th>{t("Group")}</th><th>{t("Role")}</th><th className="num">{t("Rank")}</th></tr></thead>
							<tbody>{u.groups.map(g => (
								<tr key={g.id}>
									<td><a href={"#groups/" + g.id}>{g.name}</a>{g.ownerId === u.id && <> <Status kind="blue">{t("Owner")}</Status></>}{g.isPrimary && <> <Status>{t("Primary")}</Status></>}</td>
									<td>{g.role}</td><td className="num mono">{g.rank}</td>
								</tr>))}
							</tbody>
						</table>
					)}
				</Box>
			</Col>
		</Cols>
	);
}

function CreationsTab({ u }) {
	return (
		<>
			<Box title={t("Games")} flush>
				{u.games.length === 0 ? <div className="pad muted">{t("No games.")}</div> : (
					<table className="grid">
						<thead><tr><th className="num">{t("Id")}</th><th>{t("Name")}</th><th className="num">{t("Visits")}</th><th>{t("Access")}</th><th>{t("Created")}</th></tr></thead>
						<tbody>{u.games.map(g => (
							<tr key={g.id} className="clickable" onClick={rowOpen("games/" + g.id)}>
								<td className="num mono">{g.id}</td><td><a href={"#games/" + g.id}>{g.name}</a></td><td className="num mono">{num(g.visits)}</td>
								<td>{g.isActive ? <Status kind="good">{t("Public")}</Status> : <Status>{t("Private")}</Status>}</td><td className="small">{date(g.created)}</td>
							</tr>))}
						</tbody>
					</table>
				)}
			</Box>
			<Box title={t("Uploads")} right={<a href={"#assets?creator=" + u.id}>{t("All uploads")}</a>}>
				<div className="muted">{t("Assets: {n}", { n: num(u.counts.assets) })}</div>
			</Box>
		</>
	);
}

// --- discord accounts

// a discord account: its name (or id when the name isn't known yet), opens the accounts linked to it
export function DiscordLink({ id, name }) {
	return <a href={"#discord/" + id} title={t("Discord id {id}", { id })}>{name ? "@" + name : id}</a>;
}

export function DiscordAccounts({ q }) {
	const me = useMe();
	const keyword = q.get("q") || "";
	const sort = q.get("sort") || "";
	const [page, setPage] = useState(1);
	const size = (me.preferences && me.preferences.pageSize) || 50;
	const [data, err, reload] = useLoad(() => api("/discord?page=" + page + "&pageSize=" + size + "&keyword=" + encodeURIComponent(keyword) + "&sort=" + sort), [page, keyword, sort]);
	const [rows, th] = useSort(data && data.data);
	const nav = (k, v) => {
		const n = new URLSearchParams(q.toString());
		if (v) n.set(k, v); else n.delete(k);
		window.location.hash = "discord" + (n.toString() ? "?" + n.toString() : "");
	};
	return (
		<>
			<PageHead crumbs={[{ label: t("Users") }, { label: t("Discord accounts") }]} title={t("Discord accounts")} sub={data ? t("Linked Discord accounts: {n}", { n: num(data.total) }) : null} />
			<Filters value={keyword} placeholder={t("Discord name or id, or a linked username or user id")} onSearch={v => nav("q", v)}>
				<select className="input input-auto" value={sort} onChange={e => nav("sort", e.target.value)} aria-label={t("Sort")}>
					<option value="">{t("Most accounts first")}</option>
					<option value="newest">{t("Newest first")}</option>
					<option value="oldest">{t("Oldest first")}</option>
					<option value="name">{t("Discord name")}</option>
				</select>
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !data ? <Loading /> : data.data.length === 0 ? <Empty>{t("No Discord accounts match.")}</Empty> : (
				<>
					<table className="grid">
						<thead><tr>{th("discordUsername", t("Discord name"))}{th("discordId", t("Discord id"))}{th("accounts", t("Accounts"), "num")}{th("firstUserName", t("Oldest account"))}{th("lastCreated", t("Newest account created"))}</tr></thead>
						<tbody>
							{rows.map(d => (
								<tr key={d.discordId} className="clickable" onClick={rowOpen("discord/" + d.discordId)}>
									<td><DiscordLink id={d.discordId} name={d.discordUsername} /></td>
									<td className="mono small">{d.discordId}</td>
									<td className="num mono">{d.accounts > 1 ? <Status kind="warn">{num(d.accounts)}</Status> : num(d.accounts)}</td>
									<td><a href={"#users/" + d.firstUserId}>{d.firstUserName || d.firstUserId}</a></td>
									<td className="small">{date(d.lastCreated)}</td>
								</tr>
							))}
						</tbody>
					</table>
					<Pager page={page} total={data.total} size={size} onPage={setPage} />
				</>
			)}
		</>
	);
}

export function DiscordDetail({ id }) {
	const [d, err, reload] = useLoad(() => api("/discord/" + id), [id]);
	const listed = useMemo(() => d && d.data.map(u => ({ ...u, statusLabel: modLabel(u.moderation) })), [d]);
	const [rows, th] = useSort(listed);
	const title = d && d.discordUsername ? "@" + d.discordUsername : t("Discord {id}", { id });
	const crumbs = [{ label: t("Users") }, { label: t("Discord accounts"), href: "#discord" }, { label: title }];
	return (
		<>
			<PageHead crumbs={crumbs} title={title} sub={t("Discord id {id}", { id })}>
				<a className="btn" href={"https://discord.com/users/" + id} target="_blank" rel="noreferrer">{t("Open in Discord")}</a>
			</PageHead>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("No accounts are linked to this Discord account.")}</Empty> : (
				<Box title={t("Linked accounts: {n}", { n: num(d.data.length) })} flush>
					<table className="grid">
						<thead><tr>{th("id", t("Id"), "num")}<th className="cell-thumb" />{th("name", t("Username"))}{th("displayName", t("Display name"))}{th("robux", t("Rophux"), "num")}{th("created", t("Created"))}{th("statusLabel", t("Status"))}</tr></thead>
						<tbody>
							{rows.map((u, i) => (
								<tr key={u.id} className={"clickable" + (u.moderation && modKind(u.moderation) === "bad" ? " row-bad" : "")} onClick={rowOpen("users/" + u.id)}>
									<td className="num mono">{u.id}</td>
									<td className="cell-thumb"><Thumb kind="AvatarHeadshot" id={u.id} size="48x48" px={24} /></td>
									<td><a href={"#users/" + u.id}>{u.name}</a>{u.id === d.data[0].id && <> <Status kind="blue" title={t("Discord login picks this one by default.")}>{t("Default")}</Status></>}</td>
									<td>{u.displayName}</td>
									<td className="num mono">{num(u.robux)}</td>
									<td className="small">{dateTime(u.created)}</td>
									<td>
										<ModStatus m={u.moderation} />
										{!u.claimed && <> <Status>{t("Unclaimed")}</Status></>}
									</td>
								</tr>
							))}
						</tbody>
					</table>
				</Box>
			)}
		</>
	);
}

// --- moderation log (every punishment)

export function Punishments({ q }) {
	const active = q.get("active") === "1";
	const type = q.get("type") || "";
	const [page, setPage] = useState(1);
	const [d, err, reload] = useLoad(() => api("/punishments?page=" + page + "&activeOnly=" + active + "&type=" + type), [page, active, type]);
	const nav = (k, v) => {
		const n = new URLSearchParams(q.toString());
		if (v) n.set(k, v); else n.delete(k);
		window.location.hash = "punishments" + (n.toString() ? "?" + n.toString() : "");
	};
	return (
		<>
			<PageHead crumbs={[{ label: t("Users") }, { label: t("Moderation log") }]} title={t("Moderation log")} />
			<Filters>
				<Check checked={active} onChange={v => nav("active", v ? "1" : "")}>{t("Active only")}</Check>
				<select className="input input-auto" value={type} onChange={e => nav("type", e.target.value)} aria-label={t("Action")}>
					<option value="">{t("All actions")}</option>
					{Object.keys(PUNISH).filter(k => k !== "Warning").map(k => <option key={k} value={k}>{punishName(k)}</option>)}
				</select>
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("Nothing here.")}</Empty> : (
				<>
					<table className="grid">
						<thead><tr><th className="num">{t("Id")}</th><th>{t("Date")}</th><th>{t("User")}</th><th>{t("Action")}</th><th>{t("Reason")}</th><th>{t("By")}</th><th>{t("Ends")}</th><th>{t("State")}</th></tr></thead>
						<tbody>
							{d.data.map(p => {
								const live = !p.pardonedAt && !p.reactivatedAt && (p.type === "Delete" || !p.endDate || new Date(p.endDate + "Z") > new Date());
								return (
									<tr key={p.id} className={live ? "row-bad" : ""}>
										<td className="num mono">{p.id}</td>
										<td className="small nowrap">{dateTime(p.created)}</td>
										<td><a href={"#users/" + p.userId + "/moderation"}>{p.userName || p.userId}</a></td>
										<td>{punishName(p.type)}</td>
										<td>{p.reason}</td>
										<td><a href={"#users/" + p.moderatorId}>{p.moderatorName || p.moderatorId}</a></td>
										<td className="small nowrap">{p.endDate ? dateTime(p.endDate) : ""}</td>
										<td>{p.pardonedAt ? <Status>{t("Pardoned")}</Status> : p.reactivatedAt ? <Status>{t("Acknowledged")}</Status> : live ? <Status kind="bad">{t("Active")}</Status> : <Status>{t("Ended")}</Status>}</td>
									</tr>
								);
							})}
						</tbody>
					</table>
					<Pager page={page} total={d.total} size={50} onPage={setPage} />
				</>
			)}
		</>
	);
}
