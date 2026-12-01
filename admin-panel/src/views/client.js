import React, { useEffect, useMemo, useRef, useState } from "react";
import { api, upload } from "../api";
import { t, num, bytes, dateTime, ago } from "../i18n";
import {
	PageHead, Box, Form, Row, Input, TextArea, Check, Status, Loading, Empty, ErrorBox, Filters, useLoad, useCan, useAction, useConfirm, Tabs, Mono, Notice, rowOpen
} from "../components/ui";

// --- client fflag files (ClientSettings Data/flags)

export function Flags() {
	const [d, err, reload] = useLoad(() => api("/flags/files"), []);
	return (
		<>
			<PageHead crumbs={[{ label: t("Client") }, { label: t("Client flags") }]} title={t("Client flags")} />
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : (
				<table className="grid">
					<thead><tr><th>{t("File")}</th><th>{t("Read by")}</th><th className="num">{t("Flags")}</th><th className="num">{t("Size")}</th><th>{t("Updated")}</th></tr></thead>
					<tbody>
						{d.data.map(f => (
							<tr key={f.file} className="clickable" onClick={rowOpen("flags/" + encodeURIComponent(f.file))}>
								<td><a href={"#flags/" + encodeURIComponent(f.file)}>{f.file}</a></td>
								<td className="small">{f.binaryTypes.concat(f.applications).join(", ")}</td>
								<td className="num mono">{num(f.count)}</td>
								<td className="num mono">{bytes(f.size)}</td>
								<td className="small nowrap">{f.updated ? dateTime(f.updated) : <span className="muted">{t("Missing")}</span>}</td>
							</tr>
						))}
					</tbody>
				</table>
			)}
		</>
	);
}

const flagKind = name => {
	const n = name.replace(/^(D|S)?F/, "F");
	if (/^FFlag/.test(n)) return "bool";
	if (/^(FInt|FLog)/.test(n)) return "int";
	return "string";
};

