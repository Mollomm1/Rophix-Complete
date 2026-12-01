import React, { useEffect, useRef, useState } from "react";
import { useConfigStore } from "../../../stores/ConfigStore";

let viewer = null;
function loadViewer() {
	if (!viewer) {
		viewer = new Promise((ok, bad) => {
			if (window.Roblox && window.Roblox.AnimatedThumbnails) return ok();
			const s = document.createElement("script");
			s.src = "/js/roblox-3d.js?v=2";
			s.onload = ok;
			s.onerror = () => { viewer = null; bad(); };
			document.head.appendChild(s);
		});
	}
	return viewer;
}

const key = "RobloxUse3DThumbnailsV2";
export function use3dPref() {
	const [on, setOn] = useState(() => {
		try { return localStorage.getItem(key) === "true"; } catch (e) { return false; }
	});
	const set = v => {
		setOn(v);
		try { localStorage.setItem(key, v ? "true" : "false"); } catch (e) { }
	};
	return [on, set];
}

export function webglOk() {
	try {
		const c = document.createElement("canvas");
		return !!window.WebGLRenderingContext && !!(c.getContext("webgl") || c.getContext("experimental-webgl"));
	} catch (e) {
		return false;
	}
}

const endpoints = {
	avatar: id => "/v1/users/avatar-3d?userId=" + id,
	asset: id => "/v1/assets-thumbnail-3d?assetId=" + id,
	tryon: (id, extra) => "/v1/users/avatar-try-on-3d?userId=" + id + "&assetId=" + extra, // item page try on
	bundle: id => "/v1/bundles/thumbnail-3d?bundleId=" + id,
	tryonbundle: (id, extra) => "/v1/users/avatar-try-on-bundle?userId=" + id + "&bundleId=" + extra + "&is3d=true",
	animated: (id, extra) => "/asset-thumbnail-animated/json?assetId=" + id + (extra ? "&tryOn=true" : ""), // emotes, extra = on your avatar
};

const toRow = j => j && "Final" in j ? { state: !j.Final ? "Pending" : j.Url ? "Completed" : "Error", imageUrl: j.Url } : j;

export default function Thumb3d({ kind, id, version, className, elementId, onFail, extra, onState, onView }) {
	const { apiUrl } = useConfigStore();
	const ref = useRef(null);
	const [state, setState] = useState("Pending");

	useEffect(() => {
		let dead = false;
		let timer = null;
		let view = null;
		const fail = () => { if (!dead) { setState("Error"); onFail && onFail(); } };

		async function once() {
			const r = await fetch(apiUrl("thumbnails", endpoints[kind](id, extra)), { credentials: "include" }).catch(() => null);
			if (!r || !r.ok) return { state: "Error" };
			return toRow(await r.json().catch(() => null)) || { state: "Error" };
		}
		async function run() {
			let row = await once();
			let tries = 0;
			while (row.state === "Pending" && !dead && tries < 60) {
				tries++;
				await new Promise(r => { timer = setTimeout(r, Math.min(4000, 1000 + tries * 500)); });
				if (dead) return;
				row = await once();
			}
			if (dead) return;
			if (row.state !== "Completed" || !row.imageUrl) return fail();
			let manifest = null;
			try {
				const [r] = await Promise.all([fetch(row.imageUrl), loadViewer()]);
				manifest = await r.json();
			} catch (e) { }
			if (dead) return;
			if (!manifest) return fail();
			window.Roblox.ThreeDeeCdn = apiUrl("thumbnails", "/3d/");
			timer = setTimeout(fail, 30000);
			const lib = kind === "animated" ? window.Roblox.AnimatedThumbnails : window.Roblox.ThreeDeeThumbnails;
			view = lib.load(ref.current, manifest, canvas => {
				clearTimeout(timer);
				if (dead || !ref.current) return;
				ref.current.appendChild(canvas);
				setState("Completed");
				onView && onView(view);
			}, fail);
		}

		setState("Pending");
		run();
		return () => {
			dead = true;
			clearTimeout(timer);
			if (view) view.dispose();
			if (ref.current) ref.current.querySelectorAll("canvas").forEach(c => c.remove());
		};
	}, [kind, id, version, extra]);

	useEffect(() => { if (onState) onState(state); }, [state]);

	return (
		<>
			<span
				ref={ref}
				id={elementId}
				style={state === "Error" ? { display: "none" } : undefined}
				className={(className || "thumbnail-3d-container") + (state === "Pending" ? " shimmer" : "")}
			/>
			{state === "Error" && <span className="thumbnail-state icon-broken" />}
		</>
	);
}
