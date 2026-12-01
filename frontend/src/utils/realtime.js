import { HubConnectionBuilder, HubConnectionState, LogLevel } from "@microsoft/signalr";

let conn = null;
let url = null;
const subs = {}; // namespace -> Set(fn)
const stateSubs = new Set();

function emitState() {
	const on = !!conn && conn.state === HubConnectionState.Connected;
	stateSubs.forEach(fn => fn(on));
}

export function startRealtime(hubUrl) {
	if (conn && url === hubUrl) return;
	stopRealtime();
	url = hubUrl;
	conn = new HubConnectionBuilder()
		.withUrl(hubUrl, { withCredentials: true })
		.withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
		.configureLogging(LogLevel.Warning)
		.build();
	conn.on("notification", (ns, detail) => {
		let d = detail;
		try { d = typeof detail === "string" ? JSON.parse(detail) : detail; } catch (e) { }
		(subs[ns] || new Set()).forEach(fn => { try { fn(d); } catch (e) { } });
	});
	conn.onreconnecting(emitState);
	conn.onreconnected(emitState);
	conn.onclose(() => {
		emitState();
		setTimeout(() => { if (conn && conn.state === HubConnectionState.Disconnected) conn.start().then(emitState).catch(() => { }); }, 30000);
	});
	conn.start().then(emitState).catch(() => emitState());
}

export function stopRealtime() {
	if (!conn) return;
	const c = conn;
	conn = null;
	url = null;
	c.stop().catch(() => { });
	emitState();
}

export function subscribe(ns, fn) {
	(subs[ns] = subs[ns] || new Set()).add(fn);
	return () => subs[ns].delete(fn);
}

export function onRealtimeState(fn) {
	stateSubs.add(fn);
	fn(!!conn && conn.state === HubConnectionState.Connected);
	return () => stateSubs.delete(fn);
}