// table editor over a flat json object; raw json view for bulk edits
export function FlagFile({ file }) {
	const can = useCan();
	const editable = can("flags.edit") && (file !== "SiteFlags.json" || can("siteflags.edit"));
	const [orig, err, reload] = useLoad(() => fetch("/api/flags/files/" + encodeURIComponent(file), { credentials: "include" })
		.then(r => { if (!r.ok) throw new Error(t("Request failed ({status}).", { status: r.status })); return r.json(); }), [file]);
	const [flags, setFlags] = useState(null);
	const [kw, setKw] = useState("");
	const [onlyChanged, setOnlyChanged] = useState(false);
	const [mode, setMode] = useState("table");
	const [raw, setRaw] = useState("");
	const [rawErr, setRawErr] = useState(null);
	const [add, setAdd] = useState({ name: "", value: "" });
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	const [limit, setLimit] = useState(200);
	useEffect(() => { if (orig) { setFlags(Object.entries(orig).map(([k, v]) => [k, String(v)])); } }, [orig]);

	const origMap = orig || {};
	const changes = useMemo(() => {
		if (!flags) return { added: 0, removed: 0, changed: 0 };
		const now = Object.fromEntries(flags);
		return {
			added: flags.filter(([k]) => !(k in origMap)).length,
			removed: Object.keys(origMap).filter(k => !(k in now)).length,
			changed: flags.filter(([k, v]) => k in origMap && String(origMap[k]) !== v).length,
		};
	}, [flags, orig]);
	const dirty = changes.added + changes.removed + changes.changed > 0;
	const shown = useMemo(() => {
		if (!flags) return [];
		const s = kw.trim().toLowerCase();
		return flags.filter(([k, v]) => (!s || k.toLowerCase().includes(s) || v.toLowerCase().includes(s)) && (!onlyChanged || !(k in origMap) || String(origMap[k]) !== v));
	}, [flags, kw, onlyChanged]);

	const set = (k, v) => setFlags(fs => fs.map(x => (x[0] === k ? [k, v] : x)));
	const remove = k => setFlags(fs => fs.filter(x => x[0] !== k));
	function addFlag() {
		const name = add.name.trim();
		if (!/^[A-Za-z][A-Za-z0-9_]*$/.test(name)) return;
		setFlags(fs => (fs.some(x => x[0] === name) ? fs.map(x => (x[0] === name ? [name, add.value] : x)) : [[name, add.value]].concat(fs)));
		setAdd({ name: "", value: "" });
	}
	function toRaw() { setRaw(JSON.stringify(Object.fromEntries(flags), null, 2)); setRawErr(null); setMode("raw"); }
	function fromRaw() {
		try {
			const o = JSON.parse(raw);
			if (!o || typeof o !== "object" || Array.isArray(o)) throw new Error(t("Flags must be a JSON object."));
			setFlags(Object.entries(o).map(([k, v]) => [k, String(v)]));
			setMode("table");
			setRawErr(null);
		} catch (e) { setRawErr(e.message); }
	}
	async function save() {
		let body = flags;
		if (mode === "raw") {
			try { body = Object.entries(JSON.parse(raw)).map(([k, v]) => [k, String(v)]); } catch (e) { setRawErr(e.message); return; }
		}
		if (!await ask({ title: t("Save flags"), body: t("Save {file}? Clients pick it up on their next launch, game servers on their next start.", { file }), confirmText: t("Save") })) return;
		await run(async () => { await api("/flags/files/" + encodeURIComponent(file), { method: "PUT", body: Object.fromEntries(body) }); reload(); }, t("Saved."));
	}

	const head = (
		<PageHead crumbs={[{ label: t("Client") }, { label: t("Client flags"), href: "#flags" }, { label: file }]} title={file} sub={flags ? t("Flags: {n}", { n: num(flags.length) }) : null}>
			<Tabs active={mode} onChange={m => (m === "raw" ? toRaw() : fromRaw())} tabs={[{ key: "table", label: t("Table") }, { key: "raw", label: t("JSON") }]} />
			{editable && <button type="button" className="btn btn-primary" disabled={busy || (!dirty && mode === "table")} onClick={save}>{t("Save")}</button>}
		</PageHead>
	);
	if (err) return <>{head}<ErrorBox error={err} onRetry={reload} /></>;
	if (!flags) return <>{head}<Loading /></>;
	return (
		<>
			{dialog}
			{head}
			{dirty && <Notice kind="warn">{t("Unsaved: {added} added, {changed} changed, {removed} removed.", { added: num(changes.added), changed: num(changes.changed), removed: num(changes.removed) })}</Notice>}
			{mode === "raw" ? (
				<Box title={t("JSON")}>
					{rawErr && <Notice kind="err">{rawErr}</Notice>}
					<textarea className="input mono code" rows={30} value={raw} onChange={e => setRaw(e.target.value)} spellCheck={false} readOnly={!editable} aria-label={t("JSON")} />
				</Box>
			) : (
				<>
					{editable && (
						<Box title={t("Add flag")}>
							<form className="filters" onSubmit={e => { e.preventDefault(); addFlag(); }}>
								<input className="input mono" placeholder={t("Name")} value={add.name} onChange={e => setAdd({ ...add, name: e.target.value })} aria-label={t("Name")} />
								<input className="input mono" placeholder={t("Value")} value={add.value} onChange={e => setAdd({ ...add, value: e.target.value })} aria-label={t("Value")} />
								<button type="submit" className="btn" disabled={!/^[A-Za-z][A-Za-z0-9_]*$/.test(add.name.trim())}>{t("Add")}</button>
							</form>
						</Box>
					)}
					<Filters value={kw} placeholder={t("Search flags")} onSearch={v => { setKw(v); setLimit(200); }}>
						<Check checked={onlyChanged} onChange={setOnlyChanged}>{t("Unsaved changes only")}</Check>
					</Filters>
					<table className="grid flags">
						<thead><tr><th>{t("Flag")}</th><th>{t("Value")}</th><th /></tr></thead>
						<tbody>
							{shown.slice(0, limit).map(([k, v]) => {
								const kind = flagKind(k);
								const changed = !(k in origMap) || String(origMap[k]) !== v;
								return (
									<tr key={k} className={changed ? "row-sel" : ""}>
										<td className="mono small">{k}</td>
										<td>
											{kind === "bool" && (v === "True" || v === "False" || v === "true" || v === "false")
												? <Check checked={v.toLowerCase() === "true"} disabled={!editable} onChange={c => set(k, c ? "True" : "False")}>{v.toLowerCase() === "true" ? t("True") : t("False")}</Check>
												: <input className={"input mono" + (kind === "int" ? " input-sm" : "")} value={v} readOnly={!editable} inputMode={kind === "int" ? "numeric" : undefined} onChange={e => set(k, e.target.value)} aria-label={k} />}
										</td>
										<td className="actions">{editable && <button type="button" className="btn btn-sm" onClick={() => remove(k)}>{t("Remove")}</button>}</td>
									</tr>
								);
							})}
						</tbody>
					</table>
					<div className="pager">
						<span className="pager-count">{t("{shown} of {total}", { shown: num(Math.min(limit, shown.length)), total: num(shown.length) })}</span>
						{shown.length > limit && <button type="button" className="btn btn-sm" onClick={() => setLimit(l => l + 500)}>{t("Show more")}</button>}
					</div>
				</>
			)}
		</>
	);
}

