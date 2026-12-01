import React, { useEffect, useState } from "react";
import { api } from "../api";
import { t, num, dateTime, ago } from "../i18n";
import {
	PageHead, Box, Form, Row, Input, Check, Status, Loading, Empty, ErrorBox, Pager, Filters, useLoad, useAction, useConfirm, useMe, Modal, Thumb, Notice
} from "../components/ui";

// permission names shown in the role editor
export const PERM_GROUP = {
	general: "General", users: "Users", moderation: "Moderation", catalog: "Catalog", assets: "Assets", games: "Games", groups: "Groups",
	economy: "Economy", payments: "Payments", content: "Content", client: "Client", system: "System", access: "Access",
};
export const PERM = {
	"dashboard.view": "See the dashboard", "stats.view": "See statistics", "audit.view": "See the audit log",
	"users.view": "Look up users", "users.edit": "Change usernames and display names", "users.password": "Set passwords and claim accounts", "users.robux": "Add and remove Rophux",
	"users.items": "Give and take items", "users.badges": "Award Rophix badges", "users.membership": "Change Premium", "users.moderate": "Punish and pardon users",
	"users.message": "Send system messages", "users.import": "Import Roblox users", "games.import": "Import Roblox games",
	"moderation.assets": "Review assets", "moderation.settings": "Change review settings", "moderation.reports": "Handle abuse reports", "ads.moderate": "Review user ads",
	"catalog.view": "See listings", "catalog.edit": "Edit listings", "bundles.edit": "Edit bundles", "catalog.scrape": "Scrape the Roblox catalog",
	"assets.view": "See assets", "assets.upload": "Upload assets", "assets.edit": "Rename, unlist and revert assets", "assets.import": "Import Roblox assets",
	"games.view": "See games", "games.edit": "Moderate games", "servers.view": "See game servers", "servers.manage": "Shut down servers and kick players", "servers.execute": "Run scripts on game servers",
	"groups.view": "See groups", "groups.edit": "Moderate groups",
	"economy.view": "See transactions and trades", "economy.edit": "Change group funds",
	"giftcards.view": "See gift cards", "giftcards.create": "Make gift cards", "giftcards.manage": "Turn gift cards off", "starcodes.view": "See star codes", "starcodes.manage": "Make and turn off star codes",
	"promocodes.view": "See promo codes", "promocodes.manage": "Make and change promo codes",
	"toycodes.view": "See toy codes", "toycodes.create": "Make toy codes", "toycodes.manage": "Turn toy codes off",
	"news.post": "Post news", "textfilter.edit": "Edit the chat filter",
	"flags.view": "See flags", "flags.edit": "Edit client flags", "siteflags.edit": "Edit site flags", "deploy.view": "See deployments", "deploy.publish": "Publish client builds",
	"system.view": "See services", "system.restart": "Restart services", "system.logs": "Read service logs", "thumbnails.manage": "Manage the thumbnail cache",
	"admins.manage": "Manage admins and roles", "settings.edit": "Change panel settings",
};

