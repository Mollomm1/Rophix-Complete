// rophix-relay: a Wisp v1 server (https://github.com/MercuryWorkshop/wisp-protocol) for the web client at play.rophix.lol.
// The browser can't open raw TCP/UDP sockets, so the client tunnels them over one WebSocket to here (wss://relay.rophix.lol/).
//
// It only reaches Rophix, never anything else:
//   * TCP: a *.rophix.lol name (admin.rophix.lol excluded) on 443 only, always connected to Apache's relay ingress on this machine
//     (127.0.0.1:8443). The TLS ClientHello is read first and its server name must be an allowed Rophix name too, and nothing
//     that isn't TLS gets through, so a stream can only ever be an HTTPS request to the public site.
//     Every stream starts with a PROXY protocol line carrying the visitor's own address: Apache, and behind it the gateway and
//     the services, see the player exactly as if they came from the internet, never as this machine (127.0.0.1 is trusted by
//     parts of the backend). The gateway refuses internal paths and internal keys from the internet, so that holds here too.
//   * UDP: a Rophix name or this server's address, on a game server port (GameServers:UdpBasePort .. +Max in the arbiter's
//     appsettings), always sent to 127.0.0.1. Nothing else on loopback (arbiter, rcc, soap, consul, vault, the services) is reachable.
// Every other CONNECT is closed with 0x48 (blocked).
//
// Apache proxies relay.rophix.lol to RELAY_LISTEN (127.0.0.1:6420). Nomad runs it (deploy/stack.py, group "relay") as
// bins\relay\rophix-relay.exe (a copy of node.exe). Each visitor gets RATE bytes a second (both ways together), BURST at once:
// over that, the relay stops reading from them until it refills (nothing is dropped, they just slow down).
"use strict";
const http = require("http");
const net = require("net");
const dgram = require("dgram");
const fs = require("fs");
const path = require("path");
const { WebSocketServer } = require("ws");

const ROOT = path.resolve(__dirname, "..");
const LISTEN_HOST = process.env.RELAY_HOST || "127.0.0.1";
const LISTEN_PORT = Number(process.env.RELAY_PORT || 6420);
const ORIGINS = (process.env.RELAY_ORIGINS || "https://play.rophix.lol").split(",").map(s => s.trim()).filter(Boolean);
const DOMAIN = (process.env.RELAY_DOMAIN || "rophix.lol").toLowerCase();
const BLOCKED_NAMES = new Set((process.env.RELAY_BLOCKED || "admin." + DOMAIN).split(",").map(s => s.trim().toLowerCase()).filter(Boolean));
// literal addresses a client may be handed for this server: what the site tells players to join (Roblox.Games
// GameServers:PublicAddress), loopback, and the local alias the hosts file points *.rophix.lol at
function publicAddress() {
	try {
		const j = JSON.parse(fs.readFileSync(path.join(ROOT, "Roblox", "src", "services", "Roblox.Games", "appsettings.json"), "utf8").replace(/^﻿/, ""));
		return ((j.GameServers || {}).PublicAddress || "").trim();
	} catch (e) { return ""; }
}
const SERVER_ADDRESSES = new Set((process.env.RELAY_SERVER_ADDRESSES || ["127.0.0.1", "localhost", "100.64.0.1", publicAddress()].filter(Boolean).join(","))
	.split(",").map(s => s.trim().toLowerCase()));
const TCP_PORTS = new Set([443]);
const TCP_TARGET = "127.0.0.1";   // Apache, the relay ingress (RemoteIPProxyProtocol On)
const TCP_TARGET_PORT = Number(process.env.RELAY_INGRESS_PORT || 8443);
const UDP_TARGET = "127.0.0.1";   // the game servers