// --- site flags

const SITE_FLAG = {
	FFlagSiteMaintenance: ["Maintenance", "Closes the site and the API to everyone except this panel."],
	FStringSiteMaintenanceMessage: ["Maintenance message", null],
	FStringSiteMaintenanceEnd: ["Maintenance ends", "Shows a countdown on the maintenance page."],
	FStringSiteAlertText: ["Site alert", "Shown in a bar at the top of every page while set."],
	FFlagLoginEnabled: ["Logging in", null],
	FFlagSignupEnabled: ["Signing up", null],
	FFlagDiscordLoginEnabled: ["Logging in with Discord", "Off: the Continue with Discord button on the login page stops working. Password login is unaffected."],
	FFlagDiscordPasswordResetEnabled: ["Password reset with Discord", "Off: forgotten passwords can't be reset by verifying Discord."],
	FFlagCatalogPurchasesEnabled: ["Purchases", null],
	FFlagTradingEnabled: ["Trading", null],
	FFlagGameJoinEnabled: ["Joining games", null],
	FFlagStudioPublishEnabled: ["Publishing from Studio", null],
	FFlagAssetUploadsEnabled: ["Uploads and new games", null],
	FFlagUserAdsEnabled: ["User ads", null],
	FFlagChatEnabled: ["Chat", null],
	FFlagPrivateMessagesEnabled: ["Private messages", null],
	FFlagFriendRequestsEnabled: ["Friend requests", null],
	FFlagGroupCreationEnabled: ["Creating groups", null],
	FFlagGroupWallEnabled: ["Group walls", null],
	FFlagGroupJoinsEnabled: ["Joining groups", null],
	FFlagGroupPayoutsEnabled: ["Group payouts", null],
	FFlagResaleEnabled: ["Selling limiteds", "Putting copies up for resale."],
	FFlagPaymentsEnabled: ["Payments", "Off shows the payment maintenance page on checkout and redeem."],
	FFlagGiftCardRedeemEnabled: ["Redeeming Rophix Cards", null],
	FFlagPromoCodesEnabled: ["Promo codes", "Off: promo codes can't be redeemed."],
	FFlagToyCodesEnabled: ["Toy codes", "Off: toy codes can't be redeemed."],
	FFlagRobuxPurchasesEnabled: ["Buying Rophux", null],
	FFlagPremiumPurchasesEnabled: ["Buying Premium", "Renewals of existing subscriptions keep going."],
	FFlagStarCodesEnabled: ["Star codes", "Off: codes can't be entered and nobody is paid for them."],
	FFlagUsernameChangesEnabled: ["Username changes", null],
	FFlagProfileEditingEnabled: ["Editing profiles", "The About text."],
	FFlagAvatarEditingEnabled: ["Changing avatars", null],
};
// stored as utc iso, edited in the admin's local time
function toLocalInput(iso) {
	if (!iso) return "";
	const d = new Date(iso);
	if (isNaN(d.getTime())) return "";
	const p = n => String(n).padStart(2, "0");
	return d.getFullYear() + "-" + p(d.getMonth() + 1) + "-" + p(d.getDate()) + "T" + p(d.getHours()) + ":" + p(d.getMinutes());
}

