import React, { useEffect, useRef, useState } from "react";
import { api } from "../api";
import { t, num, bytes, dateTime, ago, time } from "../i18n";
import { PageHead, Box, Cols, Col, Form, Row, Input, Check, Status, Loading, ErrorBox, Filters, useLoad, useCan, useMe, useAction, useConfirm, KV, Mono } from "../components/ui";

export function Services() {
	const can = useCan();
	const [d, err, reload] = useLoad(() => api("/system/services"), []);
	const [ask, dialog] = useConfirm();
	const [run] = useAction();
	useEffect(() => {
		const id = setInterval(reload, 15000);
		return () => clearInterval(id);
	}, []);
	async function restart(s) {
		if (!await ask({ title: t("Restart {name}", { name: s.name }), body: s.name === "arbiter" ? t("Restarting the arbiter also stops every running game server.") : t("Restart {name}? Requests to it fail for a few seconds.", { name: s.name }), confirmText: t("Restart"), danger: s.name === "arbiter" || s.name === "Roblox.Gateway" })) return;
		await run(async () => { await api("/system/restart", { method: "POST", body: { name: s.name } }); setTimeout(reload, 4000); }, t("Restarting {name}.", { name: s.name }));
	}
	return (
		<>
			{dialog}
			<PageHead crumbs={[{ label: t("System") }, { label: t("Services") }]} title={t("Services")}>
				<button type="button" className="btn" onClick={reload}>{t("Refresh")}</button>
			</PageHead>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : (
				<table className="grid">
					<thead><tr><th>{t("Service")}</th><th>{t("Status")}</th><th className="num">{t("Processes")}</th><th className="num">{t("Memory")}</th><th className="num">{t("CPU time")}</th><th className="num">{t("Threads")}</th><th>{t("Running since")}</th><th /></tr></thead>
					<tbody>
						{d.data.map(s => {
							const up = s.processes > 0;
							const health = s.consul === null || s.consul === undefined ? null : s.healthy === null || s.healthy === undefined ? 0 : s.healthy;
							const kind = !up ? "bad" : health === null ? "good" : health === 0 ? "bad" : health < s.instances ? "warn" : "good";
							return (
								<tr key={s.name} className={kind === "bad" ? "row-bad" : ""}>
									<td className="mono">{s.name}</td>
									<td><Status kind={kind}>{!up ? t("Not running") : kind === "bad" ? t("Not registered") : kind === "warn" ? t("Degraded") : t("Running")}</Status></td>
									<td className="num mono">{s.processes}</td>
									<td className="num mono">{s.memory ? bytes(s.memory) : ""}</td>
									<td className="num mono">{up ? num(s.cpuSeconds) + " s" : ""}</td>
									<td className="num mono">{up ? num(s.threads) : ""}</td>
									<td className="small nowrap">{s.started ? ago(s.started) : ""}</td>
									<td className="actions">
										{can("system.logs") && <a className="btn btn-sm" href={"#logs/" + s.name}>{t("Logs")}</a>}
										{can("system.restart") && s.name !== "consul" && s.name !== "seaweed" && <button type="button" className="btn btn-sm" onClick={() => restart(s)}>{t("Restart")}</button>}
									</td>
								</tr>
							);
						})}
					</tbody>
				</table>
			)}
		</>
	);
}

const LOG_NAMES = ["stack", "nomad", "Roblox.Gateway", "Roblox.Authentication", "Roblox.AccountInformation", "Roblox.Users", "Roblox.PrivateMessages", "Roblox.Economy",
	"Roblox.PremiumFeatures", "Roblox.AssetDelivery", "Roblox.Friends", "Roblox.TextFilter", "Roblox.Followings", "Roblox.UserModeration", "Roblox.Chat", "Roblox.RealTime",
	"Roblox.AccountSettings", "Roblox.Presence", "Roblox.Inventory", "Roblox.ClientSettings", "Roblox.ApiProxy", "Roblox.Badges", "Roblox.Groups", "Roblox.Catalog",
	"Roblox.Avatar", "Roblox.Thumbnails", "Roblox.Games", "Roblox.Notifications", "Roblox.Web", "Roblox.Admin", "arbiter"];