const BUFFER = 128;                 // DATA packets a TCP stream may have in flight towards us
const MAX_STREAMS = 64;             // per WebSocket
const MAX_SOCKETS_PER_IP = 6;       // WebSockets per visitor
const UDP_IDLE_MS = 5 * 60 * 1000;
const TCP_CONNECT_MS = 10000;
const HELLO_MAX = 16384;            // bytes read looking for the TLS server name
const WS_HIGH_WATER = 8 * 1024 * 1024;
const RATE = Number(process.env.RELAY_RATE || 8 * 1024 * 1024);    // bytes a second per visitor (game traffic is far under it)
const BURST = Number(process.env.RELAY_BURST || 16 * 1024 * 1024);

// visitor -> token bucket, shared by their connections
const buckets = new Map();
function bucket(ip) {
	let b = buckets.get(ip);
	const now = Date.now();
	if (!b) { b = { tokens: BURST, at: now, users: 0 }; buckets.set(ip, b); }
	b.tokens = Math.min(BURST, b.tokens + (now - b.at) / 1000 * RATE);
	b.at = now;
	return b;
}

function udpRange() {
	try {
		const j = JSON.parse(fs.readFileSync(path.join(ROOT, "arbiter", "appsettings.json"), "utf8"));
		const g = j.GameServers || {};
		const base = Number(g.UdpBasePort) || 53640, max = Number(g.Max) || 20;
		return [base, base + max];
	} catch (e) { return [53640, 53660]; }
}
const [UDP_MIN, UDP_MAX] = (process.env.RELAY_UDP_RANGE || "").split("-").map(Number).filter(n => n > 0).length === 2
	? process.env.RELAY_UDP_RANGE.split("-").map(Number) : udpRange();

const log = (...a) => console.log(new Date().toISOString(), ...a);

function rophixName(host) {
	host = String(host || "").toLowerCase().replace(/\.$/, "");
	if (BLOCKED_NAMES.has(host)) return false;
	return host === DOMAIN || (host.endsWith("." + DOMAIN) && /^[a-z0-9.-]+$/.test(host));
}
const serverAddress = host => SERVER_ADDRESSES.has(String(host || "").toLowerCase());

// the server name of a TLS ClientHello: a string, "" when there is none, null when more bytes are needed, false when it is not TLS
function sniOf(b) {
	if (b.length < 5) return null;
	if (b[0] !== 0x16) return false;                                  // handshake record
	const recLen = b.readUInt16BE(3);
	if (b.length < 5 + recLen) return b.length >= HELLO_MAX ? false : null;
	let p = 5;
	if (b[p] !== 0x01) return false;                                  // ClientHello
	p += 4 + 2 + 32;                                                  // handshake header, version, random
	if (p >= b.length) return false;
	p += 1 + b[p];                                                    // session id
	if (p + 2 > b.length) return false;
	p += 2 + b.readUInt16BE(p);                                       // cipher suites
	if (p >= b.length) return false;
	p += 1 + b[p];                                                    // compression methods
	if (p + 2 > b.length) return "";
	const end = Math.min(b.length, p + 2 + b.readUInt16BE(p));
	p += 2;
	while (p + 4 <= end) {
		const type = b.readUInt16BE(p), len = b.readUInt16BE(p + 2);
		p += 4;
		if (type === 0 && p + 5 <= end) {                               // server_name: list length, name type, name length, name
			const nameLen = b.readUInt16BE(p + 3);
			if (b[p + 2] === 0 && p + 5 + nameLen <= end) return b.toString("ascii", p + 5, p + 5 + nameLen);
			return false;
		}
		p += len;
	}
	return "";
}

const T_CONNECT = 1, T_DATA = 2, T_CONTINUE = 3, T_CLOSE = 4;
const TCP = 1, UDP = 2;
const R_VOLUNTARY = 0x02, R_NETWORK = 0x03, R_INVALID = 0x41, R_UNREACHABLE = 0x42, R_TIMEOUT = 0x43, R_REFUSED = 0x44, R_BLOCKED = 0x48, R_THROTTLED = 0x49;

