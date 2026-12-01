import React, { useEffect, useRef, useState } from "react";
import { api } from "../api";
import { t, bytes } from "../i18n";
import { Tabs, Loading } from "./ui";
import { CLOTHING, IMAGE_TYPES, NO_3D } from "../types";

// roblox's 2021 three.js viewer (same build the site uses), files come through /api/3d/<hash>
let viewerLib = null;
function loadViewer() {
	if (!viewerLib) {
		viewerLib = new Promise((ok, bad) => {
			if (window.Roblox && window.Roblox.ThreeDeeThumbnails) return ok();
			window.Roblox = window.Roblox || {};
			window.Roblox.ThreeDeeCdn = "/api/3d/";
			const s = document.createElement("script");
			s.src = "/roblox-3d.js";
			s.onload = ok;
			s.onerror = () => { viewerLib = null; bad(); };
			document.head.appendChild(s);
		});
	}
	return viewerLib;
}

function webgl() {
	try {
		const c = document.createElement("canvas");
		return !!(c.getContext("webgl") || c.getContext("experimental-webgl"));
	} catch (e) { return false; }
}

// polls the 3d endpoint (renders take a while the first time), then hands the manifest to the viewer
export function Viewer3d({ src, size }) {
	const ref = useRef(null);
	const [state, setState] = useState("Pending");
	const [retry, setRetry] = useState(0);

	useEffect(() => {
		if (!webgl()) { setState("NoWebGL"); return; }
		let dead = false, timer = null, view = null;
		setState("Pending");
		(async () => {
			let row = null;
			for (let i = 0; i < 60 && !dead; i++) {
				try { row = await api(src); } catch (e) { row = { state: "Error" }; }
				if (row.state !== "Pending") break;
				await new Promise(r => { timer = setTimeout(r, Math.min(4000, 1000 + i * 500)); });
			}
			if (dead) return;
			if (!row || row.state !== "Completed" || !row.imageUrl) { setState(row && row.state === "Pending" ? "Timeout" : "Error"); return; }
			let manifest = null;
			try {
				const [r] = await Promise.all([fetch(row.imageUrl, { credentials: "include" }), loadViewer()]);
				manifest = await r.json();
			} catch (e) { /* below */ }
			if (dead) return;
			if (!manifest) { setState("Error"); return; }
			window.Roblox.ThreeDeeCdn = "/api/3d/";
			timer = setTimeout(() => { if (!dead) setState("Error"); }, 30000);
			view = window.Roblox.ThreeDeeThumbnails.load(ref.current, manifest, canvas => {
				clearTimeout(timer);
				if (dead || !ref.current) return;
				ref.current.appendChild(canvas);
				setState("Completed");
			}, () => { if (!dead) setState("Error"); });
		})();
		return () => {
			dead = true;
			clearTimeout(timer);
			if (view && view.dispose) view.dispose();
			if (ref.current) ref.current.querySelectorAll("canvas").forEach(c => c.remove());
		};
	}, [src, retry]);

	const px = size || 360;
	return (
		<div className="viewer" style={{ width: px, height: px }}>
			<div className="viewer-3d" ref={ref} style={{ width: px, height: px, display: state === "Completed" ? "block" : "none" }} />
			{state === "Pending" && <div className="viewer-state"><Loading /></div>}
			{state === "NoWebGL" && <div className="viewer-state muted">{t("3D needs WebGL, which this browser has turned off.")}</div>}
			{(state === "Error" || state === "Timeout") && (
				<div className="viewer-state">
					<span className="muted">{state === "Timeout" ? t("The 3D render is taking too long.") : t("This item has no 3D render.")}</span>
					<button type="button" className="btn btn-sm" onClick={() => setRetry(x => x + 1)}>{t("Try again")}</button>
				</div>
			)}
		</div>
	);
}