const SITE_GROUP = { site: "Site", accounts: "Accounts", payments: "Payments", economy: "Economy", games: "Games", social: "Social" };

export function SiteFlags() {
	const can = useCan();
	const editable = can("siteflags.edit");
	const [d, err, reload] = useLoad(() => api("/siteflags"), []);
	const [v, setV] = useState(null);
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	useEffect(() => {
		if (!d) return;
		const o = {};
		d.definitions.forEach(x => { const raw = x.value === null || x.value === undefined ? x.default : x.value; o[x.key] = x.type === "bool" ? String(raw).toLowerCase() === "true" : String(raw || ""); });
		setV(o);
	}, [d]);
	const head = <PageHead crumbs={[{ label: t("Client") }, { label: t("Site flags") }]} title={t("Site flags")} />;
	if (err) return <>{head}<ErrorBox error={err} onRetry={reload} /></>;
	if (!d || !v) return <>{head}<Loading /></>;
	const groups = Object.keys(SITE_GROUP).filter(g => d.definitions.some(x => x.group === g));

	async function save() {
		if (v.FFlagSiteMaintenance && !await ask({ title: t("Maintenance"), body: t("Turn maintenance on? Everyone but this panel loses access to the site."), confirmText: t("Turn on"), danger: true })) return;
		await run(async () => { await api("/siteflags", { method: "PUT", body: v }); reload(); }, t("Saved. The site picks this up within a few seconds."));
	}

	return (
		<>
			{dialog}
			{head}
			{v.FFlagSiteMaintenance && <Notice kind="err">{t("Maintenance is on.")}</Notice>}
			{groups.map(g => (
				<Box key={g} title={t(SITE_GROUP[g])}>
					<Form>
						{d.definitions.filter(x => x.group === g).map(x => {
							const [label, hint] = SITE_FLAG[x.key] || [x.key, null];
							if (x.type === "datetime") return (
								<Row key={x.key} label={t(label)} hint={hint ? t(hint) : null}>
									<span className="inline">
										<input className="input input-auto" type="datetime-local" value={toLocalInput(v[x.key])} disabled={!editable}
											onChange={e => setV({ ...v, [x.key]: e.target.value ? new Date(e.target.value).toISOString() : "" })} aria-label={t(label)} />
										{v[x.key] && editable && <button type="button" className="btn btn-sm btn-link" onClick={() => setV({ ...v, [x.key]: "" })}>{t("Clear")}</button>}
									</span>
								</Row>
							);
							return x.type === "bool" ? (
								<Row key={x.key} label={t(label)} hint={hint ? t(hint) : null}>
									<Check checked={x.key === "FFlagSiteMaintenance" ? v[x.key] : v[x.key]} disabled={!editable} onChange={c => setV({ ...v, [x.key]: c })}>
										{x.key === "FFlagSiteMaintenance" ? (v[x.key] ? t("On") : t("Off")) : (v[x.key] ? t("Enabled") : t("Disabled"))}
									</Check>
								</Row>
							) : (
								<Input key={x.key} label={t(label)} hint={hint ? t(hint) : null} value={v[x.key]} onChange={s => setV({ ...v, [x.key]: s })} maxLength={500} disabled={!editable} />
							);
						})}
					</Form>
				</Box>
			))}
			{editable && <div className="form-foot"><button type="button" className="btn btn-primary" disabled={busy} onClick={save}>{t("Save")}</button></div>}
		</>
	);
}

// --- setup.rophix.lol deployments

const PRODUCT = { player: "Player", studio: "Studio", rcc: "RCC" };