function frame(type, id, payload) {
	const out = Buffer.allocUnsafe(5 + payload.length);
	out[0] = type;
	out.writeUInt32LE(id, 1);
	payload.copy(out, 5);
	return out;
}
const u32 = n => { const b = Buffer.allocUnsafe(4); b.writeUInt32LE(n, 0); return b; };

const perIp = new Map();
let streamsOpen = 0;

// "PROXY TCP4 <visitor> 127.0.0.1 <port> 443": who Apache should take the connection to be from
function proxyLine(ip) {
	const v = net.isIP(ip);
	if (!v) return null;
	return Buffer.from(`PROXY TCP${v} ${ip} ${v === 4 ? "127.0.0.1" : "::1"} ${1024 + Math.floor(Math.random() * 60000)} 443\r\n`, "ascii");
}

function handle(ws, ip) {
	const streams = new Map();
	const send = (type, id, payload) => { if (ws.readyState === 1) ws.send(frame(type, id, payload)); };
	const close = (id, reason, tell = true) => {
		const s = streams.get(id);
		if (!s) return;
		streams.delete(id);
		streamsOpen--;
		s.closed = true;
		try { s.sock && (s.type === TCP ? s.sock.destroy() : s.sock.close()); } catch (e) { /* gone */ }
		if (s.idle) clearTimeout(s.idle);
		if (tell) send(T_CLOSE, id, Buffer.of(reason));
	};

	// server -> browser has no Wisp flow control: hold the sockets while the WebSocket is backed up
	// and over the visitor's rate: hold their sockets (and their websocket) until the bucket refills
	const paused = new Set();
	let inPaused = false;
	const drain = setInterval(() => {
		const b = bucket(ip);
		if (inPaused && b.tokens > 0) { inPaused = false; try { ws._socket.resume(); } catch (e) { /* gone */ } }
		if (ws.bufferedAmount > WS_HIGH_WATER / 2 || b.tokens <= 0) return;
		for (const s of paused) if (!s.closed && s.type === TCP) s.sock.resume();
		paused.clear();
	}, 50);
	const spend = n => { const b = bucket(ip); b.tokens -= n; return b.tokens > 0; };
	const toBrowser = (s, data) => {
		send(T_DATA, s.id, data);
		const within = spend(data.length);
		if (s.type === TCP && (ws.bufferedAmount > WS_HIGH_WATER || !within)) { s.sock.pause(); paused.add(s); }
	};

	function openTcp(s) {
		const head = proxyLine(ip);
		if (!head) return close(s.id, R_BLOCKED);
		const sock = net.connect({ host: TCP_TARGET, port: TCP_TARGET_PORT });
		s.sock = sock;
		sock.setNoDelay(true);
		const timer = setTimeout(() => close(s.id, R_TIMEOUT), TCP_CONNECT_MS);
		sock.on("connect", () => {
			clearTimeout(timer);
			sock.write(head);
			for (const b of s.early) sock.write(b);
			s.early = null;
		});
		sock.on("data", d => toBrowser(s, d));
		sock.on("error", e => close(s.id, e.code === "ECONNREFUSED" ? R_REFUSED : R_NETWORK));
		sock.on("close", () => close(s.id, R_VOLUNTARY));
	}

	function connect(id, p) {
		if (p.length < 3) return send(T_CLOSE, id, Buffer.of(R_INVALID));
		const type = p[0], port = p.readUInt16LE(1), host = p.toString("utf8", 3).trim().toLowerCase();
		if (streams.has(id)) return;
		if (streams.size >= MAX_STREAMS) return send(T_CLOSE, id, Buffer.of(R_THROTTLED));
		let ok = false;
		if (type === TCP) ok = TCP_PORTS.has(port) && rophixName(host);
		else if (type === UDP) ok = port >= UDP_MIN && port < UDP_MAX && (rophixName(host) || serverAddress(host));
		if (!ok) {
			log("blocked", ip, type === TCP ? "tcp" : type === UDP ? "udp" : "type " + type, host + ":" + port);
			return send(T_CLOSE, id, Buffer.of(R_BLOCKED));
		}
		const s = { id, type, host, port, sock: null, closed: false, got: 0, early: [], hello: type === TCP ? Buffer.alloc(0) : null };
		streams.set(id, s);
		streamsOpen++;
		if (type === UDP) {
			const sock = dgram.createSocket("udp4");
			s.sock = sock;
			const bump = () => { if (s.idle) clearTimeout(s.idle); s.idle = setTimeout(() => close(id, R_TIMEOUT), UDP_IDLE_MS); };
			sock.on("message", m => { bump(); toBrowser(s, m); });
			sock.on("error", () => close(id, R_UNREACHABLE));
			sock.connect(port, UDP_TARGET, () => { s.connected = true; for (const b of s.early) sock.send(b); s.early = null; });
			bump();
		}
	}

	function data(id, p) {
		const s = streams.get(id);
		if (!s || s.closed) return;
		if (s.type === UDP) {
			if (s.idle) { clearTimeout(s.idle); s.idle = setTimeout(() => close(id, R_TIMEOUT), UDP_IDLE_MS); }
			if (s.connected) s.sock.send(p); else if (s.early.length < 64) s.early.push(Buffer.from(p));
			return;
		}
		if (s.hello) {   // hold the bytes until the ClientHello says which site it is for
			s.hello = Buffer.concat([s.hello, p]);
			const name = sniOf(s.hello);
			if (name === null) { credit(s); return; }
			if (!name || !rophixName(name)) {
				log("blocked", ip, "tls name", JSON.stringify(name || ""), "on", s.host);
				return close(id, R_BLOCKED);
			}
			s.early.push(s.hello);
			s.hello = null;
			openTcp(s);
			credit(s);
			return;
		}
		if (s.early) s.early.push(Buffer.from(p));
		else s.sock.write(p);
		credit(s);
	}

	// give the browser more room once half of its buffer has been used
	function credit(s) {
		if (++s.got < BUFFER / 2) return;
		s.got = 0;
		const go = () => { if (!s.closed) send(T_CONTINUE, s.id, u32(BUFFER)); };
		if (s.sock && !s.early && s.sock.writableNeedDrain) s.sock.once("drain", go); else go();
	}

	send(T_CONTINUE, 0, u32(BUFFER));   // hello: the per-stream buffer

	ws.on("message", (msg, isBinary) => {
		if (!spend(msg.length) && !inPaused) { inPaused = true; try { ws._socket.pause(); } catch (e) { /* gone */ } }
		if (!isBinary || msg.length < 5) return;
		const type = msg[0], id = msg.readUInt32LE(1), p = msg.subarray(5);
		if (type === T_CONNECT) connect(id, p);
		else if (type === T_DATA) data(id, p);
		else if (type === T_CLOSE) close(id, 0, false);
	});
	ws.on("close", () => {
		clearInterval(drain);
		for (const id of [...streams.keys()]) close(id, 0, false);
	});
	ws.on("error", () => {});
}

