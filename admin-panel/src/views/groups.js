import React, { useState } from "react";
import { api, site, thumbUrl } from "../api";
import { t, num, robux, date, dateTime } from "../i18n";
import {
	PageHead, Box, Cols, Col, KV, Form, Row, Input, TextArea, Check, Thumb, Status, Loading, Empty, ErrorBox, Pager, Filters,
	useLoad, useCan, useMe, useAction, useConfirm, rowOpen, Tabs, Mono, Rerender
} from "../components/ui";
import { AuditTable } from "./access";

export default function Groups({ q }) {
	const me = useMe();
	const kw = q.get("q") || "";
	const filter = q.get("filter") || "";
	const sort = q.get("sort") || "";
	const [page, setPage] = useState(1);
	const size = (me.preferences && me.preferences.pageSize) || 50;
	const [d, err, reload] = useLoad(() => api("/groups?page=" + page + "&pageSize=" + size + "&keyword=" + encodeURIComponent(kw) + "&filter=" + filter + "&sort=" + sort), [page, kw, filter, sort]);
	const nav = (k, v) => {
		const n = new URLSearchParams(q.toString());
		if (v) n.set(k, v); else n.delete(k);
		window.location.hash = "groups" + (n.toString() ? "?" + n.toString() : "");
	};
	return (
		<>
			<PageHead crumbs={[{ label: t("Groups") }, { label: t("Groups") }]} title={t("Groups")} sub={d ? t("Groups: {n}", { n: num(d.total) }) : null} />
			<Filters value={kw} placeholder={t("Name or group id")} onSearch={v => nav("q", v)}>
				<select className="input input-auto" value={filter} onChange={e => nav("filter", e.target.value)} aria-label={t("Filter")}>
					<option value="">{t("All groups")}</option>
					<option value="locked">{t("Locked")}</option>
					<option value="closed">{t("Approval required")}</option>
				</select>
				<select className="input input-auto" value={sort} onChange={e => nav("sort", e.target.value)} aria-label={t("Sort")}>
					<option value="">{t("Newest first")}</option>
					<option value="members">{t("Members")}</option>
					<option value="name">{t("Name")}</option>
				</select>
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("No groups match.")}</Empty> : (
				<>
					<table className="grid">
						<thead><tr><th className="num">{t("Id")}</th><th className="cell-thumb" /><th>{t("Name")}</th><th>{t("Owner")}</th><th className="num">{t("Members")}</th><th className="num">{t("Funds")}</th><th>{t("Status")}</th><th>{t("Created")}</th></tr></thead>
						<tbody>
							{d.data.map(g => (
								<tr key={g.id} className={"clickable" + (g.isLocked ? " row-bad" : "")} onClick={rowOpen("groups/" + g.id)}>
									<td className="num mono">{g.id}</td>
									<td className="cell-thumb"><Thumb kind="GroupIcon" id={g.id} px={24} /></td>
									<td><a href={"#groups/" + g.id}>{g.name}</a></td>
									<td>{g.ownerId ? <a href={"#users/" + g.ownerId}>{g.ownerName || g.ownerId}</a> : <span className="muted">{t("No owner")}</span>}</td>
									<td className="num mono">{num(g.members)}</td>
									<td className="num mono">{num(g.funds)}</td>
									<td>{g.isLocked ? <Status kind="bad">{t("Locked")}</Status> : g.isApprovalRequired ? <Status>{t("Approval required")}</Status> : <Status kind="good">{t("Open")}</Status>}</td>
									<td className="small nowrap">{date(g.created)}</td>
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

export function GroupDetail({ id, tab }) {
	const can = useCan();
	const [d, err, reload] = useLoad(() => api("/groups/" + id), [id]);
	const [bust, setBust] = useState(0);
	const active = tab || "overview";
	const go = k => { window.location.hash = "groups/" + id + (k === "overview" ? "" : "/" + k); };
	const crumbs = [{ label: t("Groups"), href: "#groups" }, { label: d ? d.group.name : "#" + id }];
	if (err && !d) return <><PageHead crumbs={crumbs} title={t("Group {id}", { id })} /><ErrorBox error={err} onRetry={reload} /></>;
	if (!d) return <><PageHead crumbs={crumbs} title={t("Group {id}", { id })} /><Loading /></>;
	const g = d.group;
	const name = uid => d.users[String(uid)] || uid;
	return (
		<>
			<PageHead crumbs={crumbs} title={g.name}>
				<a className="btn" href={site("/groups/" + g.id)} target="_blank" rel="noreferrer">{t("On site")}</a>
			</PageHead>
			{g.isLocked && <div className="flash flash-err flash-static"><span className="flash-icon" aria-hidden="true" /><span className="flash-text">{t("This group is locked.")}</span></div>}
			<Tabs active={active} onChange={go} tabs={[
				{ key: "overview", label: t("Overview") },
				{ key: "members", label: t("Members") },
				{ key: "wall", label: t("Wall"), count: d.wall.length },
				{ key: "funds", label: t("Funds") },
				{ key: "log", label: t("Group audit log") },
				can("audit.view") && { key: "audit", label: t("Admin history") },
			]} />
			{active === "overview" && (
				<Cols>
					<Col narrow>
						<Box title={t("Emblem")} right={<Rerender kind="Group" id={g.id} probe={thumbUrl("GroupIcon", g.id, "420x420")} onDone={setBust} />}><div className="center"><Thumb kind="GroupIcon" id={g.id} size="420x420" px={200} link bust={bust} /></div></Box>
						<Box title={t("Roles")} flush>
							<table className="grid">
								<thead><tr><th className="num">{t("Rank")}</th><th>{t("Role")}</th><th className="num">{t("Members")}</th></tr></thead>
								<tbody>{d.roles.slice().reverse().map(r => <tr key={r.id}><td className="num mono">{r.rank}</td><td>{r.name}</td><td className="num mono">{num(r.members)}</td></tr>)}</tbody>
							</table>
						</Box>
					</Col>
					<Col>
						<Box title={t("Group")}>
							<KV rows={[
								[t("Group id"), <Mono>{g.id}</Mono>],
								[t("Owner"), g.ownerId ? <a href={"#users/" + g.ownerId}>{name(g.ownerId)}</a> : null],
								[t("Created"), dateTime(g.created)],
								[t("Joining"), g.isApprovalRequired ? t("Approval required") : t("Anyone can join")],
								[t("Funds"), robux(d.funds)],
								[t("Shout"), g.shout ? <><span className="prewrap">{g.shout}</span> <span className="muted small">{g.shoutPosterId ? name(g.shoutPosterId) : ""}</span></> : null],
								[t("Description"), g.description ? <span className="prewrap">{g.description}</span> : null],
								d.nameHistory.length > 0 && [t("Previous names"), d.nameHistory.map((n, i) => <div key={i}>{n.name} <span className="muted small">{date(n.created)}</span></div>)],
								d.relationships.length > 0 && [t("Relationships"), d.relationships.map((r, i) => <div key={i}><a href={"#groups/" + r.relatedGroupId}>{r.name || r.relatedGroupId}</a> <span className="muted small">{r.type} {r.status}</span></div>)],
								d.games.length > 0 && [t("Games"), d.games.map(x => <div key={x.id}><a href={"#games/" + x.id}>{x.name}</a> <span className="muted small">{t("Visits: {n}", { n: num(x.visits) })}</span></div>)],
							]} />
						</Box>
						{can("groups.edit") && <GroupEdit g={g} onDone={reload} />}
					</Col>
				</Cols>
			)}
			{active === "members" && <Members g={g} roles={d.roles} />}
			{active === "wall" && <Wall g={g} wall={d.wall} name={name} onDone={reload} />}
			{active === "funds" && <Funds g={g} d={d} onDone={reload} />}
			{active === "log" && (
				<Box title={t("Group audit log")} flush>
					{d.audit.length === 0 ? <div className="pad muted">{t("Nothing yet.")}</div> : (
						<table className="grid">
							<thead><tr><th>{t("Date")}</th><th>{t("By")}</th><th>{t("Action")}</th><th>{t("Details")}</th></tr></thead>
							<tbody>{d.audit.map(a => <tr key={a.id}><td className="small nowrap">{dateTime(a.created)}</td><td><a href={"#users/" + a.actorId}>{name(a.actorId)}</a></td><td>{a.actionType}</td><td className="mono small clamp">{a.detailsJson}</td></tr>)}</tbody>
						</table>
					)}
				</Box>
			)}
			{active === "audit" && <Box title={t("Admin actions on this group")} flush><AuditTable filter={{ targetType: "group", targetId: String(g.id) }} /></Box>}
		</>
	);
}

function GroupEdit({ g, onDone }) {
	const [f, setF] = useState({ name: g.name, description: g.description || "" });
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	async function lock() {
		if (!g.isLocked && !await ask({ title: t("Lock group"), body: t("Lock {name}? Members can't use it until it's unlocked.", { name: g.name }), confirmText: t("Lock"), danger: true })) return;
		await run(async () => { await api("/groups/" + g.id, { method: "PATCH", body: { isLocked: !g.isLocked } }); onDone(); }, g.isLocked ? t("Unlocked.") : t("Locked."));
	}
	return (
		<Box title={t("Moderate group")}>
			{dialog}
			<Form onSubmit={() => run(async () => { await api("/groups/" + g.id, { method: "PATCH", body: f }); onDone(); }, t("Saved."))}
				foot={<>
					<button type="submit" className="btn btn-primary" disabled={busy}>{t("Save")}</button>
					{g.shout && <button type="button" className="btn" disabled={busy} onClick={() => run(async () => { await api("/groups/" + g.id, { method: "PATCH", body: { clearShout: true } }); onDone(); }, t("Shout cleared."))}>{t("Clear shout")}</button>}
					<span className="spacer" />
					<button type="button" className={"btn " + (g.isLocked ? "" : "btn-danger")} disabled={busy} onClick={lock}>{g.isLocked ? t("Unlock") : t("Lock")}</button>
				</>}>
				<Input label={t("Name")} value={f.name} onChange={v => setF({ ...f, name: v })} maxLength={50} />
				<TextArea label={t("Description")} value={f.description} onChange={v => setF({ ...f, description: v })} rows={4} />
			</Form>
		</Box>
	);
}

function Members({ g, roles }) {
	const [role, setRole] = useState("");
	const [page, setPage] = useState(1);
	const [d] = useLoad(() => api("/groups/" + g.id + "/members?page=" + page + (role ? "&roleId=" + role : "")), [g.id, page, role]);
	return (
		<Box title={t("Members")} flush right={
			<select className="input input-auto" value={role} onChange={e => { setRole(e.target.value); setPage(1); }} aria-label={t("Role")}>
				<option value="">{t("All roles")}</option>
				{roles.slice().reverse().map(r => <option key={r.id} value={r.id}>{r.name}</option>)}
			</select>}>
			{!d ? <Loading /> : d.data.length === 0 ? <div className="pad muted">{t("No members.")}</div> : (
				<table className="grid">
					<thead><tr><th className="cell-thumb" /><th>{t("User")}</th><th>{t("Role")}</th><th className="num">{t("Rank")}</th><th>{t("Joined")}</th></tr></thead>
					<tbody>{d.data.map(m => (
						<tr key={m.userId} className="clickable" onClick={rowOpen("users/" + m.userId)}>
							<td className="cell-thumb"><Thumb kind="AvatarHeadshot" id={m.userId} size="48x48" px={24} /></td>
							<td><a href={"#users/" + m.userId}>{m.name || m.userId}</a></td><td>{m.role}</td><td className="num mono">{m.rank}</td><td className="small">{date(m.joined)}</td>
						</tr>))}
					</tbody>
				</table>
			)}
			{d && <Pager page={page} total={d.total} size={50} onPage={setPage} />}
		</Box>
	);
}

function Wall({ g, wall, name, onDone }) {
	const can = useCan();
	const [ask, dialog] = useConfirm();
	const [run] = useAction();
	async function del(p) {
		if (!await ask({ title: t("Delete post"), body: t("Delete this wall post?"), confirmText: t("Delete"), danger: true })) return;
		await run(async () => { await api("/groups/" + g.id + "/wall/" + p.id, { method: "DELETE" }); onDone(); }, t("Deleted."));
	}
	return (
		<Box title={t("Wall")} flush>
			{dialog}
			{wall.length === 0 ? <div className="pad muted">{t("No posts.")}</div> : (
				<table className="grid">
					<tbody>{wall.map(p => (
						<tr key={p.id}>
							<td className="nowrap"><a href={"#users/" + p.userId}>{name(p.userId)}</a><div className="muted small">{dateTime(p.created)}</div></td>
							<td className="prewrap">{p.body}</td>
							<td className="actions">{can("groups.edit") && <button type="button" className="btn btn-sm" onClick={() => del(p)}>{t("Delete")}</button>}</td>
						</tr>))}
					</tbody>
				</table>
			)}
		</Box>
	);
}

function Funds({ g, d, onDone }) {
	const can = useCan();
	const [amount, setAmount] = useState("");
	const [reason, setReason] = useState("");
	const [run, busy] = useAction();
	const go = sign => {
		const n = Math.abs(parseInt(amount, 10) || 0) * sign;
		if (!n) return;
		run(async () => { const r = await api("/groups/" + g.id + "/funds", { method: "POST", body: { amount: n, reason } }); setAmount(""); setReason(""); onDone(); return r; },
			r => t("Group funds are now {robux}.", { robux: robux(r.robux) }));
	};
	return (
		<>
			{can("economy.edit") && (
				<Box title={t("Adjust funds")} right={<Mono>{robux(d.funds)}</Mono>}>
					<Form onSubmit={() => go(1)} foot={<>
						<button className="btn btn-primary" type="submit" disabled={busy || !amount}>{t("Add")}</button>
						<button className="btn" type="button" disabled={busy || !amount} onClick={() => go(-1)}>{t("Remove")}</button>
					</>}>
						<Input label={t("Amount")} type="number" min="1" size="sm" value={amount} onChange={setAmount} />
						<Input label={t("Reason")} value={reason} onChange={setReason} />
					</Form>
				</Box>
			)}
			{d.payouts.length > 0 && (
				<Box title={t("Recurring payouts")} flush>
					<table className="grid"><tbody>{d.payouts.map(p => <tr key={p.userId}><td><a href={"#users/" + p.userId}>{d.users[String(p.userId)] || p.userId}</a></td><td className="num mono">{p.percentage}%</td></tr>)}</tbody></table>
				</Box>
			)}
			<Box title={t("Transactions")} flush>
				{d.transactions.length === 0 ? <div className="pad muted">{t("No transactions.")}</div> : (
					<table className="grid">
						<thead><tr><th>{t("Date")}</th><th>{t("Type")}</th><th className="num">{t("Amount")}</th><th>{t("Item")}</th><th>{t("By")}</th></tr></thead>
						<tbody>{d.transactions.map(x => (
							<tr key={x.id}><td className="small nowrap">{dateTime(x.created)}</td><td>{x.type}{x.isPending && <> <Status kind="warn">{t("Pending")}</Status></>}</td>
								<td className={"num mono" + (x.amount < 0 ? " text-bad" : "")}>{num(x.amount)}</td><td>{x.itemName}</td>
								<td>{x.agentId ? <a href={"#users/" + x.agentId}>{x.agentId}</a> : ""}</td></tr>))}
						</tbody>
					</table>
				)}
			</Box>
		</>
	);
}