export function Deploy() {
	const can = useCan();
	const [d, err, reload] = useLoad(() => api("/deploy"), []);
	const [tab, setTab] = useState("player");
	const [ask, dialog] = useConfirm();
	const [run] = useAction();
	const [openJob, setOpenJob] = useState(null);
	useEffect(() => {
		if (!d || !d.jobs.some(j => j.state === "Running")) return;
		const id = setInterval(reload, 3000);
		return () => clearInterval(id);
	}, [d]);
	const head = <PageHead crumbs={[{ label: t("Client") }, { label: t("Deployments") }]} title={t("Deployments")} />;
	if (err) return <>{head}<ErrorBox error={err} onRetry={reload} /></>;
	if (!d) return <>{head}<Loading /></>;
	const p = d.products.find(x => x.key === tab);

	async function makeCurrent(v) {
		if (!await ask({ title: t("Make current"), body: t("Make {version} the current {product}? Launchers update to it on their next start.", { version: v.version, product: t(PRODUCT[tab]) }), confirmText: t("Make current") })) return;
		await run(async () => { await api("/deploy/" + tab + "/current", { method: "POST", body: { version: v.version } }); reload(); }, t("{version} is current.", { version: v.version }));
	}
	async function remove(v) {
		if (!await ask({ title: t("Delete version"), body: t("Delete {version} from the setup server?", { version: v.version }), confirmText: t("Delete"), danger: true })) return;
		await run(async () => { await api("/deploy/" + tab + "/" + v.version, { method: "DELETE" }); reload(); }, t("Deleted."));
	}

	return (
		<>
			{dialog}
			{head}
			<Tabs active={tab} onChange={setTab} tabs={[
				...d.products.map(x => ({ key: x.key, label: t(PRODUCT[x.key]) })),
				{ key: "md5", label: t("Allowed clients") }, { key: "history", label: t("Deploy history") },
			]} />
			{p && (
				<>
					<Box title={t("Versions")} flush right={<span className="muted">{t("Current: {version}", { version: p.current || "-" })}</span>}>
						{p.versions.length === 0 ? <div className="pad muted">{t("Nothing published.")}</div> : (
							<table className="grid">
								<thead><tr><th>{t("Version")}</th><th>{t("File version")}</th><th>{t("Published")}</th><th className="num">{t("Files")}</th><th className="num">{t("Download size")}</th><th>{t("Launcher")}</th><th /></tr></thead>
								<tbody>{p.versions.map(v => (
									<tr key={v.version} className={v.current ? "row-sel" : ""}>
										<td className="mono">{v.version}{v.current && <> <Status kind="good">{t("Current")}</Status></>}</td>
										<td className="mono small">{v.fileVersion || ""}</td>
										<td className="small nowrap">{dateTime(v.published)}</td>
										<td className="num mono">{num(v.files)}</td>
										<td className="num mono">{bytes(v.size)}</td>
										<td>{v.hasBootstrapper ? t("Included") : <span className="muted">{t("None")}</span>}</td>
										<td className="actions">{can("deploy.publish") && !v.current && <>
											<button type="button" className="btn btn-sm" onClick={() => makeCurrent(v)}>{t("Make current")}</button>
											<button type="button" className="btn btn-sm" onClick={() => remove(v)}>{t("Delete")}</button>
										</>}</td>
									</tr>))}
								</tbody>
							</table>
						)}
					</Box>
					{can("deploy.publish") && <UploadBuild product={p} onStarted={j => { setOpenJob(j.id); reload(); }} />}
				</>
			)}
			{tab === "md5" && <AllowedMd5 jobs={d.jobs} />}
			{tab === "history" && <History />}
			{tab !== "md5" && tab !== "history" && (
				<Box title={t("Publish jobs")} flush>
					{d.jobs.filter(j => j.product === tab).length === 0 ? <div className="pad muted">{t("No uploads yet.")}</div> : (
						<table className="grid">
							<thead><tr><th>{t("State")}</th><th>{t("File")}</th><th>{t("Started")}</th><th>{t("Version")}</th><th>{t("Exe md5")}</th><th /></tr></thead>
							<tbody>{d.jobs.filter(j => j.product === tab).map(j => <DeployJob key={j.id} j={j} open={openJob === j.id} onToggle={() => setOpenJob(openJob === j.id ? null : j.id)} />)}</tbody>
						</table>
					)}
				</Box>
			)}
		</>
	);
}

