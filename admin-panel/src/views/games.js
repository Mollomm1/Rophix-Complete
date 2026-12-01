import React, { useEffect, useState } from "react";
import { api, site, thumbUrl } from "../api";
import { t, num, robux, date, dateTime, ago } from "../i18n";
import {
	PageHead, Box, Cols, Col, KV, Form, Row, Input, TextArea, Check, Thumb, Status, Loading, Empty, ErrorBox, Pager, Filters,
	useLoad, useCan, useMe, useAction, useConfirm, rowOpen, Tabs, Mono, Modal, Rerender
} from "../components/ui";
import { AuditTable } from "./access";

const KIND = { Public: "Public", Private: "Private server", TeamCreate: "Team Create", TeamTest: "Team Test" };

export default function Games({ q }) {
	const me = useMe();
	const kw = q.get("q") || "";
	const filter = q.get("filter") || "";
	const sort = q.get("sort") || "";
	const [page, setPage] = useState(1);
	const size = (me.preferences && me.preferences.pageSize) || 50;
	const [d, err, reload] = useLoad(() => api("/games?page=" + page + "&pageSize=" + size + "&keyword=" + encodeURIComponent(kw) + "&filter=" + filter + "&sort=" + sort), [page, kw, filter, sort]);
	const nav = (k, v) => {
		const n = new URLSearchParams(q.toString());
		if (v) n.set(k, v); else n.delete(k);
		window.location.hash = "games" + (n.toString() ? "?" + n.toString() : "");
	};
	return (
		<>
			<PageHead crumbs={[{ label: t("Games") }, { label: t("Games") }]} title={t("Games")} sub={d ? t("Games: {n}", { n: num(d.total) }) : null} />
			<Filters value={kw} placeholder={t("Name, universe id or place id")} onSearch={v => nav("q", v)}>
				<select className="input input-auto" value={filter} onChange={e => nav("filter", e.target.value)} aria-label={t("Filter")}>
					<option value="">{t("All games")}</option>
					<option value="public">{t("Public")}</option>
					<option value="private">{t("Private")}</option>
					<option value="playing">{t("Being played")}</option>
					<option value="paid">{t("Paid access")}</option>
				</select>
				<select className="input input-auto" value={sort} onChange={e => nav("sort", e.target.value)} aria-label={t("Sort")}>
					<option value="">{t("Newest first")}</option>
					<option value="playing">{t("Playing now")}</option>
					<option value="visits">{t("Visits")}</option>
					<option value="updated">{t("Recently updated")}</option>
					<option value="name">{t("Name")}</option>
				</select>
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("No games match.")}</Empty> : (
				<>
					<table className="grid">
						<thead><tr><th className="num">{t("Id")}</th><th className="cell-thumb" /><th>{t("Name")}</th><th>{t("Creator")}</th><th className="num">{t("Playing")}</th><th className="num">{t("Visits")}</th><th className="num">{t("Favorites")}</th><th className="num">{t("Rating")}</th><th>{t("Access")}</th><th>{t("Updated")}</th></tr></thead>
						<tbody>
							{d.data.map(g => (
								<tr key={g.id} className="clickable" onClick={rowOpen("games/" + g.id)}>
									<td className="num mono">{g.id}</td>
									<td className="cell-thumb"><Thumb kind="GameIcon" id={g.id} size="50x50" px={24} /></td>
									<td><a href={"#games/" + g.id}>{g.name}</a></td>
									<td>{g.creatorType === "Group" ? <a href={"#groups/" + g.creatorId}>{g.creatorName || g.creatorId}</a> : <a href={"#users/" + g.creatorId}>{g.creatorName || g.creatorId}</a>}</td>
									<td className="num mono">{num(g.playing)}</td>
									<td className="num mono">{num(g.visits)}</td>
									<td className="num mono">{num(g.favorites)}</td>
									<td className="num mono">{g.upVotes + g.downVotes ? Math.round((g.upVotes / (g.upVotes + g.downVotes)) * 100) + "%" : ""}</td>
									<td><Access g={g} /></td>
									<td className="small nowrap">{date(g.updated)}</td>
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

function Access({ g }) {
	if (!g.isActive) return <Status>{t("Private")}</Status>;
	if (g.isFriendsOnly) return <Status kind="blue">{g.creatorType === "Group" ? t("Group only") : t("Friends only")}</Status>;
	if (g.isForSale) return <Status kind="blue">{t("Paid access")}</Status>;
	return <Status kind="good">{t("Public")}</Status>;
}

export function GameDetail({ id, tab }) {
	const can = useCan();
	const [d, err, reload] = useLoad(() => api("/games/" + id), [id]);
	const [bust, setBust] = useState(0);
	const active = tab || "overview";
	const go = k => { window.location.hash = "games/" + id + (k === "overview" ? "" : "/" + k); };
	const crumbs = [{ label: t("Games"), href: "#games" }, { label: d ? d.universe.name : "#" + id }];
	if (err && !d) return <><PageHead crumbs={crumbs} title={t("Game {id}", { id })} /><ErrorBox error={err} onRetry={reload} /></>;
	if (!d) return <><PageHead crumbs={crumbs} title={t("Game {id}", { id })} /><Loading /></>;
	const u = d.universe;
	return (
		<>
			<PageHead crumbs={crumbs} title={u.name}>
				<a className="btn" href={site("/games/" + u.rootPlaceId)} target="_blank" rel="noreferrer">{t("On site")}</a>
			</PageHead>
			<Tabs active={active} onChange={go} tabs={[
				{ key: "overview", label: t("Overview") },
				{ key: "places", label: t("Places"), count: d.places.length },
				{ key: "servers", label: t("Servers"), count: d.servers.length },
				{ key: "store", label: t("Store"), count: d.passes.length + d.products.length },
				{ key: "private", label: t("Private servers"), count: d.privateServers.length },
				{ key: "badges", label: t("Badges"), count: d.badges.length },
				can("audit.view") && { key: "audit", label: t("Admin history") },
			]} />
			{active === "overview" && (
				<Cols>
					<Col narrow>
						<Box title={t("Icon")} right={<Rerender kind="Game" id={u.id} probe={thumbUrl("GameIcon", u.id, "512x512")} onDone={setBust} />}><div className="center"><Thumb kind="GameIcon" id={u.id} size="512x512" px={200} link bust={bust} /></div></Box>
						<Box title={t("Statistics")}>
							<KV rows={[
								[t("Visits"), num(u.visits)], [t("Plays"), num(d.stats.plays)], [t("Plays, 7 days"), num(d.stats.plays7d)], [t("Players"), num(d.stats.uniquePlayers)],
								[t("Favorites"), num(d.stats.favorites)], [t("Followers"), num(d.stats.follows)], [t("Upvotes"), num(d.stats.upVotes)], [t("Downvotes"), num(d.stats.downVotes)],
								[t("Game passes sold"), num(d.stats.passSales)], [t("Product purchases"), num(d.stats.receipts)], [t("Product revenue"), robux(d.stats.productRevenue)],
								[t("Data store entries"), num(d.stats.dataStoreEntries)], [t("Collaborators"), num(d.stats.editors)],
							]} />
						</Box>
					</Col>
					<Col>
						<Box title={t("Game")}>
							<KV rows={[
								[t("Universe id"), <Mono>{u.id}</Mono>],
								[t("Start place"), <Mono>{u.rootPlaceId}</Mono>],
								[t("Creator"), u.creatorType === "Group" ? <a href={"#groups/" + u.creatorId}>{d.creatorName || u.creatorId}</a> : <a href={"#users/" + u.creatorId}>{d.creatorName || u.creatorId}</a>],
								[t("Access"), <Access g={u} />],
								[t("Price"), u.isForSale ? robux(u.price) : null],
								[t("Private servers"), u.allowPrivateServers ? (u.privateServerPrice ? robux(u.privateServerPrice) : t("Free")) : t("Off")],
								[t("Genre"), u.genre],
								[t("Avatar"), u.avatarType],
								[t("Gear"), u.allowGear ? t("Allowed") : t("Off")],
								[t("Team Create"), u.teamCreateEnabled ? t("On") : t("Off")],
								[t("Copying"), u.isCopyingAllowed ? t("Allowed") : t("Off")],
								[t("Created"), dateTime(u.created)],
								[t("Updated"), dateTime(u.updated)],
								[t("Description"), u.description ? <span className="prewrap">{u.description}</span> : null],
							]} />
						</Box>
						{can("games.edit") && <GameEdit u={u} onDone={reload} />}
					</Col>
				</Cols>
			)}
			{active === "places" && (
				<Box title={t("Places")} flush>
					<table className="grid">
						<thead><tr><th className="num">{t("Place id")}</th><th className="cell-thumb" /><th>{t("Name")}</th><th className="num">{t("Max players")}</th><th>{t("Updated")}</th><th /></tr></thead>
						<tbody>{d.places.map(p => (
							<tr key={p.id}>
								<td className="num mono">{p.id}</td>
								<td className="cell-thumb"><Thumb kind="PlaceIcon" id={p.id} size="50x50" px={24} /></td>
								<td>{p.name}{p.id === u.rootPlaceId && <> <Status kind="blue">{t("Start place")}</Status></>}</td>
								<td className="num mono">{p.maxPlayers}</td>
								<td className="small nowrap">{dateTime(p.updated)}</td>
								<td className="actions"><a className="btn btn-sm" href={"#assets/" + p.id}>{t("Asset")}</a></td>
							</tr>))}
						</tbody>
					</table>
				</Box>
			)}
			{active === "servers" && (
				<Box title={t("Servers")} flush right={can("servers.manage") && d.servers.length > 0 && <ShutdownAll u={u} onDone={reload} />}>
					<ServerTable rows={d.servers.map(s => ({ ...s, jobId: s.id, universeId: u.id, gameName: u.name, players: (s.playerIds || "").split(",").filter(Boolean).map(x => ({ id: Number(x) })) }))} onDone={reload} hideGame />
				</Box>
			)}
			{active === "store" && (
				<>
					<Box title={t("Game passes")} flush>
						{d.passes.length === 0 ? <div className="pad muted">{t("None.")}</div> : (
							<table className="grid">
								<thead><tr><th className="num">{t("Id")}</th><th className="cell-thumb" /><th>{t("Name")}</th><th className="num">{t("Price")}</th><th className="num">{t("Sold")}</th><th>{t("Sale")}</th></tr></thead>
								<tbody>{d.passes.map(p => (
									<tr key={p.id}><td className="num mono">{p.id}</td><td className="cell-thumb"><Thumb kind="Asset" id={p.iconImageAssetId} px={24} /></td><td>{p.name}</td>
										<td className="num mono">{num(p.price)}</td><td className="num mono">{num(p.sales)}</td><td>{p.isForSale ? <Status kind="good">{t("On sale")}</Status> : <Status>{t("Off sale")}</Status>}</td></tr>))}
								</tbody>
							</table>
						)}
					</Box>
					<Box title={t("Developer products")} flush>
						{d.products.length === 0 ? <div className="pad muted">{t("None.")}</div> : (
							<table className="grid">
								<thead><tr><th className="num">{t("Product id")}</th><th>{t("Name")}</th><th className="num">{t("Price")}</th><th>{t("Created")}</th></tr></thead>
								<tbody>{d.products.map(p => <tr key={p.id}><td className="num mono">{p.id}</td><td>{p.name}</td><td className="num mono">{num(p.priceInRobux)}</td><td className="small">{date(p.created)}</td></tr>)}</tbody>
							</table>
						)}
					</Box>
				</>
			)}
			{active === "private" && (
				<Box title={t("Private servers")} flush>
					{d.privateServers.length === 0 ? <div className="pad muted">{t("None.")}</div> : (
						<table className="grid">
							<thead><tr><th className="num">{t("Id")}</th><th>{t("Name")}</th><th>{t("Owner")}</th><th className="num">{t("Price")}</th><th>{t("Status")}</th><th>{t("Renews")}</th></tr></thead>
							<tbody>{d.privateServers.map(p => (
								<tr key={p.id}><td className="num mono">{p.id}</td><td>{p.name}</td><td><a href={"#users/" + p.ownerId}>{p.ownerId}</a></td><td className="num mono">{num(p.price)}</td>
									<td>{p.isActive && p.subscriptionActive ? <Status kind="good">{t("Active")}</Status> : <Status>{t("Inactive")}</Status>}</td><td className="small">{p.expiresAt ? date(p.expiresAt) : ""}</td></tr>))}
							</tbody>
						</table>
					)}
				</Box>
			)}
			{active === "badges" && (
				<Box title={t("Badges")} flush>
					{d.badges.length === 0 ? <div className="pad muted">{t("None.")}</div> : (
						<table className="grid">
							<thead><tr><th className="num">{t("Id")}</th><th className="cell-thumb" /><th>{t("Name")}</th><th className="num">{t("Awarded")}</th><th>{t("Status")}</th></tr></thead>
							<tbody>{d.badges.map(b => <tr key={b.id}><td className="num mono">{b.id}</td><td className="cell-thumb"><Thumb kind="BadgeIcon" id={b.id} px={24} /></td><td>{b.name}</td><td className="num mono">{num(b.awardCount)}</td><td>{b.enabled ? <Status kind="good">{t("Enabled")}</Status> : <Status>{t("Disabled")}</Status>}</td></tr>)}</tbody>
						</table>
					)}
				</Box>
			)}
			{active === "audit" && <Box title={t("Admin actions on this game")} flush><AuditTable filter={{ targetType: "universe", targetId: String(u.id) }} /></Box>}
		</>
	);
}

function GameEdit({ u, onDone }) {
	const [f, setF] = useState({ name: u.name, description: u.description || "", isActive: u.isActive, isFriendsOnly: u.isFriendsOnly, allowPrivateServers: u.allowPrivateServers, isForSale: u.isForSale });
	const [run, busy] = useAction();
	const set = (k, v) => setF(o => ({ ...o, [k]: v }));
	return (
		<Box title={t("Moderate game")}>
			<Form onSubmit={() => run(async () => { await api("/games/" + u.id, { method: "PATCH", body: f }); onDone(); }, t("Saved."))}
				foot={<button type="submit" className="btn btn-primary" disabled={busy}>{t("Save")}</button>}>
				<Input label={t("Name")} value={f.name} onChange={v => set("name", v)} maxLength={50} />
				<TextArea label={t("Description")} value={f.description} onChange={v => set("description", v)} rows={3} />
				<Row label={t("Access")}>
					<div className="checks">
						<Check checked={f.isActive} onChange={v => set("isActive", v)}>{t("Public")}</Check>
						<Check checked={f.isFriendsOnly} onChange={v => set("isFriendsOnly", v)}>{u.creatorType === "Group" ? t("Group members only") : t("Friends only")}</Check>
						<Check checked={f.isForSale} disabled={!f.isActive} onChange={v => set("isForSale", v)}>{t("Paid access")}</Check>
						<Check checked={f.allowPrivateServers} disabled={!f.isActive} onChange={v => set("allowPrivateServers", v)}>{t("Private servers")}</Check>
					</div>
				</Row>
			</Form>
		</Box>
	);
}

function ShutdownAll({ u, onDone }) {
	const [ask, dialog] = useConfirm();
	const [run, busy] = useAction();
	async function go() {
		if (!await ask({ title: t("Shut down all servers"), body: t("Shut down every server of {name}? Players see the developer shutdown message.", { name: u.name }), confirmText: t("Shut down"), danger: true })) return;
		await run(async () => { const r = await api("/games/" + u.id + "/shutdown", { method: "POST" }); onDone(); return r; }, r => t("Servers shut down: {n}.", { n: num(r.servers) }));
	}
	return <>{dialog}<button type="button" className="btn btn-sm btn-danger" disabled={busy} onClick={go}>{t("Shut down all")}</button></>;
}

// --- running servers

export function Servers() {
	const [closed, setClosed] = useState(false);
	const [d, err, reload] = useLoad(() => api("/servers?includeClosed=" + closed), [closed]);
	useEffect(() => {
		const id = setInterval(reload, 10000);
		return () => clearInterval(id);
	}, [closed]);
	const playing = d ? d.data.filter(s => s.status === "Running").reduce((a, s) => a + s.playing, 0) : 0;
	return (
		<>
			<PageHead crumbs={[{ label: t("Games") }, { label: t("Game servers") }]} title={t("Game servers")}
				sub={d ? t("Running: {servers}. Playing: {players}", { servers: num(d.data.filter(s => s.status === "Running").length), players: num(playing) }) : null}>
				<button type="button" className="btn" onClick={reload}>{t("Refresh")}</button>
			</PageHead>
			<Filters><Check checked={closed} onChange={setClosed}>{t("Include closed servers")}</Check></Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("No servers are running.")}</Empty> : <ServerTable rows={d.data} onDone={reload} />}
			{d && d.arbiter && d.arbiter.spares && (
				<Box title={t("Spare game server processes")} flush>
					<table className="grid">
						<thead><tr><th className="num">{t("Port")}</th><th className="num">{t("Process")}</th><th>{t("State")}</th></tr></thead>
						<tbody>{d.arbiter.spares.map(s => <tr key={s.soap}><td className="num mono">{s.soap}</td><td className="num mono">{s.pid}</td><td>{s.ready ? <Status kind="good">{t("Ready")}</Status> : <Status kind="warn">{t("Starting")}</Status>}</td></tr>)}</tbody>
					</table>
				</Box>
			)}
		</>
	);
}

function ServerTable({ rows, onDone, hideGame }) {
	const can = useCan();
	const [ask, dialog] = useConfirm();
	const [run] = useAction();
	const [kick, setKick] = useState(null);
	const [exec, setExec] = useState(null);
	async function shutdown(s) {
		if (!await ask({ title: t("Shut down server"), body: t("Shut down this server? Players in it: {n}.", { n: num(s.playing) }), confirmText: t("Shut down"), danger: true })) return;
		await run(async () => { await api("/servers/" + s.jobId + "/shutdown", { method: "POST" }); onDone(); }, t("Server shut down."));
	}
	return (
		<>
			{dialog}
			{kick && <KickDialog s={kick} onClose={() => setKick(null)} onDone={onDone} />}
			{exec && <ExecDialog s={exec} onClose={() => setExec(null)} />}
			<table className="grid">
				<thead><tr>{!hideGame && <th>{t("Game")}</th>}<th>{t("Job id")}</th><th>{t("Kind")}</th><th>{t("Status")}</th><th className="num">{t("Players")}</th><th className="num">{t("FPS")}</th><th className="num">{t("Ping")}</th><th>{t("Started")}</th><th>{t("Heartbeat")}</th><th /></tr></thead>
				<tbody>
					{rows.map(s => (
						<tr key={s.jobId} className={s.status === "Closed" ? "row-dim" : ""}>
							{!hideGame && <td><a href={"#games/" + s.universeId + "/servers"}>{s.gameName || s.universeId}</a></td>}
							<td className="mono small">{s.jobId}</td>
							<td className="small">{t(KIND[s.kind] || "Public")}</td>
							<td>{s.status === "Running" ? <Status kind="good">{t("Running")}</Status> : s.status === "Closed" ? <Status>{t("Closed")}</Status> : <Status kind="warn">{t(s.status)}</Status>}</td>
							<td className="num mono" title={(s.players || []).map(p => p.name || p.id).join(", ")}>{s.playing}/{s.maxPlayers}</td>
							<td className="num mono">{s.fps ? Math.round(s.fps) : ""}</td>
							<td className="num mono">{s.ping || ""}</td>
							<td className="small nowrap">{ago(s.created)}</td>
							<td className="small nowrap">{s.lastHeartbeat ? ago(s.lastHeartbeat) : ""}</td>
							<td className="actions">
								{s.status !== "Closed" && can("servers.manage") && <>
									{s.playing > 0 && <button type="button" className="btn btn-sm" onClick={() => setKick(s)}>{t("Kick")}</button>}
									<button type="button" className="btn btn-sm" onClick={() => shutdown(s)}>{t("Shut down")}</button>
								</>}
								{s.status === "Running" && can("servers.execute") && <button type="button" className="btn btn-sm" onClick={() => setExec(s)}>{t("Run script")}</button>}
								{can("system.logs") && <a className="btn btn-sm" href={"#serverlogs/gs-" + String(s.jobId).replace(/-/g, "") + ".log"}>{t("Log")}</a>}
							</td>
						</tr>
					))}
				</tbody>
			</table>
		</>
	);
}

function KickDialog({ s, onClose, onDone }) {
	const [who, setWho] = useState("0");
	const [msg, setMsg] = useState("");
	const [run, busy] = useAction();
	const go = () => run(async () => { await api("/servers/" + s.jobId + "/kick", { method: "POST", body: { userId: Number(who), message: msg } }); onClose(); onDone(); }, t("Kicked."));
	return (
		<Modal title={t("Kick players")} onClose={onClose} foot={<>
			<button type="button" className="btn btn-danger" disabled={busy} onClick={go}>{t("Kick")}</button>
			<button type="button" className="btn" onClick={onClose}>{t("Cancel")}</button>
		</>}>
			<Form>
				<Row label={t("Player")}>
					<select className="input input-auto" value={who} onChange={e => setWho(e.target.value)}>
						<option value="0">{t("Everyone")}</option>
						{(s.players || []).map(p => <option key={p.id} value={p.id}>{p.name || p.id}</option>)}
					</select>
				</Row>
				<Input label={t("Message")} value={msg} onChange={setMsg} placeholder={t("You were kicked by a moderator.")} />
			</Form>
		</Modal>
	);
}

function ExecDialog({ s, onClose }) {
	const [src, setSrc] = useState("print(\"hello from the admin panel\")");
	const [out, setOut] = useState(null);
	const [run, busy] = useAction();
	return (
		<Modal wide title={t("Run script on {job}", { job: s.jobId })} onClose={onClose} foot={<>
			<button type="button" className="btn btn-primary" disabled={busy || !src.trim()} onClick={() => run(async () => setOut(await api("/servers/" + s.jobId + "/execute", { method: "POST", body: { script: src } })))}>{t("Run")}</button>
			<button type="button" className="btn" onClick={onClose}>{t("Close")}</button>
		</>}>
			<textarea className="input mono code" rows={14} value={src} onChange={e => setSrc(e.target.value)} spellCheck={false} aria-label={t("Script")} />
			{out && <div className="pad-t">{out.ok ? <Status kind="good">{t("The server ran it.")}</Status> : <Status kind="bad">{t("The server did not run it.")}</Status>}</div>}
		</Modal>
	);
}
