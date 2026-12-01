// play.rophix.lol/<placeId>: signs in from the rophix.lol login and runs the Rophix 2021 client (g/rophix2021, from deploy/play/sync.sh).
// ?log shows the engine's log on the page and in the console.
(async () => {
	const SITE = "https://www.rophix.lol/", API = "https://api.rophix.lol/", RELAY = "wss://relay.rophix.lol/";
	const DIR = "g/rophix2021/", CACHE = "rophix-play-v1";
	const overlay = document.getElementById("overlay");
	const canvas = document.getElementById("canvas");
	const textInput = document.getElementById("textinput");
	const logEl = document.getElementById("log");
	const params = new URLSearchParams(location.search);
	const placeId = location.pathname.replace(/^\/+|\/+$/g, "");
	const here = "/" + placeId;

	const status = (t) => { overlay.className = ""; overlay.style.display = "block"; overlay.textContent = t; };
	// a message with buttons instead of the loader; the page stops there
	const stop = (text, buttons = []) => {
		status(text);
		overlay.className = "idle";
		const row = document.createElement("div");
		for (const [label, go] of buttons) {
			const b = document.createElement("button");
			b.type = "button"; b.textContent = label; b.onclick = typeof go === "function" ? go : () => { location.href = go; };
			row.appendChild(b);
		}
		overlay.appendChild(row);
	};

	let secret = "", fatal = "";
	const log = (t) => {
		if (typeof t !== "string") t = String(t);
		if (secret && t.includes(secret)) t = t.split(secret).join("<session>");   // the engine logs the cookies it is given
		const m = /^md: fatal: (.*)$/.exec(t);
		if (m) fatal = m[1];
		else if (/^Pthread 0x[0-9a-f]+ sent an error!/.test(t) || /^Aborted\(/.test(t)) stop("The game stopped: " + (fatal || t.slice(0, 120)) + ".", [["Reload", here]]);
		// (append a text node: `textContent +=` rebuilds the whole log on every line, which took seconds of the main thread during a load)
		if (params.has("log")) { logEl.style.display = "block"; logEl.append(t + "\n"); logEl.scrollTop = logEl.scrollHeight; console.log(t); }
	};

	// --- which place, who is playing
	if (!/^\d{1,19}$/.test(placeId)) {
		if (!placeId) { location.replace(SITE + "games"); return; }
		return stop("That is not a place ID.", [["Browse games", SITE + "games"]]);
	}
	if (params.has("left")) return stop("You left the game.", [["Play again", here], ["Back to ROPHIX", SITE + "games/" + placeId + "/"]]);
	if (!self.crossOriginIsolated) return stop("This browser can't run the game here (no SharedArrayBuffer).");
	status("Signing in…");
	let session;
	try {
		const r = await fetch("/__session", { credentials: "same-origin", cache: "no-store" });
		if (r.status === 401) return stop("Log in on ROPHIX first, then come back.", [["Log in", SITE + "login?returnUrl=" + encodeURIComponent(location.origin + here)], ["Try again", here]]);
		if (!r.ok) return stop("Could not sign you in (" + r.status + ").", [["Try again", here]]);
		session = await r.json();
	} catch (e) { return stop("Could not reach ROPHIX. Check your connection.", [["Try again", here]]); }
	secret = session.cookie;
	history.replaceState(null, "", here + "?left=1");   // where the page comes back to after the game: don't join again on its own
	status("Loading…");

	// --- downloads. The big files are kept in Cache Storage (a phone's HTTP cache won't hold them); a HEAD request says whether the copy is current.
	const progress = new Map();
	const showProgress = () => {
		let got = 0, total = 0;
		for (const [g, t] of progress.values()) { got += g; total += t; }
		status(total ? `Downloading ${(got / 1048576).toFixed(0)} / ${(total / 1048576).toFixed(0)} MB` : "Downloading…");
	};
	const openCache = async () => { try { return await caches.open(CACHE); } catch (e) { return null; } };
	const validator = async (url) => {
		try { const h = await fetch(url, { method: "HEAD" }); if (h.ok) return ["etag", "last-modified", "content-length", "x-uncompressed-length"].map((k) => h.headers.get(k)).join("|"); } catch (e) { /* offline */ }
		return "";
	};
	const fetchBytes = async (url, label) => {
		const res = await fetch(url);
		if (!res.ok) throw new Error(`${label}: HTTP ${res.status}`);
		const total = Number(res.headers.get("x-uncompressed-length") || res.headers.get("content-length")) || 0;
		const reader = res.body.getReader();
		let out = new Uint8Array(total || 1 << 20), got = 0;
		progress.set(label, [0, total]);
		for (;;) {
			const { done, value } = await reader.read();
			if (done) break;
			if (got + value.length > out.length) { const bigger = new Uint8Array(Math.max(out.length * 2, got + value.length)); bigger.set(out.subarray(0, got)); out = bigger; }
			out.set(value, got); got += value.length;
			progress.set(label, [got, Math.max(total, got)]);
			showProgress();
		}
		return got === out.length ? out : out.subarray(0, got);
	};
	const fetchCached = async (url, label) => {
		const cache = await openCache();
		const v = cache ? await validator(url) : "";
		if (cache) {
			try {
				const hit = await cache.match(url);
				if (hit && (!v || hit.headers.get("x-validator") === v)) { const b = new Uint8Array(await hit.arrayBuffer()); progress.set(label, [b.length, b.length]); return b; }
			} catch (e) { /* unreadable: download it */ }
		}
		const bytes = await fetchBytes(url, label);
		if (cache && v) cache.put(url, new Response(bytes, { headers: { "x-validator": v } })).catch(() => cache.delete(url).catch(() => {}));
		return bytes;
	};
	// (a let: once the files are in the engine's file system the promise is dropped, or its ~100 MB result stays reachable for the whole game)
	let assets = Promise.all([fetchCached(DIR + "guest_image.bin", "image"), fetchCached(DIR + "main.obb", "content")]);
	assets.catch(() => {});
	// the engine module is streamed into the compiler, and copied into the cache on the way
	const wasmUrl = DIR + "roblox.wasm";
	const instantiate = async (imports, done) => {
		const cache = await openCache();
		const v = cache ? await validator(wasmUrl) : "";
		let result = null;
		if (cache && v) {
			try { const hit = await cache.match(wasmUrl); if (hit && hit.headers.get("x-validator") === v) result = await WebAssembly.instantiateStreaming(hit, imports); }
			catch (e) { cache.delete(wasmUrl).catch(() => {}); }
		}
		if (!result) {
			const net = await fetch(wasmUrl);
			if (!net.ok) throw new Error(`HTTP ${net.status}`);
			let response = net;
			const type = { "content-type": "application/wasm" };
			if (cache && v && net.body) {
				const [toEngine, toCache] = net.body.tee();
				response = new Response(toEngine, { headers: type });
				cache.put(wasmUrl, new Response(toCache, { headers: { ...type, "x-validator": v } })).catch(() => cache.delete(wasmUrl).catch(() => {}));
			}
			result = await WebAssembly.instantiateStreaming(response, imports);
		}
		done(result.instance, result.module);
	};

	// --- screen. The engine never sees a screen under 560 dp high (game GUIs break below 500): a short window gets a larger logical
	// screen the browser scales down. It draws at most a pixel budget (phones and software GPUs less), but never under 1 pixel per dp.
	const deviceDpr = window.devicePixelRatio || 1;
	const minScale = Math.max(0.3, Math.min(1, 1 / deviceDpr));
	const isPhone = matchMedia("(pointer: coarse)").matches || /Android|iPhone|iPad|Mobile/i.test(navigator.userAgent);
	const gpuName = (() => {
		try {
			const gl = document.createElement("canvas").getContext("webgl"), info = gl && gl.getExtension("WEBGL_debug_renderer_info");
			const name = info ? gl.getParameter(info.UNMASKED_RENDERER_WEBGL) : "";
			gl && gl.getExtension("WEBGL_lose_context") && gl.getExtension("WEBGL_lose_context").loseContext();
			return String(name || "");
		} catch (e) { return ""; }
	})();
	const strongPhone = (navigator.deviceMemory || 4) >= 6 && (navigator.hardwareConcurrency || 4) >= 8;
	const weakGpu = /Intel|SwiftShader|llvmpipe|software|Mali|Adreno|PowerVR/i.test(gpuName) && !/Arc/i.test(gpuName);
	const quality = isPhone || weakGpu || (navigator.hardwareConcurrency || 4) <= 4 ? 3 : 0;   // 3: no shadow maps; 0: the engine decides
	const pixelBudget = (/SwiftShader|llvmpipe|software/i.test(gpuName) ? 0.6 : isPhone ? (strongPhone ? 1.3 : 1.0) : /Intel|Mali|Adreno|PowerVR/i.test(gpuName) ? 1.8 : 3.0) * 1e6;
	let renderScale = 0, dpr = deviceDpr, logical = 1, cssW = 0, cssH = 0;
	const measure = () => {
		logical = Math.max(1, 560 / Math.max(window.innerHeight, 1));
		cssW = Math.floor(window.innerWidth * logical); cssH = Math.floor(window.innerHeight * logical);
		canvas.style.width = window.innerWidth + "px"; canvas.style.height = window.innerHeight + "px";
		if (!renderScale) renderScale = Math.min(1, Math.max(minScale, Math.sqrt(pixelBudget / (cssW * deviceDpr * cssH * deviceDpr))));
		dpr = Math.max(1, deviceDpr * renderScale);
		renderScale = dpr / deviceDpr;
		return { width: Math.floor(cssW * dpr), height: Math.floor(cssH * dpr) };
	};
	const first = measure();
	const eng = { w: cssW, h: cssH };   // the engine's screen in dp
	// a mouse that can hover means mouse + keyboard (the engine's desktop controls); otherwise touches and the on-screen sticks
	const desktopInput = matchMedia("(any-pointer: fine)").matches && matchMedia("(any-hover: hover)").matches;
	const config = {
		baseUrl: SITE, apiUrl: API, cookie: session.cookie,
		userId: session.user.id, userName: session.user.name, displayName: session.user.displayName,
		placeId, width: first.width, height: first.height, densityPercent: Math.round(dpr * 100), wispUrl: RELAY,
		quality, inputMouse: desktopInput ? 1 : 0, inputKeyboard: desktopInput ? 1 : 0, inputTouch: !desktopInput || navigator.maxTouchPoints > 0 ? 1 : 0,
		statsSeconds: 0, jniTrace: 0, glTrace: 0, netTrace: 0, es2: 0, census: 0, fflags: "", env: "", glFrameTrace: 0, glFrameFilter: 0, glFrameSpan: 1,
	};
	canvas.width = config.width; canvas.height = config.height;

	let runtimeReady = false;
	const started = () => runtimeReady && Module._md_game_started && Module._md_game_started();
	let resizePending = false;
	const applyResize = () => {
		resizePending = false;
		const { width, height } = measure();
		if (width === config.width && height === config.height) return;
		config.width = width; config.height = height; eng.w = cssW; eng.h = cssH;
		if (started()) { if (Module._md_resize_scaled) Module._md_resize_scaled(width, height, Math.round(dpr * 100)); else Module._md_resize(width, height); }
		else { canvas.width = width; canvas.height = height; }
	};
	const scheduleResize = () => { if (!resizePending) { resizePending = true; setTimeout(applyResize, 120); } };
	addEventListener("resize", scheduleResize);
	addEventListener("orientationchange", scheduleResize);
	if (window.visualViewport) visualViewport.addEventListener("resize", scheduleResize);

	window.Module = {
		canvas, mdConfig: config, mdHttpsOnly: false,
		print: log, printErr: log,
		locateFile: (p) => DIR + p,
		instantiateWasm: (imports, done) => { instantiate(imports, done).catch((e) => stop("Could not load the game: " + e.message, [["Try again", here]])); return {}; },
		preRun: [(mod) => {
			mod.addRunDependency("assets");
			assets.then(([image, obb]) => {
				assets = null;   // the file system owns the bytes now (canOwn); the engine deletes both files once it has read them
				mod.FS.writeFile("/guest_image.bin", image, { canOwn: true });
				mod.FS.writeFile("/main.obb", obb, { canOwn: true });
				status("Starting…");
				mod.removeRunDependency("assets");
			}, (e) => stop("Could not download the game: " + e.message, [["Try again", here]]));
		}],
		onRuntimeInitialized() {
			runtimeReady = true;
			setTimeout(() => { if (overlay.className !== "idle") overlay.style.display = "none"; }, 4000);
		},
	};

	// --- audio: the engine's OpenSL ES player drains into a worklet; the context starts on the first gesture
	let audio = null;
	Module.mdAudioStart = async (ring, ctl, frames, channels, rate) => {
		try {
			const ctx = new AudioContext({ sampleRate: rate, latencyHint: "interactive" });
			await ctx.audioWorklet.addModule("audio-worklet.js");
			const node = new AudioWorkletNode(ctx, "md-pcm", { numberOfInputs: 0, outputChannelCount: [2], processorOptions: { mem: Module.HEAPU8.buffer, ring, ctl, frames, channels } });
			node.connect(ctx.destination);
			audio = { ctx, ctl };
			if (ctx.state === "suspended") ctx.resume().catch(() => {});
		} catch (e) { log("audio failed: " + e); }
	};
	Module.mdAudioStop = () => { if (audio) audio.ctx.close(); audio = null; };
	Module.mdAudioConsumed = () => (audio ? Atomics.load(new Int32Array(Module.HEAPU8.buffer, audio.ctl, 4), 0) >>> 0 : -1);
	const wake = () => { if (audio && audio.ctx.state === "suspended") audio.ctx.resume().catch(() => {}); };
	for (const type of ["pointerdown", "keydown", "touchstart"]) addEventListener(type, wake, { passive: true });

	// --- text boxes: the engine asks for a keyboard, answered with the <input>. Enter submits (the engine releases the focus itself).
	let textBox = null;
	const typing = () => document.activeElement === textInput;
	const passText = (value, submitted) => {
		const p = Module.stringToNewUTF8(value), cursor = textInput.selectionStart ?? value.length;
		Module._md_sync_text(p, cursor);
		Module._md_pass_text(textBox, p, submitted ? 1 : 0, cursor);
		Module._free(p);
	};
	const hideText = () => { textBox = null; textInput.style.display = "none"; textInput.blur(); canvas.focus(); };
	const finishText = (submit) => {
		if (textBox === null) return;
		if (submit) passText(textInput.value, true); else Module._md_release_focus(textBox);
		hideText();
	};
	Module.mdShowKeyboard = (id, initial) => {
		textBox = id; textInput.value = initial; textInput.style.display = "block"; textInput.focus();
		textInput.setSelectionRange(initial.length, initial.length);
	};
	Module.mdHideKeyboard = () => { if (textBox !== null) hideText(); };
	textInput.addEventListener("input", () => { if (textBox !== null) passText(textInput.value, false); });
	textInput.addEventListener("keydown", (e) => {
		e.stopPropagation();
		if (e.key === "Enter") { e.preventDefault(); finishText(true); }
		else if (e.key === "Escape") { e.preventDefault(); finishText(false); }
	});

	// --- the game ended: back here (?left=1) through leave.html, which the server sends un-isolated so the browser drops this process and its memory
	addEventListener("unload", () => {});   // (keeps the page out of the back/forward cache, which would hold the engine)
	const leave = () => location.replace("leave.html?next=" + encodeURIComponent(location.pathname + location.search));
	Module.mdGameExited = (code, message) => {
		if (code === 0) { status("Leaving…"); setTimeout(leave, 150); return; }
		stop(`The game ended (${message || "error " + code}).`, [["OK", leave]]);
	};

	// --- touches (in dp, the engine's screen)
	const active = new Map();
	const freeId = () => { const used = new Set(active.values()); let i = 0; while (used.has(i)) i++; return i; };
	const focusCanvas = () => { if (textBox === null) canvas.focus(); };
	canvas.addEventListener("mousedown", (e) => { if (textBox !== null) e.preventDefault(); });   // a click in the chat bar keeps the text field
	const toEngine = (e) => {
		const r = canvas.getBoundingClientRect();
		return [Math.floor((e.clientX - r.left) / Math.max(r.width, 1) * eng.w), Math.floor((e.clientY - r.top) / Math.max(r.height, 1) * eng.h)];
	};
	const touch = (id, e, action) => { if (runtimeReady && Module._md_pass_input) { const [x, y] = toEngine(e); Module._md_pass_input(id, x, y, action, eng.w, eng.h); } };
	const isTouch = (e) => !desktopInput || e.pointerType === "touch";
	canvas.addEventListener("pointerdown", (e) => {
		if (!isTouch(e)) return;
		canvas.setPointerCapture(e.pointerId); focusCanvas();
		active.set(e.pointerId, freeId()); touch(active.get(e.pointerId), e, 0);
	});
	canvas.addEventListener("pointermove", (e) => { if (isTouch(e) && active.has(e.pointerId)) touch(active.get(e.pointerId), e, 1); });
	const touchEnd = (e) => { if (active.has(e.pointerId)) { touch(active.get(e.pointerId), e, 2); active.delete(e.pointerId); } };
	canvas.addEventListener("pointerup", touchEnd);
	canvas.addEventListener("pointercancel", touchEnd);
	canvas.addEventListener("contextmenu", (e) => e.preventDefault());

	// --- mouse and keyboard, as Android passes a hardware mouse and keyboard; the engine's own scripts do the desktop controls
	if (desktopInput) {
		const mouse = { x: 0, y: 0, lockedAt: null, rmb: false, shiftLocked: false };
		let shiftDownAt = 0;
		const buttonOf = { 0: 0, 2: 1, 1: 3 };
		const call = (name, ...a) => { if (started() && Module[name]) Module[name](...a); };
		const locked = () => document.pointerLockElement === canvas;
		// the cursor is locked while the right button is held, and by a tap of Shift (shift lock)
		const updateLock = () => {
			const want = mouse.rmb || mouse.shiftLocked;
			if (want && !locked()) {
				const plain = () => { try { const p = canvas.requestPointerLock(); if (p && p.catch) p.catch(() => {}); } catch (e) { /* refused */ } };
				try { const p = canvas.requestPointerLock({ unadjustedMovement: true }); if (p && p.catch) p.catch(plain); } catch (e) { plain(); }
			} else if (!want && locked()) document.exitPointerLock();
		};
		document.addEventListener("pointerlockerror", () => { mouse.shiftLocked = false; });
		document.addEventListener("pointerlockchange", () => { if (!locked()) { mouse.shiftLocked = false; mouse.lockedAt = null; } });
		const where = (e) => (locked() && mouse.lockedAt ? mouse.lockedAt : [e.clientX * logical, e.clientY * logical]);
		canvas.addEventListener("pointermove", (e) => {
			if (e.pointerType === "touch") return;
			for (const c of (e.getCoalescedEvents?.() || [e])) {
				const [x, y] = where(c);
				if (!locked()) { mouse.x = x; mouse.y = y; }
				call("_md_pass_mouse_move", x, y, (c.movementX || 0) * logical, (c.movementY || 0) * logical);
			}
		});
		canvas.addEventListener("pointerdown", (e) => {
			if (e.pointerType === "touch") return;
			focusCanvas();
			if (!locked()) canvas.setPointerCapture(e.pointerId);
			const [x, y] = where(e);
			call("_md_pass_mouse_move", x, y, 0, 0);
			call("_md_pass_mouse_button", x, y, 1, buttonOf[e.button] ?? e.button);
			shiftDownAt = 0;
			if (e.button === 2) { mouse.rmb = true; mouse.lockedAt = [x, y]; updateLock(); }
		});
		const release = (e) => {
			if (e.pointerType === "touch") return;
			const [x, y] = where(e);
			call("_md_pass_mouse_button", x, y, 0, buttonOf[e.button] ?? e.button);
			if (e.button === 2) { mouse.rmb = false; if (!mouse.shiftLocked) mouse.lockedAt = null; updateLock(); }
		};
		canvas.addEventListener("pointerup", release);
		canvas.addEventListener("pointercancel", release);
		let wheelCarry = 0;   // one notch per event; a trackpad's small deltas are summed
		canvas.addEventListener("wheel", (e) => {
			e.preventDefault();
			wheelCarry += -e.deltaY * (e.deltaMode === 1 ? 1 / 3 : e.deltaMode === 2 ? 1 : 1 / 100);
			const [x, y] = where(e);
			while (Math.abs(wheelCarry) >= 1) { const n = Math.sign(wheelCarry); wheelCarry -= n; call("_md_pass_mouse_wheel", x, y, n); }
		}, { passive: false });

		// DOM code -> [Android key code, Linux scan code]
		const K = {};
		"ABCDEFGHIJKLMNOPQRSTUVWXYZ".split("").forEach((c, i) => { K["Key" + c] = [29 + i, [30, 48, 46, 32, 18, 33, 34, 35, 23, 36, 37, 38, 50, 49, 24, 25, 16, 19, 31, 20, 22, 47, 17, 45, 21, 44][i]]; });
		for (let d = 0; d < 10; ++d) K["Digit" + d] = [7 + d, d === 0 ? 11 : 1 + d];
		for (let d = 0; d < 10; ++d) K["Numpad" + d] = [144 + d, [82, 79, 80, 81, 75, 76, 77, 71, 72, 73][d]];
		Object.assign(K, {
			Space: [62, 57], Enter: [66, 28], Escape: [111, 1], Tab: [61, 15], Backspace: [67, 14], Delete: [112, 111], Insert: [124, 110],
			Home: [122, 102], End: [123, 107], PageUp: [92, 104], PageDown: [93, 109],
			ArrowUp: [19, 103], ArrowDown: [20, 108], ArrowLeft: [21, 105], ArrowRight: [22, 106],
			ShiftLeft: [59, 42], ShiftRight: [60, 54], ControlLeft: [113, 29], ControlRight: [114, 97], AltLeft: [57, 56], AltRight: [58, 100],
			CapsLock: [115, 58], Backquote: [68, 41], Minus: [69, 12], Equal: [70, 13], BracketLeft: [71, 26], BracketRight: [72, 27],
			Backslash: [73, 43], Semicolon: [74, 39], Quote: [75, 40], Comma: [55, 51], Period: [56, 52], Slash: [76, 53],
			NumpadEnter: [160, 96], NumpadAdd: [157, 78], NumpadSubtract: [156, 74], NumpadMultiply: [155, 55], NumpadDivide: [154, 98], NumpadDecimal: [158, 83],
		});
		const heldKeys = new Map();
		const isModifier = (code) => /^(Shift|Control|Alt)(Left|Right)$/.test(code);
		addEventListener("keydown", (e) => {
			const k = K[e.code];
			if (!k || typing() || ((e.ctrlKey || e.metaKey) && !isModifier(e.code))) return;   // browser shortcuts stay the browser's
			e.preventDefault();
			if (!started()) return;
			if (e.code.startsWith("Shift") && !e.repeat) shiftDownAt = performance.now(); else if (!isModifier(e.code)) shiftDownAt = 0;
			heldKeys.set(e.code, k);
			Module._md_pass_key(1, k[1], k[0], e.repeat ? 1 : 0);
		});
		addEventListener("keyup", (e) => {
			const k = K[e.code];
			if (!k || !heldKeys.delete(e.code)) return;
			e.preventDefault();
			Module._md_pass_key(0, k[1], k[0], 0);
			if (e.code.startsWith("Shift") && shiftDownAt && performance.now() - shiftDownAt < 300) {
				mouse.shiftLocked = !mouse.shiftLocked;
				mouse.lockedAt = mouse.shiftLocked ? [mouse.x, mouse.y] : (mouse.rmb ? mouse.lockedAt : null);
				updateLock();
			}
			shiftDownAt = 0;
		});
		const releaseAll = () => {
			for (const [, k] of heldKeys) Module._md_pass_key(0, k[1], k[0], 0);
			heldKeys.clear();
			if (mouse.rmb) { mouse.rmb = false; call("_md_pass_mouse_button", mouse.x, mouse.y, 0, 1); }
			mouse.shiftLocked = false;
			if (locked()) document.exitPointerLock();
		};
		addEventListener("blur", () => { if (runtimeReady) releaseAll(); });
		document.addEventListener("visibilitychange", () => { if (document.hidden && runtimeReady) releaseAll(); });
		canvas.style.cursor = "none";   // the engine draws its own cursor
	}

	// --- game controllers (an Xbox's Edge, a pad on a computer or phone). The browser's "standard" layout is the Xbox controller's; the engine
	// takes Android's: sticks as one event per stick (AXIS_X left, AXIS_Z right; y up), buttons as Android key codes. A held stick is re-sent
	// as a heartbeat (a freshly connected pad may miss the first events), like a real device that keeps reporting it.
	{
		const PAD = 1, AXIS_LEFT = 0, AXIS_RIGHT = 11, DEAD = 0.15;
		// standard button index -> Android key: A B X Y, LB RB, LT RT, View (select) Menu (start), stick clicks, d-pad up down left right
		const KEYS = [96, 97, 99, 100, 102, 103, 104, 105, 109, 108, 106, 107, 19, 20, 21, 22];
		if ("gamepadInputEmulation" in navigator) try { navigator.gamepadInputEmulation = "gamepad"; } catch (e) { /* not settable */ }
		let connected = false, lastBeat = 0;
		const down = new Array(KEYS.length).fill(false);
		const stick = { left: [0, 0], right: [0, 0] };
		const dz = (v) => (Math.abs(v) < DEAD ? 0 : (v - Math.sign(v) * DEAD) / (1 - DEAD));
		const same = (a, b) => Math.abs(a[0] - b[0]) < 0.01 && Math.abs(a[1] - b[1]) < 0.01;
		const poll = (now) => {
			requestAnimationFrame(poll);
			if (!started() || !navigator.getGamepads) return;
			const pad = [...navigator.getGamepads()].find((p) => p && p.connected);
			if (!pad) {
				if (connected) {   // unplugged: let go of everything
					down.forEach((d, i) => { if (d) { down[i] = false; Module._md_gamepad_button(PAD, KEYS[i], 0); } });
					Module._md_gamepad_axis(PAD, AXIS_LEFT, 0, 0, 0); Module._md_gamepad_axis(PAD, AXIS_RIGHT, 0, 0, 0);
					stick.left = [0, 0]; stick.right = [0, 0]; connected = false;
				}
				return;
			}
			if (!connected) { Module._md_gamepad_connect(PAD); connected = true; lastBeat = 0; }
			for (let i = 0; i < KEYS.length && i < pad.buttons.length; i++) {
				const b = pad.buttons[i], pressed = b.pressed || b.value > 0.5;
				if (pressed !== down[i]) { down[i] = pressed; Module._md_gamepad_button(PAD, KEYS[i], pressed ? 1 : 0); }
			}
			const a = pad.axes;
			const left = [dz(a[0] || 0), -dz(a[1] || 0)], right = [dz(a[2] || 0), -dz(a[3] || 0)];
			const beat = now - lastBeat > 120;
			if (!same(left, stick.left) || (beat && (left[0] || left[1]))) Module._md_gamepad_axis(PAD, AXIS_LEFT, left[0], left[1], 0);
			if (!same(right, stick.right) || (beat && (right[0] || right[1]))) Module._md_gamepad_axis(PAD, AXIS_RIGHT, right[0], right[1], 0);
			if (beat) lastBeat = now;
			stick.left = left; stick.right = right;
		};
		requestAnimationFrame(poll);
	}

	const script = document.createElement("script");
	script.src = DIR + "roblox.js";
	document.body.appendChild(script);
})();