export function Logs({ name }) {
	const svc = name || "Roblox.Gateway";
	const [filter, setFilter] = useState("");
	const [lines, setLines] = useState(300);
	const [follow, setFollow] = useState(true);
	const [d, err, reload] = useLoad(() => api("/system/logs/" + encodeURIComponent(svc) + "?lines=" + lines + "&filter=" + encodeURIComponent(filter)), [svc, lines, filter]);
	const refs = useRef([]);
	useEffect(() => {
		if (!follow) return;
		const id = setInterval(reload, 5000);
		return () => clearInterval(id);
	}, [follow, svc, lines, filter]);
	useEffect(() => { if (follow) refs.current.forEach(el => { if (el) el.scrollTop = el.scrollHeight; }); }, [d]);
	return (
		<>
			<PageHead crumbs={[{ label: t("System") }, { label: t("Logs") }, { label: svc }]} title={t("Logs")} />
			<Filters value={filter} placeholder={t("Only lines containing")} onSearch={setFilter}>
				<select className="input input-auto" value={svc} onChange={e => { window.location.hash = "logs/" + e.target.value; }} aria-label={t("Service")}>
					{LOG_NAMES.map(n => <option key={n} value={n}>{n}</option>)}
				</select>
				<select className="input input-auto" value={lines} onChange={e => setLines(Number(e.target.value))} aria-label={t("Lines")}>
					{[100, 300, 1000, 3000].map(n => <option key={n} value={n}>{t("{n} lines", { n: num(n) })}</option>)}
				</select>
				<Check checked={follow} onChange={setFollow}>{t("Follow")}</Check>
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.map((f, i) => (
				<Box key={f.file} title={f.file} right={<span className="muted small">{f.updated ? t("{size}, written {when}", { size: bytes(f.size), when: ago(f.updated) }) : t("Missing")}</span>}>
					<pre className={"log tall" + (f.file.endsWith(".err.log") ? " log-err" : "")} ref={el => { refs.current[i] = el; }}>
						{f.lines.length ? f.lines.map((l, j) => <div key={j} className={/\b(fail|error|exception|crit)/i.test(l) ? "log-bad" : /\bwarn/i.test(l) ? "log-warn" : ""}>{l}</div>) : <span className="muted">{t("Empty.")}</span>}
					</pre>
				</Box>
			))}
		</>
	);
}

export function Rendering() {
	const can = useCan();
	const me = useMe();
	const [d, err, reload] = useLoad(() => api("/system/arbiter"), []);
	useEffect(() => {
		const id = setInterval(reload, 10000);
		return () => clearInterval(id);
	}, []);
	const h = d && d.up ? d.health : null;
	return (
		<>
			<PageHead crumbs={[{ label: t("System") }, { label: t("Rendering") }]} title={t("Rendering")}>
				<button type="button" className="btn" onClick={reload}>{t("Refresh")}</button>
			</PageHead>
			<Cols>
				<Col>
					<Box title={t("Render arbiter")} flush>
						{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : !d.up ? <div className="pad"><Status kind="bad">{t("Not reachable")}</Status></div> : (
							<>
								<div className="pad"><KV rows={[[t("Open jobs"), num(h.jobs)], [t("Most render processes"), num(h.max)]]} /></div>
								<table className="grid">
									<thead><tr><th className="num">{t("Port")}</th><th>{t("State")}</th><th className="num">{t("Jobs done")}</th><th>{t("Current job")}</th></tr></thead>
									<tbody>
										{h.workers.map(w => (
											<tr key={w.port}>
												<td className="num mono">{w.port}</td>
												<td>{!w.alive ? <Status kind="bad">{t("Dead")}</Status> : w.ready ? <Status kind="good">{t("Ready")}</Status> : <Status kind="warn">{t("Starting")}</Status>}</td>
												<td className="num mono">{num(w.jobs)}</td>
												<td className="mono small">{w.job || <span className="muted">{t("Idle")}</span>}</td>
											</tr>
										))}
										{h.workers.length === 0 && <tr><td colSpan={4} className="muted">{t("No render processes, the first one starts on demand.")}</td></tr>}
									</tbody>
								</table>
								{h.errors && h.errors.length > 0 && <details className="pad"><summary>{t("Recent errors: {n}", { n: num(h.errors.length) })}</summary><pre className="log">{h.errors.join("\n")}</pre></details>}
							</>
						)}
					</Box>
					{d && d.up && d.gameservers && (
						<Box title={t("Game server processes")} flush>
							<table className="grid">
								<thead><tr><th>{t("Job id")}</th><th className="num">{t("Place")}</th><th className="num">{t("Port")}</th><th className="num">{t("Process")}</th><th>{t("Started")}</th></tr></thead>
								<tbody>
									{d.gameservers.servers.map(s => <tr key={s.jobId}><td className="mono small">{s.jobId}</td><td className="num mono">{s.placeId}</td><td className="num mono">{s.port}</td><td className="num mono">{s.pid}</td><td className="small">{ago(s.started)}</td></tr>)}
									{d.gameservers.servers.length === 0 && <tr><td colSpan={5} className="muted">{t("None running.")}</td></tr>}
								</tbody>
							</table>
						</Box>
					)}
				</Col>
				<Col>
					{can("thumbnails.manage") && <ThumbCache />}
					{can("thumbnails.manage") && me.emoteCalibration && <EmoteCamera />}
				</Col>
			</Cols>
		</>
	);
}