// an image from the asset store, checkerboard behind so transparency shows; click toggles fit / actual size
export function TextureView({ assetId, label }) {
	const [full, setFull] = useState(false);
	const [info, setInfo] = useState(null);
	const [bad, setBad] = useState(false);
	const src = "/api/assets/" + assetId + "/content";
	return (
		<figure className="texture">
			<div className={"texture-frame" + (full ? " full" : "")} onClick={() => setFull(v => !v)} title={full ? t("Fit to box") : t("Actual size")}>
				{bad ? <span className="muted">{t("This image could not be loaded.")}</span> : (
					<img src={src} alt="" onLoad={e => setInfo({ w: e.target.naturalWidth, h: e.target.naturalHeight })} onError={() => setBad(true)} />
				)}
			</div>
			<figcaption>
				{label && <span>{label}</span>}
				<a href={"#assets/" + assetId}>{t("Asset {id}", { id: assetId })}</a>
				{info && <span className="muted">{info.w} × {info.h}</span>}
				<a href={src + "?download=true"}>{t("Download")}</a>
			</figcaption>
		</figure>
	);
}

// asset preview: rendered thumbnail, 3d, the texture(s) clothing/decals point at, raw image, audio, xml source
export function AssetPreview({ asset, preview, version }) {
	const typeId = asset.assetTypeId;
	const kind = preview ? preview.kind : null;
	const refs = preview ? preview.references || [] : [];
	const tabs = [
		{ key: "thumb", label: t("Thumbnail") },
		!NO_3D.includes(typeId) && { key: "3d", label: t("3D") },
		(CLOTHING.includes(typeId) || IMAGE_TYPES.includes(typeId) || typeId === 40 || typeId === 4 || kind === "BinaryModel" || kind === "XmlModel") && refs.length > 0 && { key: "texture", label: refs.length > 1 ? t("Textures") : t("Texture") },
		kind === "Image" && { key: "image", label: t("Image") },
		typeId === 3 && { key: "audio", label: t("Audio") },
		kind === "XmlModel" && { key: "source", label: t("Source") },
	].filter(Boolean);
	const [tab, setTab] = useState(CLOTHING.includes(typeId) && refs.length ? "texture" : "thumb");
	const active = tabs.some(x => x.key === tab) ? tab : "thumb";
	return (
		<div className="preview">
			<Tabs tabs={tabs} active={active} onChange={setTab} />
			<div className="preview-body">
				{active === "thumb" && <ThumbState assetId={asset.id} />}
				{active === "3d" && <Viewer3d src={"/assets/" + asset.id + "/3d"} />}
				{active === "texture" && <div className="textures">{refs.map(id => <TextureView key={id} assetId={id} />)}</div>}
				{active === "image" && <TextureView assetId={asset.id} />}
				{active === "audio" && <audio controls preload="none" src={"/api/assets/" + asset.id + "/content" + (version ? "?version=" + version : "")} />}
				{active === "source" && <Source assetId={asset.id} version={version} />}
			</div>
			{preview && <div className="preview-meta muted">{t("{kind}, {size}", { kind: t(kindName(kind)), size: bytes(preview.size) })}</div>}
		</div>
	);
}

const kindName = k => ({ BinaryModel: "Binary model", XmlModel: "XML model", Mesh: "Mesh", Image: "Image", Other: "Other" }[k] || "Other");

function ThumbState({ assetId }) {
	const [row, setRow] = useState(null);
	useEffect(() => {
		let dead = false, timer = null;
		(async () => {
			for (let i = 0; i < 40 && !dead; i++) {
				let r;
				try { r = await api("/assets/" + assetId + "/thumbnail"); } catch (e) { r = { state: "Error" }; }
				if (dead) return;
				setRow(r);
				if (r.state !== "Pending") return;
				await new Promise(res => { timer = setTimeout(res, 2500); });
			}
		})();
		return () => { dead = true; clearTimeout(timer); };
	}, [assetId]);
	if (!row || row.state === "Pending") return <div className="viewer"><div className="viewer-state"><Loading /></div></div>;
	if (row.state !== "Completed") return <div className="viewer"><div className="viewer-state muted">{t("No thumbnail.")}</div></div>;
	return <div className="viewer"><img className="viewer-img" src={row.imageUrl} alt="" /></div>;
}

function Source({ assetId, version }) {
	const [text, setText] = useState(null);
	useEffect(() => {
		fetch("/api/assets/" + assetId + "/content" + (version ? "?version=" + version : ""), { credentials: "include" })
			.then(r => r.text()).then(s => setText(s.length > 400000 ? s.slice(0, 400000) + "\n..." : s)).catch(() => setText(""));
	}, [assetId, version]);
	return text === null ? <Loading /> : <pre className="source">{text}</pre>;
}