export function Admins() {
	const me = useMe();
	const [d, err, reload] = useLoad(() => api("/admins"), []);
	const [roles] = useLoad(() => api("/roles").then(r => r.data), []);
	const [add, setAdd] = useState({ userId: "", roleId: "" });
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	useEffect(() => { if (roles && !add.roleId) { const r = roles.find(x => !x.isSystem) || roles[0]; if (r) setAdd(a => ({ ...a, roleId: String(r.id) })); } }, [roles]);
	const save = (a, roleId, disabled) => run(async () => { await api("/admins/" + a.userId, { method: "PUT", body: { userId: a.userId, roleId: Number(roleId), disabled } }); reload(); me.setMe && api("/me").then(me.setMe); }, t("Saved."));
	async function remove(a) {
		if (!await ask({ title: t("Remove admin"), body: t("Take panel access away from {name}?", { name: a.name || a.userId }), confirmText: t("Remove"), danger: true })) return;
		await run(async () => { await api("/admins/" + a.userId, { method: "DELETE" }); reload(); }, t("Removed."));
	}
	async function resetMfa(a) {
		if (!await ask({ title: t("Reset two-step verification"), body: t("{name} sets up a new authenticator on their next visit.", { name: a.name || a.userId }), confirmText: t("Reset"), danger: true })) return;
		await run(async () => { await api("/admins/" + a.userId + "/mfa", { method: "DELETE" }); reload(); }, t("Saved."));
	}
	return (
		<>
			{dialog}
			<PageHead crumbs={[{ label: t("Access") }, { label: t("Admins") }]} title={t("Admins")} />
			<Box title={t("Add admin")}>
				<Form onSubmit={() => add.userId && run(async () => { await api("/admins/" + add.userId, { method: "PUT", body: { userId: Number(add.userId), roleId: Number(add.roleId), disabled: false } }); setAdd({ ...add, userId: "" }); reload(); }, t("Added."))}
					foot={<button type="submit" className="btn btn-primary" disabled={busy || !add.userId || !add.roleId}>{t("Add")}</button>}>
					<Input label={t("User id")} size="sm" value={add.userId} onChange={v => setAdd({ ...add, userId: v.replace(/\D/g, "") })} />
					<Row label={t("Role")}>
						<select className="input input-auto" value={add.roleId} onChange={e => setAdd({ ...add, roleId: e.target.value })}>
							{(roles || []).map(r => <option key={r.id} value={r.id}>{t(r.name)}</option>)}
						</select>
					</Row>
				</Form>
			</Box>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : (
				<table className="grid">
					<thead><tr><th className="cell-thumb" /><th>{t("User")}</th><th>{t("Role")}</th><th>{t("Status")}</th><th>{t("2FA")}</th><th>{t("Added")}</th><th>{t("Last seen")}</th><th /></tr></thead>
					<tbody>
						{d.data.map(a => (
							<tr key={a.userId} className={a.disabled ? "row-dim" : ""}>
								<td className="cell-thumb"><Thumb kind="AvatarHeadshot" id={a.userId} size="48x48" px={24} /></td>
								<td><a href={"#users/" + a.userId}>{a.name || a.userId}</a>{a.userId === me.id && <span className="muted"> ({t("you")})</span>}</td>
								<td>
									<select className="input input-auto" value={a.roleId} disabled={busy} onChange={e => save(a, e.target.value, a.disabled)} aria-label={t("Role")}>
										{(roles || []).map(r => <option key={r.id} value={r.id}>{t(r.name)}</option>)}
									</select>
								</td>
								<td>{a.disabled ? <Status>{t("Disabled")}</Status> : <Status kind="good">{t("Active")}</Status>}</td>
								<td>{a.mfa ? <Status kind="good">{t("On")}</Status> : <Status>{t("Not set up")}</Status>}</td>
								<td className="small nowrap">{dateTime(a.added)}{a.addedBy ? <> <span className="muted">{t("by {id}", { id: a.addedBy })}</span></> : null}</td>
								<td className="small nowrap">{a.lastSeen ? ago(a.lastSeen) : <span className="muted">{t("Never")}</span>}</td>
								<td className="actions">
									{a.userId !== me.id && <>
										<button type="button" className="btn btn-sm" disabled={busy} onClick={() => save(a, a.roleId, !a.disabled)}>{a.disabled ? t("Enable") : t("Disable")}</button>
										<button type="button" className="btn btn-sm" disabled={busy} onClick={() => remove(a)}>{t("Remove")}</button>
										{a.mfa && <button type="button" className="btn btn-sm" disabled={busy} onClick={() => resetMfa(a)}>{t("Reset 2FA")}</button>}
									</>}
								</td>
							</tr>
						))}
					</tbody>
				</table>
			)}
		</>
	);
}