function UploadBuild({ product, onStarted }) {
	const [file, setFile] = useState(null);
	const [force, setForce] = useState(false);
	const [progress, setProgress] = useState(null);
	const [run, busy] = useAction();
	const input = useRef(null);
	const go = () => run(async () => {
		const form = new FormData();
		form.append("file", file);
		form.append("force", force ? "true" : "false");
		setProgress(0);
		try {
			const j = await upload("/deploy/" + product.key + "/upload", form, setProgress);
			setFile(null);
			if (input.current) input.current.value = "";
			onStarted(j);
			return j;
		} finally { setProgress(null); }
	}, t("Uploaded, publishing now."));
	return (
		<Box title={t("Upload a build")}>
			<Form onSubmit={() => file && go()} foot={<button type="submit" className="btn btn-primary" disabled={busy || !file}>{progress !== null ? t("Uploading {p}%", { p: Math.round(progress * 100) }) : t("Upload and publish")}</button>}>
				<Row label={t("Build")} hint={t("A .zip of the folder holding {exe}, already patched.", { exe: product.exe })}>
					<input ref={input} type="file" accept=".zip" className="input-file" onChange={e => setFile(e.target.files[0] || null)} />
					{file && <span className="muted small"> {bytes(file.size)}</span>}
				</Row>
				<Row label=""><Check checked={force} onChange={setForce}>{t("Publish even if nothing changed")}</Check></Row>
			</Form>
		</Box>
	);
}

function DeployJob({ j, open, onToggle }) {
	const [d, setD] = useState(null);
	useEffect(() => {
		if (!open) return;
		let dead = false;
		const tick = () => api("/deploy/jobs/" + j.id).then(x => { if (!dead) setD(x); }).catch(() => { });
		tick();
		const id = j.state === "Running" ? setInterval(tick, 1500) : null;
		return () => { dead = true; if (id) clearInterval(id); };
	}, [open, j.state]);
	return (
		<>
			<tr className={"clickable" + (open ? " row-sel" : "")} onClick={onToggle}>
				<td>{j.state === "Done" ? <Status kind="good">{t("Done")}</Status> : j.state === "Failed" ? <Status kind="bad">{t("Failed")}</Status> : <Status kind="blue">{t("Running")}</Status>}</td>
				<td className="small">{j.fileName}</td>
				<td className="small nowrap">{dateTime(j.created)}</td>
				<td className="mono small">{j.version || ""}</td>
				<td className="mono small">{j.exeMd5 || ""}</td>
				<td className="actions"><button type="button" className="btn btn-sm" onClick={e => { e.stopPropagation(); onToggle(); }}>{open ? t("Hide log") : t("Log")}</button></td>
			</tr>
			{open && <tr className="log-row"><td colSpan={6}><pre className="log">{d ? d.log.join("\n") : t("Loading...")}</pre></td></tr>}
		</>
	);
}

function AllowedMd5({ jobs }) {
	const can = useCan();
	const [d, err, reload] = useLoad(() => api("/deploy/allowed-md5").then(x => x.data), []);
	const [text, setText] = useState(null);
	const [run, busy] = useAction();
	useEffect(() => { if (d) setText(d.join("\n")); }, [d]);
	if (err) return <ErrorBox error={err} onRetry={reload} />;
	if (text === null) return <Loading />;
	const suggested = jobs.filter(j => j.product === "player" && j.exeMd5 && !d.includes(j.exeMd5)).map(j => j.exeMd5);
	return (
		<Box title={t("Allowed clients")}>
			<Form onSubmit={() => run(async () => { await api("/deploy/allowed-md5", { method: "PUT", body: { hashes: text.split(/\s+/).filter(Boolean) } }); reload(); }, t("Saved. Game servers started from now on use the new list."))}
				foot={can("deploy.publish") && <button type="submit" className="btn btn-primary" disabled={busy}>{t("Save")}</button>}>
				<TextArea label={t("Player exe md5s")} mono rows={6} value={text} onChange={setText} readOnly={!can("deploy.publish")} hint={t("One per line. Game servers turn away clients whose exe hash is not listed.")} />
				{suggested.length > 0 && can("deploy.publish") && (
					<Row label={t("From uploads")}>
						{[...new Set(suggested)].map(h => <button key={h} type="button" className="btn btn-sm mono" onClick={() => setText(x => (x ? x + "\n" : "") + h)}>{t("Add {hash}", { hash: h })}</button>)}
					</Row>
				)}
			</Form>
		</Box>
	);
}

function History() {
	const [d] = useLoad(() => api("/deploy/history"), []);
	return <Box title={t("Deploy history")}>{!d ? <Loading /> : <pre className="log tall">{d.text.trim() || t("Nothing published.")}</pre>}</Box>;
}
