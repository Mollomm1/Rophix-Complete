import React, { useEffect, useMemo, useRef, useState } from "react";
import { api } from "../api";
import { t, num, bytes, dateTime, time, ago } from "../i18n";
import { PageHead, Box, Status, Loading, Empty, ErrorBox, Filters, Check, useLoad, rowOpen, Mono } from "../components/ui";

const KIND = { Public: "Public", Private: "Private server", TeamCreate: "Team Create", TeamTest: "Team Test" };

export default function ServerLogs({ q }) {
	const kw = q.get("q") || "";
	const spares = q.get("spares") === "1";
	const [d, err, reload] = useLoad(() => api("/serverlogs?q=" + encodeURIComponent(kw) + (spares ? "&spares=true" : "")), [kw, spares]);
	const nav = (k, v) => {
		const n = new URLSearchParams(q.toString());
		if (v) n.set(k, v); else n.delete(k);
		window.location.hash = "serverlogs" + (n.toString() ? "?" + n.toString() : "");
	};
	return (
		<>
			<PageHead crumbs={[{ label: t("Games") }, { label: t("Server logs") }]} title={t("Server logs")} sub={d ? t("Logs: {n}", { n: num(d.total) }) : null}>
				<button type="button" className="btn" onClick={reload}>{t("Refresh")}</button>
			</PageHead>
			<Filters value={kw} placeholder={t("Job id, game, place or universe id")} onSearch={v => nav("q", v)}>
				<Check checked={spares} onChange={v => nav("spares", v ? "1" : "")}>{t("Include spare processes")}</Check>
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("No server logs.")}</Empty> : (
				<table className="grid">
					<thead><tr><th>{t("Game")}</th><th>{t("Job id")}</th><th>{t("Kind")}</th><th>{t("Status")}</th><th>{t("Started")}</th><th>{t("Last written")}</th><th className="num">{t("Size")}</th><th /></tr></thead>
					<tbody>
						{d.data.map(l => (
							<tr key={l.version + l.name} className="clickable" onClick={rowOpen("serverlogs/" + l.name)}>
								<td>{l.spare ? <span className="muted">{t("Spare process")}</span> : l.universeId ? <a href={"#games/" + l.universeId}>{l.gameName || l.universeId}</a> : <span className="muted">{t("Unknown")}</span>}</td>
								<td className="mono small"><a href={"#serverlogs/" + l.name}>{l.jobId || l.name}</a></td>
								<td className="small">{l.kind ? t(KIND[l.kind]) : ""}</td>
								<td>{l.status === "Running" ? <Status kind="good">{t("Running")}</Status> : l.status ? <Status>{t(l.status === "Closed" ? "Closed" : l.status)}</Status> : ""}</td>
								<td className="small nowrap">{l.created ? dateTime(l.created) : ""}</td>
								<td className="small nowrap" title={dateTime(l.updated)}>{ago(l.updated)}</td>
								<td className="num mono">{bytes(l.size)}</td>
								<td className="actions"><a className="btn btn-sm" href={"/api/serverlogs/" + l.name + "?download=true"}>{t("Download")}</a></td>
							</tr>
						))}
					</tbody>
				</table>
			)}
		</>
	);
}

// "1793740718.06612,35cc,6,GameServer,...,<job> [DFLog::NetworkAudit] text" -> time, channel, text
const LINE = /^(\d{9,11}\.\d+),[0-9a-f]+,\d+(?:,[^ \[]*)?\s(?:\[(\w+::\w+)\]\s)?([\s\S]*)$/;
function parse(l) {
	const m = LINE.exec(l);
	if (!m) return { at: null, channel: "", text: l };
	return { at: new Date(parseFloat(m[1]) * 1000), channel: m[2] || "", text: m[3] };
}
const levelOf = (channel, text) =>
	/error|exception|crash|fail/i.test(channel + " " + text) ? "log-bad" : /warn/i.test(channel + " " + text) ? "log-warn" : /Output/.test(channel) ? "log-good" : "";

export function ServerLog({ name }) {
	const [lines, setLines] = useState(1000);
	const [filter, setFilter] = useState("");
	const [quiet, setQuiet] = useState(true);
	const [follow, setFollow] = useState(true);
	const [d, err, reload] = useLoad(() => api("/serverlogs/" + encodeURIComponent(name) + "?lines=" + lines + "&filter=" + encodeURIComponent(filter)), [name, lines, filter]);
	const [list] = useLoad(() => api("/serverlogs?q=" + encodeURIComponent(name.replace(/^gs-|\.log$/g, "")) + "&spares=true"), [name]);
	const info = list && list.data.find(x => x.name === name);
	const box = useRef(null);
	const live = info && info.status === "Running";
	useEffect(() => {
		if (!follow || !live) return;
		const id = setInterval(reload, 4000);
		return () => clearInterval(id);
	}, [follow, live, name, lines, filter]);
	useEffect(() => { if (follow && box.current) box.current.scrollTop = box.current.scrollHeight; }, [d]);
	const rows = useMemo(() => (d ? d.lines.map(parse).filter(r => !quiet || r.channel !== "DFLog::NetworkAudit") : []), [d, quiet]);

	return (
		<>
			<PageHead crumbs={[{ label: t("Games") }, { label: t("Server logs"), href: "#serverlogs" }, { label: info && info.jobId ? info.jobId : name }]}
				title={info && info.gameName ? info.gameName : t("Server log")} sub={info && info.jobId ? <Mono>{info.jobId}</Mono> : name}>
				<a className="btn" href={"/api/serverlogs/" + name + "?download=true"}>{t("Download")}</a>
				<button type="button" className="btn" onClick={reload}>{t("Refresh")}</button>
			</PageHead>
			<Filters value={filter} placeholder={t("Only lines containing")} onSearch={setFilter}>
				<select className="input input-auto" value={lines} onChange={e => setLines(Number(e.target.value))} aria-label={t("Lines")}>
					{[300, 1000, 3000, 10000].map(n => <option key={n} value={n}>{t("{n} lines", { n: num(n) })}</option>)}
				</select>
				<Check checked={quiet} onChange={setQuiet}>{t("Hide network audit lines")}</Check>
				{live && <Check checked={follow} onChange={setFollow}>{t("Follow")}</Check>}
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : (
				<Box title={info ? (live ? t("Running") : info.status ? t(info.status) : t("Log")) : t("Log")}
					right={<span className="muted small">{t("{size}, written {when}", { size: bytes(d.size), when: ago(d.updated) })}</span>} flush>
					{rows.length === 0 ? <div className="pad muted">{t("Empty.")}</div> : (
						<div className="srvlog" ref={box}>
							<table>
								<tbody>
									{rows.map((r, i) => (
										<tr key={i} className={levelOf(r.channel, r.text)}>
											<td className="srvlog-time" title={r.at ? dateTime(r.at) : ""}>{r.at ? time(r.at) : ""}</td>
											<td className="srvlog-ch">{r.channel.replace(/^D?F?Log::/, "")}</td>
											<td className="srvlog-text">{r.text}</td>
										</tr>
									))}
								</tbody>
							</table>
						</div>
					)}
				</Box>
			)}
		</>
	);
}
