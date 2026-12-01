// Load benchmark for the web client (play.rophix.lol): headless Chromium (the Playwright build in ms-playwright), driven over
// CDP with Node's own WebSocket. Fakes /__session, opens a place, and reports how long until the engine logs
// "starting place", the peak memory of all the browser's processes and, with --stats, the engine's own memory line
// (peak heap top = what has to fit in the fixed wasm memory). Runs a cold start (empty profile) and a warm one (same profile:
// Cache Storage + compiled code cache).
//   node deploy/play/bench.js [placeId] [--url https://play.rophix.lol] [--runs cold,warm] [--timeout 240]
//        [--engine gtest/rophix2021]   serve roblox.js/.wasm from that folder of htdocs/play instead of g/rophix2021 (a test build)
//        [--stats 5]                   the engine prints "md: mem ..." every 5 s (statsSeconds)
//        [--stack-probe]               with --stats: thread stack depths too (maps the stacks, so not for memory figures)
//        [--page deploy/play/site/play.js]  that page script instead of the live one
//        [--fake-pad]                  a fake controller; the [pad] lines show what reached the engine
//        [--cpu 4]                     CPU 4x slower (CDP throttling: a weak console or phone)
//        [--play 20]                   seconds to keep the place running after it starts (memory in game)
//        [--log-file run.log]          write every console line with its time (run.log -> run-cold.log, run-warm.log)
// The box has no hairpin NAT: *.rophix.lol is mapped to 127.0.0.1.
const { spawn, execFileSync } = require("child_process");
const fs = require("fs");
const os = require("os");
const path = require("path");

const args = process.argv.slice(2);
const opt = (name, def) => { const i = args.indexOf("--" + name); return i >= 0 ? args[i + 1] : def; };
const FLAGS = new Set(["--stack-probe", "--fake-pad", "--profile"]);   // options without a value
const valueIdx = new Set(args.map((a, i) => (a.startsWith("--") && !FLAGS.has(a) ? i + 1 : -1)));
const placeId = args.find((a, i) => /^\d+$/.test(a) && !valueIdx.has(i)) || "6200000041";
const base = opt("url", "https://play.rophix.lol").replace(/\/$/, "");
const runs = opt("runs", "cold,warm").split(",");
const timeoutMs = Number(opt("timeout", "240")) * 1000;
const engine = opt("engine", "");
const pageFile = opt("page", "");
const coverMap = opt("cover", "");   // map from wasm_cover.py: read the coverage bitmap at the end, report how much of the code ran (and save the list)
const jsFlags = opt("js-flags", "");
const cpuProfile = args.includes("--profile");   // CPU profile of the page's main thread from navigation to "starting place": where the load time goes   // V8 flags for the browser (an experiment: what a different compile strategy would change)   // serve this local play.js instead of the live one (test a page change before it goes live)
const stats = Number(opt("stats", "0"));
const stackProbe = args.includes("--stack-probe");
const fakePad = args.includes("--fake-pad");   // a fake standard gamepad (left stick forward, A pressed now and then) and a log line per call into the engine's gamepad API   // with --stats: the engine also prints how deep each thread's stack went (not for memory runs)
const cpu = Number(opt("cpu", "1"));
const playSecs = Number(opt("play", "8"));
const logFile = opt("log-file", "");   // every console line of the run, with seconds since navigation (cold run: the load timeline)
const account = opt("account", "");   // config/bench-account.json: sign in with that real account (joins a server) instead of the fake session
const CHROME = path.join(os.homedir(), "AppData/Local/ms-playwright/chromium-1140/chrome-win/chrome.exe");
const profile = fs.mkdtempSync(path.join(os.tmpdir(), "rophix-bench-"));
const sleep = ms => new Promise(r => setTimeout(r, ms));