export function Roles() {
	const [d, err, reload] = useLoad(() => api("/roles").then(r => r.data), []);
	const [perms] = useLoad(() => api("/permissions").then(r => r.data), []);
	const [edit, setEdit] = useState(null);
	const [run] = useAction();
	const [ask, dialog] = useConfirm();
	async function remove(r) {
		if (!await ask({ title: t("Delete role"), body: t("Delete the {role} role?", { role: t(r.name) }), confirmText: t("Delete"), danger: true })) return;
		await run(async () => { await api("/roles/" + r.id, { method: "DELETE" }); reload(); }, t("Deleted."));
	}
	return (
		<>
			{dialog}
			{edit && perms && <RoleEditor role={edit} perms={perms} onClose={() => setEdit(null)} onDone={() => { setEdit(null); reload(); }} />}
			<PageHead crumbs={[{ label: t("Access") }, { label: t("Roles") }]} title={t("Roles")}>
				<button type="button" className="btn btn-primary" onClick={() => setEdit({ id: 0, name: "", permissions: [] })}>{t("New role")}</button>
			</PageHead>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : (
				<table className="grid">
					<thead><tr><th>{t("Role")}</th><th className="num">{t("Admins")}</th><th>{t("Permissions")}</th><th /></tr></thead>
					<tbody>
						{d.map(r => (
							<tr key={r.id}>
								<td>{t(r.name)}</td>
								<td className="num mono">{num(r.members)}</td>
								<td className="small">{r.permissions.includes("*") ? t("Everything") : t("Permissions: {n}", { n: num(r.permissions.length) })}</td>
								<td className="actions">{!r.isSystem && <>
									<button type="button" className="btn btn-sm" onClick={() => setEdit(r)}>{t("Edit")}</button>
									<button type="button" className="btn btn-sm" disabled={r.members > 0} onClick={() => remove(r)}>{t("Delete")}</button>
								</>}</td>
							</tr>
						))}
					</tbody>
				</table>
			)}
		</>
	);
}

function RoleEditor({ role, perms, onClose, onDone }) {
	const me = useMe();
	const [name, setName] = useState(role.name);
	const [set, setSet] = useState(new Set(role.permissions));
	const [run, busy] = useAction();
	const toggle = (k, on) => setSet(s => { const n = new Set(s); if (on) n.add(k); else n.delete(k); return n; });
	const save = () => run(async () => {
		const body = { name, permissions: [...set] };
		if (role.id) await api("/roles/" + role.id, { method: "PUT", body }); else await api("/roles", { method: "POST", body });
		onDone();
	}, t("Saved."));
	return (
		<Modal wide title={role.id ? t("Edit {role}", { role: t(role.name) }) : t("New role")} onClose={onClose} foot={<>
			<button type="button" className="btn btn-primary" disabled={busy || name.trim().length < 2} onClick={save}>{t("Save")}</button>
			<button type="button" className="btn" onClick={onClose}>{t("Cancel")}</button>
		</>}>
			<Form><Input label={t("Name")} value={name} onChange={setName} maxLength={64} /></Form>
			<div className="perm-grid">
				{perms.map(g => (
					<fieldset key={g.group} className="perm-group">
						<legend>
							<Check checked={g.keys.every(k => set.has(k))} onChange={on => g.keys.forEach(k => me.permissions.includes(k) && toggle(k, on))}>{t(PERM_GROUP[g.group] || g.group)}</Check>
						</legend>
						{g.keys.map(k => (
							<Check key={k} checked={set.has(k)} disabled={!me.permissions.includes(k)} onChange={on => toggle(k, on)}>{t(PERM[k] || k)}</Check>
						))}
					</fieldset>
				))}
			</div>
		</Modal>
	);
}

// --- audit log

export function AuditTable({ filter, page: p0 }) {
	const [page, setPage] = useState(p0 || 1);
	const [open, setOpen] = useState(null);
	const qs = new URLSearchParams({ ...filter, page: String(page) }).toString();
	const [d, err, reload] = useLoad(() => api("/audit?" + qs), [qs]);
	if (err) return <ErrorBox error={err} onRetry={reload} />;
	if (!d) return <Loading />;
	if (d.data.length === 0) return <div className="pad muted">{t("No admin actions recorded.")}</div>;
	return (
		<>
			<table className="grid audit">
				<thead><tr><th>{t("When")}</th><th>{t("Admin")}</th><th>{t("Action")}</th><th>{t("Target")}</th><th className="num">{t("Result")}</th><th>{t("Address")}</th><th /></tr></thead>
				<tbody>
					{d.data.map(a => (
						<React.Fragment key={a.id}>
							<tr className={"clickable" + (a.status >= 400 ? " row-bad" : "") + (open === a.id ? " row-sel" : "")} onClick={() => setOpen(open === a.id ? null : a.id)}>
								<td className="small nowrap" title={dateTime(a.created)}>{dateTime(a.created)}</td>
								<td><a href={"#users/" + a.adminId}>{a.adminName || a.adminId}</a></td>
								<td className="mono small">{a.action}</td>
								<td className="small">{a.targetType ? <Target type={a.targetType} id={a.targetId} /> : ""}</td>
								<td className="num">{a.status >= 400 ? <Status kind="bad">{a.status === 403 ? t("Denied") : a.status}</Status> : <Status kind="good">{a.status}</Status>}</td>
								<td className="mono small">{a.ip}</td>
								<td className="actions"><button type="button" className="btn btn-sm" onClick={e => { e.stopPropagation(); setOpen(open === a.id ? null : a.id); }}>{open === a.id ? t("Hide") : t("Details")}</button></td>
							</tr>
							{open === a.id && (
								<tr className="log-row">
									<td colSpan={7}>
										<div className="audit-detail">
											<div><span className="muted">{a.method}</span> <span className="mono">{a.path}</span></div>
											<pre className="log">{pretty(a.details)}</pre>
											<div className="muted small">{a.userAgent}</div>
										</div>
									</td>
								</tr>
							)}
						</React.Fragment>
					))}
				</tbody>
			</table>
			<Pager page={page} total={d.total} size={50} onPage={setPage} />
		</>
	);
}