// GET play.rophix.lol/__session: the visitor's own .ROBLOSECURITY (HttpOnly on .rophix.lol, so the page can't read it) and who it
// belongs to, for the web client, which makes its own requests to the site. Only for the play page itself: Apache sends this path
// here from play.rophix.lol only, and the browser must say it is a same-origin request (no other site can make one, and no CORS
// header is ever sent, so no other page can read the answer).
const GATEWAY = { host: "127.0.0.1", port: Number(process.env.RELAY_GATEWAY_PORT) || 5000 }; // an instance (staging) has its own
const PLAY_HOST = process.env.RELAY_PLAY_HOST || "play." + DOMAIN;
function session(req, res, ip) {
	const json = (status, body) => {
		res.writeHead(status, { "Content-Type": "application/json", "Cache-Control": "no-store", "X-Content-Type-Options": "nosniff" });
		res.end(JSON.stringify(body));
	};
	if (req.method !== "GET") return json(405, { error: "GET only" });
	const fwdHost = String(req.headers["x-forwarded-host"] || "").split(",").pop().trim().toLowerCase();
	if (fwdHost !== PLAY_HOST || req.headers["sec-fetch-site"] !== "same-origin") return json(403, { error: "not from the play page" });
	const m = /(?:^|;\s*)\.ROBLOSECURITY=([^;]+)/.exec(req.headers.cookie || "");
	if (!m) return json(401, { error: "not logged in" });
	const cookie = m[1];
	const ask = http.request({ ...GATEWAY, method: "GET", path: "/v1/users/authenticated", timeout: 8000,
		headers: { Host: "users." + DOMAIN, Cookie: ".ROBLOSECURITY=" + cookie, "X-Forwarded-For": ip, "X-Forwarded-Proto": "https", Accept: "application/json" } }, r => {
		let body = "";
		r.setEncoding("utf8");
		r.on("data", d => { if (body.length < 65536) body += d; });
		r.on("end", () => {
			let u = null;
			try { u = r.statusCode === 200 ? JSON.parse(body) : null; } catch (e) { /* not json */ }
			if (!u || !(Number(u.id) > 0)) return json(401, { error: "not logged in" });
			json(200, { cookie, user: { id: Number(u.id), name: String(u.name || ""), displayName: String(u.displayName || u.name || "") } });
		});
	});
	ask.on("timeout", () => ask.destroy(new Error("timeout")));
	ask.on("error", () => json(502, { error: "the site did not answer" }));
	ask.end();
}