// our chrome.exe processes (the ones with our profile dir): committed (private) and resident (working set) MB, and the machine's
// available MB (the run stops below MIN_AVAILABLE so the live services never get pushed into paging)
const MIN_AVAILABLE = Number(opt("min-available", "400"));
function sample() {
	try {
		// first line: totals; then one line per process type (renderer, gpu-process, utility, browser): resident MB
		const out = execFileSync("powershell", ["-NoProfile", "-Command",
			"$c = Get-CimInstance Win32_Process -Filter \"Name='chrome.exe'\" | Where-Object { $_.CommandLine -like '*" + path.basename(profile) + "*' }; " +
			"$p = $c | ForEach-Object { Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue }; " +
			"'{0} {1} {2}' -f ($p | Measure-Object PrivateMemorySize64 -Sum).Sum, ($p | Measure-Object WorkingSet64 -Sum).Sum, (Get-Counter '\\Memory\\Available MBytes').CounterSamples[0].CookedValue; " +
			"$c | ForEach-Object { $t = if ($_.CommandLine -match '--type=([a-z-]+)') { $Matches[1] } else { 'browser' }; $g = Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue; if ($g) { '{0} {1}' -f $t, $g.WorkingSet64 } }"],
			{ encoding: "utf8", timeout: 15000 });
		const lines = out.trim().split(/\r?\n/);
		const [priv, ws, avail] = lines[0].trim().split(/\s+/).map(Number);
		const byType = {};
		for (const l of lines.slice(1)) { const [t, b] = l.trim().split(/\s+/); byType[t] = (byType[t] || 0) + Math.round(Number(b) / 1048576); }
		// resident from the same per-process readings as byType (the first line's sum is taken at a different moment)
		const resident = Object.values(byType).reduce((x, y) => x + y, 0) || Math.round((ws || 0) / 1048576);
		return { commit: Math.round((priv || 0) / 1048576), resident, avail: Math.round(avail || 99999), byType };
	} catch (e) { return { commit: 0, resident: 0, avail: 99999, byType: {} }; }
}
// in the page: the engine's linear memory, scanned in 64 KiB pages: highest page with any non-zero byte, and how many pages were touched
// (an unexported runtime symbol is a getter that aborts the engine: only read wasmMemory when it is a plain value)
const SCAN = "(() => { const M = window.Module; if (!M) return null; const d = Object.getOwnPropertyDescriptor(M, 'wasmMemory');" +
	" const buf = d && 'value' in d && d.value ? d.value.buffer : M.HEAPU8 && M.HEAPU8.buffer; if (!buf) return null;" +
	" const w = new Uint32Array(buf); const P = 16384; const pages = Math.floor(w.length / P); let top = -1, touched = 0;" +
	" for (let p = 0; p < pages; p++) { const s = p * P; for (let i = s; i < s + P; i++) if (w[i] !== 0) { touched++; top = p; break; } }" +
	" return { totalMB: buf.byteLength >> 20, topMB: ((top + 1) * 65536) >> 20, touchedMB: (touched * 65536) >> 20 }; })()";