function pretty(s) {
	if (!s) return t("No details.");
	try { return JSON.stringify(JSON.parse(s), null, 2); } catch (e) { return s; }
}

const TARGET_LINK = { user: "users", asset: "assets", universe: "games", group: "groups", bundle: "bundles", role: "roles" };
function Target({ type, id }) {
	const base = TARGET_LINK[type];
	return base ? <a href={"#" + base + (type === "role" ? "" : "/" + id)}>{type} {id}</a> : <span>{type} {id}</span>;
}

export function Audit({ q }) {
	const filter = {};
	["adminId", "action", "targetType", "targetId", "q", "failed", "from", "to"].forEach(k => { if (q.get(k)) filter[k] = q.get(k); });
	const [actions] = useLoad(() => api("/audit?pageSize=10").then(d => d.actions), []);
	const [f, setF] = useState({ adminId: filter.adminId || "", action: filter.action || "", q: filter.q || "", failed: filter.failed === "true", from: filter.from || "", to: filter.to || "" });
	function apply(e) {
		e.preventDefault();
		const n = new URLSearchParams();
		if (f.adminId) n.set("adminId", f.adminId);
		if (f.action) n.set("action", f.action);
		if (f.q) n.set("q", f.q);
		if (f.failed) n.set("failed", "true");
		if (f.from) n.set("from", f.from);
		if (f.to) n.set("to", f.to);
		if (filter.targetType) n.set("targetType", filter.targetType);
		if (filter.targetId) n.set("targetId", filter.targetId);
		window.location.hash = "audit" + (n.toString() ? "?" + n.toString() : "");
	}
	return (
		<>
			<PageHead crumbs={[{ label: t("Access") }, { label: t("Audit log") }]} title={t("Audit log")} />
			<form className="filters" onSubmit={apply}>
				<input className="input input-search" placeholder={t("Search details, paths and names")} value={f.q} onChange={e => setF({ ...f, q: e.target.value })} aria-label={t("Search")} />
				<select className="input input-auto" value={f.action} onChange={e => setF({ ...f, action: e.target.value })} aria-label={t("Action")}>
					<option value="">{t("All actions")}</option>
					{(actions || []).map(a => <option key={a} value={a}>{a}</option>)}
				</select>
				<input className="input input-sm" placeholder={t("Admin id")} value={f.adminId} onChange={e => setF({ ...f, adminId: e.target.value.replace(/\D/g, "") })} aria-label={t("Admin id")} />
				<input className="input input-auto" type="date" value={f.from} onChange={e => setF({ ...f, from: e.target.value })} aria-label={t("From")} />
				<input className="input input-auto" type="date" value={f.to} onChange={e => setF({ ...f, to: e.target.value })} aria-label={t("To")} />
				<Check checked={f.failed} onChange={v => setF({ ...f, failed: v })}>{t("Failed and denied only")}</Check>
				<button type="submit" className="btn">{t("Filter")}</button>
			</form>
			{(filter.targetType || filter.targetId) && <Notice kind="info">{t("Showing actions on {type} {id}.", { type: filter.targetType || "", id: filter.targetId || "" })} <a href="#audit">{t("Show all")}</a></Notice>}
			<Box flush><AuditTable key={JSON.stringify(filter)} filter={filter} /></Box>
		</>
	);
}