function ThumbCache() {
	const [f, setF] = useState({ userId: "", placeId: "", outfitId: "" });
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	const n = v => (v ? Number(v) : null);
	return (
		<Box title={t("Thumbnail cache")}>
			{dialog}
			<Form onSubmit={() => run(() => api("/system/thumbnails/invalidate", { method: "POST", body: { userId: n(f.userId), placeId: n(f.placeId), outfitId: n(f.outfitId) } }), t("Cleared, they render again on the next request."))}
				foot={<>
					<button type="submit" className="btn btn-primary" disabled={busy || !(f.userId || f.placeId || f.outfitId)}>{t("Clear")}</button>
					<span className="spacer" />
					<button type="button" className="btn" disabled={busy} onClick={async () => {
						if (!await ask({ title: t("Redraw emote thumbnails"), body: t("Drop every cached emote thumbnail so they all render again?"), confirmText: t("Redraw") })) return;
						run(() => api("/system/thumbnails/flush", { method: "POST", body: { kind: "AnimationSilhouette" } }), r => t("Renders dropped: {n}.", { n: num(r.rows) }));
					}}>{t("Redraw emote thumbnails")}</button>
				</>}>
				<Input label={t("User id")} size="sm" value={f.userId} onChange={v => setF({ ...f, userId: v.replace(/\D/g, "") })} />
				<Input label={t("Place id")} size="sm" value={f.placeId} onChange={v => setF({ ...f, placeId: v.replace(/\D/g, "") })} />
				<Input label={t("Outfit id")} size="sm" value={f.outfitId} onChange={v => setF({ ...f, outfitId: v.replace(/\D/g, "") })} />
			</Form>
		</Box>
	);
}

const SLIDERS = [
	{ key: "yaw", label: "Yaw", min: -180, max: 180, step: 1 },
	{ key: "pitch", label: "Pitch", min: -80, max: 80, step: 1 },
	{ key: "zoom", label: "Zoom", min: 0.2, max: 3, step: 0.05 },
	{ key: "fov", label: "Field of view", min: 1, max: 90, step: 1 },
	{ key: "offsetX", label: "Offset X", min: -5, max: 5, step: 0.05 },
	{ key: "offsetY", label: "Offset Y", min: -5, max: 5, step: 0.05 },
];

// live rcc preview of the emote silhouette camera (EmoteCalibration:Enabled)
function EmoteCamera() {
	const [cam, setCam] = useState(null);
	const [emotes] = useLoad(() => api("/assets?assetTypeId=61&take=60").then(d => d.data), []);
	const [assetId, setAssetId] = useState("");
	const [img, setImg] = useState(null);
	const [rendering, setRendering] = useState(false);
	const [run, busy] = useAction();
	const seq = useRef(0);
	const timer = useRef(0);
	useEffect(() => { api("/emote-camera").then(setCam).catch(() => { }); }, []);
	useEffect(() => { if (emotes && emotes.length && !assetId) setAssetId(String(emotes[0].id)); }, [emotes]);
	useEffect(() => {
		if (!cam || !assetId) return;
		clearTimeout(timer.current);
		timer.current = setTimeout(async () => {
			const my = ++seq.current;
			setRendering(true);
			try {
				const res = await fetch("/api/emote-camera/preview", { method: "POST", credentials: "include", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ assetId: Number(assetId), camera: cam }) });
				if (res.ok && my === seq.current) {
					const url = URL.createObjectURL(await res.blob());
					setImg(old => { if (old) URL.revokeObjectURL(old); return url; });
				}
			} finally { if (my === seq.current) setRendering(false); }
		}, 600);
		return () => clearTimeout(timer.current);
	}, [cam, assetId]);
	if (!cam) return null;
	return (
		<Box title={t("Emote thumbnail camera")}>
			<div className="emotecam">
				<div className={"emotecam-img" + (rendering ? " busy" : "")}>{img ? <img src={img} alt="" /> : <Loading />}</div>
				<Form onSubmit={() => run(() => api("/emote-camera", { method: "PUT", body: cam }), t("Saved, emote thumbnails render again."))}
					foot={<button type="submit" className="btn btn-primary" disabled={busy}>{t("Save")}</button>}>
					<Row label={t("Emote")}>
						<select className="input input-auto" value={assetId} onChange={e => setAssetId(e.target.value)}>
							{(emotes || []).map(e => <option key={e.id} value={e.id}>{e.name}</option>)}
						</select>
					</Row>
					{SLIDERS.map(s => (
						<Row key={s.key} label={t(s.label)}>
							<span className="inline">
								<input type="range" min={s.min} max={s.max} step={s.step} value={cam[s.key]} onChange={e => setCam({ ...cam, [s.key]: Number(e.target.value) })} aria-label={t(s.label)} />
								<Mono>{cam[s.key]}</Mono>
							</span>
						</Row>
					))}
				</Form>
			</div>
		</Box>
	);
}