async function run(label) {
	const port = 9300 + Math.floor(Math.random() * 500);
	const chrome = spawn(CHROME, [
		"--headless=new", "--remote-debugging-port=" + port, "--user-data-dir=" + profile,
		"--host-resolver-rules=MAP *.rophix.lol 127.0.0.1", "--use-angle=swiftshader", "--enable-unsafe-swiftshader",
		"--no-first-run", "--no-default-browser-check", "--autoplay-policy=no-user-gesture-required",
		...(jsFlags ? ["--js-flags=" + jsFlags] : []), "about:blank"
	], { stdio: "ignore" });
	try {
		let ws;
		for (let i = 0; i < 50 && !ws; i++) {
			try {
				const list = await (await fetch("http://127.0.0.1:" + port + "/json")).json();
				const page = list.find(t => t.type === "page");
				if (page) ws = new WebSocket(page.webSocketDebuggerUrl);
			} catch (e) { await sleep(200); }
		}
		await new Promise((ok, bad) => { ws.onopen = ok; ws.onerror = bad; });
		let id = 0;
		const pending = new Map();
		const send = (method, params = {}, sessionId) => new Promise(ok => { const n = ++id; pending.set(n, ok); ws.send(JSON.stringify(sessionId ? { id: n, method, params, sessionId } : { id: n, method, params })); });
		let started = null, failed = null, peak = 0, memLine = "", peakTop = 0, workers = 0;
		const reqs = new Map();
		const t0 = Date.now();
		const logs = [];
		ws.onmessage = ev => {
			const m = JSON.parse(ev.data);
			if (m.id && pending.has(m.id)) { pending.get(m.id)(m.result); pending.delete(m.id); return; }
			if (m.method === "Fetch.requestPaused") {
				const u = m.params.request.url;
				if (/\/__session/.test(u)) {
					const body = Buffer.from(JSON.stringify({ cookie: "bench", user: { id: 1, name: "bench", displayName: "bench" } })).toString("base64");
					send("Fetch.fulfillRequest", { requestId: m.params.requestId, responseCode: 200, responseHeaders: [{ name: "Content-Type", value: "application/json" }], body });
				} else if (pageFile && /\/play\.js(\?|$)/.test(u)) {
					send("Fetch.fulfillRequest", { requestId: m.params.requestId, responseCode: 200, responseHeaders: [{ name: "Content-Type", value: "text/javascript" }, { name: "Cross-Origin-Resource-Policy", value: "same-origin" }], body: fs.readFileSync(pageFile).toString("base64") });
				} else if (engine && /\/g\/rophix2021\/roblox\.(js|wasm)/.test(u)) {
					send("Fetch.continueRequest", { requestId: m.params.requestId, url: u.replace("/g/rophix2021/", "/" + engine.replace(/^\/|\/$/g, "") + "/") });
				} else send("Fetch.continueRequest", { requestId: m.params.requestId });
			}
			if (m.method === "Runtime.consoleAPICalled" || m.method === "Log.entryAdded") {
				const text = String(m.method === "Log.entryAdded" ? m.params.entry.text : m.params.args.map(a => a.value !== undefined ? a.value : a.description || "").join(" "));
				logs.push(((Date.now() - t0) / 1000).toFixed(1) + "s " + text.slice(0, 400));
				if (!started && /starting place/i.test(text)) started = Date.now() - t0;
				const mm = /md: mem .*heap top (\d+) MiB \(peak (\d+)\)/.exec(text);
				if (mm) { memLine = text.replace(/^.*md: mem /, ""); peakTop = Math.max(peakTop, Number(mm[2])); }
				if (/md: fatal|Aborted\(/.test(text)) failed = failed || text.slice(0, 200);
			}
			// load timeline: the engine files arriving, and each worker thread starting
			if (m.method === "Network.responseReceived" && /\/(roblox\.(js|wasm)|guest_image\.bin|main\.obb)/.test(m.params.response.url)) reqs.set(m.params.requestId, m.params.response.url.replace(/^.*\//, ""));
			if (m.method === "Network.loadingFinished" && reqs.has(m.params.requestId)) logs.push(((Date.now() - t0) / 1000).toFixed(1) + "s [bench] downloaded " + reqs.get(m.params.requestId) + " (" + Math.round(m.params.encodedDataLength / 1048576) + " MB on the wire)");
			if (m.method === "Target.attachedToTarget" && m.params.targetInfo.type === "worker") { workers++; logs.push(((Date.now() - t0) / 1000).toFixed(1) + "s [bench] worker " + workers + " started"); }
			if (m.method === "Runtime.exceptionThrown") failed = failed || (m.params.exceptionDetails.text + " " + ((m.params.exceptionDetails.exception || {}).description || "")).slice(0, 300);
		};
		const patterns = account ? [] : [{ urlPattern: "*/__session*" }];
		if (engine) patterns.push({ urlPattern: "*/g/rophix2021/roblox.*" });
		if (pageFile) patterns.push({ urlPattern: "*/play.js*" });
		if (patterns.length) await send("Fetch.enable", { patterns });
		await send("Runtime.enable");
		if (account) {
			const a = JSON.parse(fs.readFileSync(account, "utf8"));
			await send("Network.setCookie", { name: ".ROBLOSECURITY", value: a.cookie, domain: ".rophix.lol", path: "/", secure: true, httpOnly: true, sameSite: "Lax" });
		}
		await send("Log.enable");
		await send("Network.enable");
		await send("Target.setAutoAttach", { autoAttach: true, waitForDebuggerOnStart: false, flatten: true });
		if (cpu > 1) await send("Emulation.setCPUThrottlingRate", { rate: cpu });
		if (stats > 0) {
			// statsSeconds for the engine: play.js builds its config inside a closure, so catch the Module object it assigns
			await send("Page.addScriptToEvaluateOnNewDocument", { source:
				"(() => { let M; Object.defineProperty(window, 'Module', { configurable: true, get() { return M; }, set(v) { if (v && v.mdConfig) v.mdConfig.statsSeconds = " + stats + "; v.mdConfig.stackProbe = " + (stackProbe ? 1 : 0) + "; M = v; } }); })();" });
		}
		if (fakePad) {
			await send("Page.addScriptToEvaluateOnNewDocument", { source: "(() => {" +
				" const t0 = performance.now(); const btn = (p) => ({ pressed: p, touched: p, value: p ? 1 : 0 });" +
				" navigator.getGamepads = () => { const t = (performance.now() - t0) / 1000; const a = Math.floor(t) % 3 === 0;" +
				"  return [{ id: 'bench pad (STANDARD GAMEPAD)', index: 0, connected: true, mapping: 'standard', timestamp: performance.now()," +
				"   axes: [0, -1, 0.5, 0], buttons: Array.from({ length: 17 }, (_, i) => btn(i === 0 && a)) }]; };" +
				" const wrap = () => { const M = window.Module; if (!M || !M._md_gamepad_axis || M.__padWrapped) return; M.__padWrapped = true;" +
				"  for (const n of ['_md_gamepad_connect', '_md_gamepad_axis', '_md_gamepad_button']) { const f = M[n]; let k = 0; M[n] = (...a) => { if (k++ < 6) console.log('[pad] ' + n + '(' + a.map((x) => typeof x === 'number' ? +x.toFixed(2) : x).join(', ') + ')'); return f(...a); }; } };" +
				" setInterval(wrap, 200); })();" });
		}
		if (cpuProfile) { await send("Profiler.enable"); await send("Profiler.setSamplingInterval", { interval: 1000 }); await send("Profiler.start"); }
		await send("Page.navigate", { url: base + "/" + placeId + "?log=1" });
		let peakResident = 0, lowMemory = false, peakTypes = {}, typeMax = {};
		const watch = () => {
			const s = sample();
			peak = Math.max(peak, s.commit); if (s.resident > peakResident) { peakResident = s.resident; peakTypes = s.byType; }
			for (const [t, mb] of Object.entries(s.byType)) typeMax[t] = Math.max(typeMax[t] || 0, mb);
			if (s.avail < MIN_AVAILABLE) { lowMemory = true; failed = failed || "stopped: the machine had only " + s.avail + " MB available"; }
		};
		while (!started && !failed && Date.now() - t0 < timeoutMs) { watch(); await sleep(1000); }
		if (cpuProfile) {
			const r = await send("Profiler.stop");
			const nodes = new Map(r.profile.nodes.map((n) => [n.id, n]));
			const self = new Map();
			const dt = r.profile.timeDeltas || [];
			r.profile.samples.forEach((id, i) => { const n = nodes.get(id); const k = (n.callFrame.functionName || "(anonymous)") + " " + n.callFrame.url.replace(/^.*\//, "") + ":" + n.callFrame.lineNumber; self.set(k, (self.get(k) || 0) + (dt[i] || 0)); });
			const total = [...self.values()].reduce((a, b) => a + b, 0);
			console.log("  main thread profile (%s s sampled), top self time:", (total / 1e6).toFixed(1));
			for (const [k, us] of [...self.entries()].sort((a, b) => b[1] - a[1]).slice(0, 14)) console.log("   %s s  %s", (us / 1e6).toFixed(1).padStart(6), k.slice(0, 110));
		}
		for (let i = 0; i < playSecs && started && !failed; i++) { watch(); await sleep(1000); }
		let scan = null;
		if (!lowMemory) {
			const r = await send("Runtime.evaluate", { expression: SCAN, returnByValue: true });
			scan = r && r.result ? r.result.value : null;
		}
		if (coverMap && !lowMemory) {
			const map = JSON.parse(fs.readFileSync(coverMap, "utf8"));
			const n = map.functions.length;
			const r = await send("Runtime.evaluate", { returnByValue: true, expression:
				"(() => { const M = window.Module; const d = Object.getOwnPropertyDescriptor(M, 'wasmMemory'); const buf = d && 'value' in d && d.value ? d.value.buffer : M.HEAPU8.buffer;" +
				" const b = new Uint8Array(buf, " + map.base + ", " + n + "); let s = ''; for (let i = 0; i < b.length; i++) s += b[i] ? '1' : '0'; return s; })()" });
			const bits = r && r.result ? r.result.value || "" : "";
			let ran = 0, ranBytes = 0, total = 0;
			const hot = [];
			map.functions.forEach((f, i) => { total += f.size; if (bits[i] === "1") { ran++; ranBytes += f.size; hot.push(f.name); } });
			console.log("  coverage: %d of %d functions ran (%s%%), %s of %s MB of code (%s%%)", ran, n, (100 * ran / n).toFixed(1),
				(ranBytes / 1048576).toFixed(1), (total / 1048576).toFixed(1), (100 * ranBytes / total).toFixed(1));
			fs.writeFileSync(coverMap.replace(/\.json$/, "") + "-" + label + ".hot.txt", hot.join("\n") + "\n");
		}
		console.log("%s: %s; browser committed peak %d MB, resident peak %d MB%s%s", label,
			started ? "started place in " + (started / 1000).toFixed(1) + "s" : "DID NOT START (" + (failed || "timeout") + ")",
			peak, peakResident,
			scan ? "; wasm memory " + scan.totalMB + " MB, highest used " + scan.topMB + " MB, touched " + scan.touchedMB + " MB" : "",
			peakTop ? "; engine heap top peak " + peakTop + " MiB" : "");
		console.log("  resident at peak by process: " + Object.entries(peakTypes).map(([t, mb]) => t + " " + mb + " MB").join(", "));
		console.log("  each process type at its own peak: " + Object.entries(typeMax).map(([t, mb]) => t + " " + mb + " MB").join(", "));
		if (memLine) console.log("  last md: mem " + memLine);
		if (logFile) fs.writeFileSync(logFile.replace(/(\.\w+)?$/, "-" + label + "$1"), logs.join("\n") + "\n");
		if (!started || failed) console.log(logs.slice(-30).join("\n"));
		try { ws.close(); } catch (e) { /* closed */ }
		return { label, started, peak, peakResident, scan, peakTop, failed };
	} finally {
		chrome.kill();
		await sleep(1500);
	}
}

(async () => {
	if (!fs.existsSync(CHROME)) { console.error("no Chromium at " + CHROME); process.exit(1); }
	const results = [];
	for (const r of runs) results.push(await run(r));
	try { fs.rmSync(profile, { recursive: true, force: true }); } catch (e) { /* chrome still closing */ }
	process.exitCode = results.every(r => r.started && !r.failed) ? 0 : 1;
})();
