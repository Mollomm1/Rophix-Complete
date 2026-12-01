import React, { useEffect, useRef, useState } from "react";
import { api } from "../api";
import { t, num, dateTime } from "../i18n";
import { PageHead, Box, Form, Row, Input, TextArea, Check, Status, Notice, useLoad, useCan, useMe, useAction } from "../components/ui";

// what the importer will read from the box: the same rules as the server (Roblox.Admin/Services/RobloxLinks.cs), for the count
const BUNDLE_WORDS = new Set(["bundles", "bundle"]);
const ASSET_WORDS = new Set(["catalog", "library", "asset", "assets", "item", "items", "store", "marketplace", "models", "model", "decals", "decal",
	"audio", "plugins", "plugin", "meshes", "mesh", "images", "image", "videos", "video", "animations", "animation", "fonts"]);
export function parseIds(text) {
	const assets = new Set(), bundles = new Set();
	const isId = s => /^\d{1,19}$/.test(s) && s !== "0" && !/^0+$/.test(s);
	const fromLink = tok => {
		let u;
		try { u = new URL(tok.includes("://") ? tok : "https://" + tok.replace(/^\/+/, "")); } catch (e) { return false; }
		const segs = u.pathname.split("/").filter(Boolean);
		for (let i = 0; i < segs.length - 1; i++) {
			if (!isId(segs[i + 1])) continue;
			const w = segs[i].toLowerCase();
			if (BUNDLE_WORDS.has(w)) { bundles.add(segs[i + 1]); return true; }
			if (ASSET_WORDS.has(w)) { assets.add(segs[i + 1]); return true; }
		}
		for (const [k, v] of u.searchParams) {
			if (!isId(v)) continue;
			const key = k.toLowerCase();
			if (key === "bundleid") { bundles.add(v); return true; }
			if (key === "id" || key === "assetid") { assets.add(v); return true; }
		}
		return false;
	};
	const t = (text || "").replace(/\bbundle\s*[:#]?\s+(\d+)\b|\bbundle\s*[:#]\s*(\d+)\b/gi, (_, a, b) => " b" + (a || b) + " ");
	for (const raw of t.split(/[\s,;]+/)) {
		const tok = raw.trim().replace(/^[<>()[\]"']+|[<>()[\]"']+$/g, "");
		if (!tok) continue;
		let m;
		if ((m = /^#?(\d{1,19})$/.exec(tok))) { if (isId(m[1])) assets.add(m[1]); continue; }
		if ((m = /^(?:b|bundle)[:#]?(\d+)$/i.exec(tok))) { if (isId(m[1])) bundles.add(m[1]); continue; }
		if ((m = /^rbxassetid:\/\/(\d{1,19})/i.exec(tok))) { assets.add(m[1]); continue; }
		if (/[/?]/.test(tok)) fromLink(tok);
	}
	return { assets: [...assets], bundles: [...bundles] };
}

// roblox asset ids in, catalog items out. wayback first, live roblox second (only live while wayback is down)
export default function Import() {
	const me = useMe();
	const can = useCan();
	const [ids, setIds] = useState("");
	const [o, setO] = useState({ list: can("catalog.edit"), forSale: true, keepPrice: true, price: "0", featured: false, recursive: true, overwrite: false, liveOnly: false });
	const [who, setWho] = useState("");
	const [m, setM] = useState({ ids: "", overwrite: false, liveOnly: false });
	const modelCount = parseIds(m.ids).assets.length;
	const [g, setG] = useState({ query: "", owner: String(me.id), group: "" });
	const [open, setOpen] = useState(null);
	const [state, , reload] = useLoad(() => Promise.all([api("/import/jobs"), api("/import/wayback").catch(() => null)]).then(([j, wb]) => ({ jobs: j.data, wb })), []);
	const jobs = state && state.jobs, wb = state && state.wb;
	const [run, busy] = useAction();
	const set = (k, v) => setO(x => ({ ...x, [k]: v }));
	const parsed = parseIds(ids), count = parsed.assets.length + parsed.bundles.length;
	useEffect(() => {
		const id = setInterval(reload, 3000);
		return () => clearInterval(id);
	}, []);

	const start = () => run(async () => {
		const j = await api("/import", {
			method: "POST",
			body: { ids, list: o.list, forSale: o.forSale, price: o.keepPrice ? null : Math.max(0, parseInt(o.price, 10) || 0), featured: o.featured, recursive: o.recursive, overwrite: o.overwrite, liveOnly: o.liveOnly }
		});
		setOpen(j.id);
		setIds("");
		reload();
		return j;
	}, j => t("Import started. Items: {n}.", { n: num(j.assetIds.length + (j.bundleIds || []).length) }));

	const startModels = () => run(async () => {
		const j = await api("/import/model", { method: "POST", body: { ids: m.ids, overwrite: m.overwrite, liveOnly: m.liveOnly } });
		setOpen(j.id);
		setM(x => ({ ...x, ids: "" }));
		reload();
		return j;
	}, j => t("Import started. Items: {n}.", { n: num(j.assetIds.length) }));

	const startUser = () => run(async () => {
		const j = await api("/import/user", { method: "POST", body: { query: who } });
		setOpen(j.id);
		setWho("");
		reload();
		return j;
	}, t("User import started."));

	const startGame = () => run(async () => {
		const j = await api("/import/game", {
			method: "POST",
			body: { query: g.query, ownerUserId: parseInt(g.owner, 10) || null, groupId: parseInt(g.group, 10) || null }
		});
		setOpen(j.id);
		setG(x => ({ ...x, query: "" }));
		reload();
		return j;
	}, t("Game import started."));

	return (
		<>
			<PageHead crumbs={[{ label: t("Content") }, { label: t("Roblox import") }]} title={t("Roblox import")} />
			{wb && wb.enabled && !wb.up && <Notice kind="warn">{t("The Wayback Machine is down. Imports use live Roblox until it is back.")}</Notice>}
			{!me.liveImportConfigured && <Notice kind="warn">{t("Live Roblox has no login set, so assets missing from the Wayback Machine fail. Set it in Settings.")}</Notice>}
			{can("assets.import") && (
				<Box title={t("Assets and bundles")}>
					<Form onSubmit={() => count && start()} foot={<button className="btn btn-primary" type="submit" disabled={busy || !count}>{count ? t("Import ({n})", { n: num(count) }) : t("Import")}</button>}>
						<TextArea label={t("Ids or links")} mono rows={5} value={ids} onChange={setIds}
							onKeyDown={e => { if (e.key === "Enter" && e.ctrlKey && count && !busy) { e.preventDefault(); start(); } }}
							placeholder={"48474313\nhttps://www.roblox.com/catalog/1028606/Red-Baseball-Cap\nhttps://www.roblox.com/bundles/75/Ninja-Animation-Package"} />
						<Row label={t("Listing")}>
							<div className="checks">
								<Check checked={o.list} disabled={!can("catalog.edit")} onChange={v => set("list", v)}>{t("List in the avatar shop")}</Check>
								{o.list && <Check checked={o.forSale} onChange={v => set("forSale", v)}>{t("For sale")}</Check>}
								{o.list && <Check checked={o.featured} onChange={v => set("featured", v)}>{t("Featured")}</Check>}
								{o.list && <Check checked={o.keepPrice} onChange={v => set("keepPrice", v)}>{t("Keep the Roblox price")}</Check>}
							</div>
						</Row>
						{o.list && !o.keepPrice && <Input label={t("Price (R$)")} type="number" min="0" size="sm" value={o.price} onChange={v => set("price", v)} />}
						<Row label={t("Fetch")}>
							<div className="checks">
								<Check checked={o.recursive} onChange={v => set("recursive", v)}>{t("Include meshes and textures it uses")}</Check>
								<Check checked={o.overwrite} onChange={v => set("overwrite", v)}>{t("Download again if already stored")}</Check>
								<Check checked={o.liveOnly} onChange={v => set("liveOnly", v)}>{t("Skip the Wayback Machine")}</Check>
							</div>
						</Row>
					</Form>
				</Box>
			)}
			{can("assets.import") && (
				<Box title={t("Models")}>
					<Form onSubmit={() => modelCount && startModels()} foot={<button className="btn btn-primary" type="submit" disabled={busy || !modelCount}>{modelCount ? t("Import ({n})", { n: num(modelCount) }) : t("Import")}</button>}>
						<TextArea label={t("Ids or links")} mono rows={3} value={m.ids} onChange={v => setM(x => ({ ...x, ids: v }))}
							placeholder={"https://www.roblox.com/library/172732271\n4416634388"}
							hint={t("Brings in models under their Roblox ids with the meshes, images and sounds they use and the modules their scripts require by id, so require(id) works in game. Scripts written for newer Roblox may not run on this version.")} />
						<Row label={t("Fetch")}>
							<div className="checks">
								<Check checked={m.overwrite} onChange={v => setM(x => ({ ...x, overwrite: v }))}>{t("Download again if already stored")}</Check>
								<Check checked={m.liveOnly} onChange={v => setM(x => ({ ...x, liveOnly: v }))}>{t("Skip the Wayback Machine")}</Check>
							</div>
						</Row>
					</Form>
				</Box>
			)}
			{can("users.import") && (
				<Box title={t("Roblox user")}>
					<Form onSubmit={() => who.trim() && startUser()} foot={<button className="btn btn-primary" type="submit" disabled={busy || !who.trim()}>{t("Import user")}</button>}>
						<Input label={t("Username, id or link")} value={who} onChange={setWho} placeholder="builderman"
							hint={t("Creates the account with the same name and no password, with the items they wear. Claim it on the user page.")} />
					</Form>
				</Box>
			)}
			{can("games.import") && (
				<Box title={t("Roblox game")}>
					<Form onSubmit={() => g.query.trim() && startGame()} foot={<button className="btn btn-primary" type="submit" disabled={busy || !g.query.trim()}>{t("Import game")}</button>}>
						<Input label={t("Game link or id")} value={g.query} onChange={v => setG(x => ({ ...x, query: v }))} placeholder="https://www.roblox.com/games/920587237"
							hint={t("Brings in the game page, places, game passes, developer products, icon and thumbnails with their Roblox ids. Place files are not public: the owner uploads them on the game's configure page.")} />
						<Input label={t("Owner user id")} type="number" min="1" size="sm" value={g.owner} onChange={v => setG(x => ({ ...x, owner: v }))} />
						<Input label={t("Group id (optional)")} type="number" min="1" size="sm" value={g.group} onChange={v => setG(x => ({ ...x, group: v }))}
							hint={t("Set it to make a group here own the game instead.")} />
					</Form>
				</Box>
			)}
			<Box title={t("Jobs")} flush>
				{!jobs || jobs.length === 0 ? <div className="pad muted">{t("No imports yet.")}</div> : (
					<table className="grid">
						<thead><tr><th>{t("State")}</th><th>{t("Started")}</th><th>{t("Items")}</th><th className="num">{t("Done")}</th><th className="num">{t("Failed")}</th><th /></tr></thead>
						<tbody>{jobs.map(j => <JobRow key={j.id} job={j} open={open === j.id} onToggle={() => setOpen(open === j.id ? null : j.id)} reload={reload} />)}</tbody>
					</table>
				)}
			</Box>
		</>
	);
}

const jobIds = j => (j.gameQuery ? [t("game {name}", { name: j.gameQuery })] : j.userQuery ? [t("user {name}", { name: j.userQuery })] : j.assetIds.map(String).concat((j.bundleIds || []).map(id => "b" + id)));
const STATE = { Queued: "Queued", Running: "Running", Done: "Done", Cancelled: "Cancelled" };

function JobRow({ job, open, onToggle, reload }) {
	const [detail, setDetail] = useState(null);
	const logRef = useRef(null);
	const live = job.state === "Running" || job.state === "Queued";
	const [run] = useAction();
	useEffect(() => {
		if (!open) return;
		let dead = false;
		const tick = () => api("/import/jobs/" + job.id).then(d => { if (!dead) setDetail(d); }).catch(() => { });
		tick();
		const id = live ? setInterval(tick, 1500) : null;
		return () => { dead = true; if (id) clearInterval(id); };
	}, [open, live, job.id]);
	useEffect(() => { if (logRef.current) logRef.current.scrollTop = logRef.current.scrollHeight; }, [detail]);
	const ids = jobIds(job);
	const kind = job.state === "Done" ? (job.failed ? "warn" : "good") : job.state === "Cancelled" ? "grey" : "blue";
	return (
		<>
			<tr className={"clickable" + (open ? " row-sel" : "")} onClick={e => { if (!e.target.closest("button")) onToggle(); }}>
				<td><Status kind={kind}>{t(STATE[job.state] || job.state)}</Status></td>
				<td className="small nowrap">{dateTime(job.created)}</td>
				<td className="mono small">{ids.slice(0, 5).join(", ")}{ids.length > 5 ? " " + t("and {n} more", { n: num(ids.length - 5) }) : ""}</td>
				<td className="num mono">{job.done}</td>
				<td className={"num mono" + (job.failed ? " text-bad" : "")}>{job.failed}</td>
				<td className="actions">
					<button type="button" className="btn btn-sm" onClick={onToggle}>{open ? t("Hide log") : t("Log")}</button>
					{live && <button type="button" className="btn btn-sm" onClick={() => run(async () => { await api("/import/jobs/" + job.id + "/cancel", { method: "POST" }); reload(); }, t("The job stops after the current item."))}>{t("Stop")}</button>}
				</td>
			</tr>
			{open && (
				<tr className="log-row">
					<td colSpan={6}>
						<pre className="log" ref={logRef}>
							{detail ? detail.log.map((l, i) => <div key={i} className={/FAILED/.test(l) ? "log-bad" : /listed|stored/.test(l) ? "log-good" : ""}>{l}</div>) : t("Loading...")}
						</pre>
					</td>
				</tr>
			)}
		</>
	);
}