const server = http.createServer((req, res) => {
	const ip = String(req.headers["x-forwarded-for"] || req.socket.remoteAddress || "").split(",").pop().trim();
	if (req.url.split("?")[0] === "/__session") return session(req, res, ip);
	res.writeHead(400, { "Content-Type": "text/plain" });
	res.end("rophix relay: websocket upgrade required\n");
});
const wss = new WebSocketServer({ noServer: true, maxPayload: 1 << 20, perMessageDeflate: false });

server.on("upgrade", (req, socket, head) => {
	// apache appends the visitor last
	let ip = String(req.headers["x-forwarded-for"] || req.socket.remoteAddress || "").split(",").pop().trim();
	if (ip.startsWith("::ffff:")) ip = ip.slice(7);
	if (!net.isIP(ip)) { socket.end("HTTP/1.1 400 Bad Request\r\n\r\n"); return; }
	const origin = req.headers.origin || "";
	if (ORIGINS.length && !ORIGINS.includes(origin)) {
		log("refused origin", JSON.stringify(origin), "from", ip);
		socket.end("HTTP/1.1 403 Forbidden\r\n\r\n");
		return;
	}
	if ((perIp.get(ip) || 0) >= MAX_SOCKETS_PER_IP) {
		socket.end("HTTP/1.1 429 Too Many Requests\r\n\r\n");
		return;
	}
	wss.handleUpgrade(req, socket, head, ws => {
		perIp.set(ip, (perIp.get(ip) || 0) + 1);
		bucket(ip).users++;
		ws.on("close", () => {
			const n = (perIp.get(ip) || 1) - 1; if (n > 0) perIp.set(ip, n); else perIp.delete(ip);
			const b = buckets.get(ip); if (b && --b.users <= 0) buckets.delete(ip);
		});
		handle(ws, ip);
	});
});

server.listen(LISTEN_PORT, LISTEN_HOST, () => log(`rophix relay on ${LISTEN_HOST}:${LISTEN_PORT}: tcp *.${DOMAIN}:443 via 127.0.0.1:${TCP_TARGET_PORT} (not ${[...BLOCKED_NAMES].join(", ")}), udp ${UDP_MIN}-${UDP_MAX - 1}, origins ${ORIGINS.join(", ")}`));
setInterval(() => { if (perIp.size) log(`${perIp.size} visitors, ${streamsOpen} streams`); }, 60000).unref();
