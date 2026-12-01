import React, { useEffect, useRef, useState } from "react";
import { api } from "../api";
import { t } from "../i18n";
import { PageHead, Box, KV, Notice, Button, useCan } from "../components/ui";
import { watermark } from "../watermark";

// reads the admin id out of a screenshot of the panel; runs entirely in the browser
export default function WatermarkDecode() {
	const can = useCan();
	const [src, setSrc] = useState(null);
	const [busy, setBusy] = useState(false);
	const [res, setRes] = useState(null);
	const [user, setUser] = useState(null);
	const [over, setOver] = useState(false);
	const input = useRef(null);

	useEffect(() => {
		const onPaste = e => {
			const f = [...(e.clipboardData?.files || [])].find(x => x.type.startsWith("image/"));
			if (f) { e.preventDefault(); load(f); }
		};
		window.addEventListener("paste", onPaste);
		return () => window.removeEventListener("paste", onPaste);
	}, []);

	function load(file) {
		if (!file || !file.type.startsWith("image/")) return;
		const url = URL.createObjectURL(file);
		setSrc(old => { if (old) URL.revokeObjectURL(old); return url; });
		setRes(null); setUser(null); setBusy(true);
		const img = new Image();
		img.onload = () => setTimeout(() => {
			try {
				const c = document.createElement("canvas");
				c.width = img.naturalWidth; c.height = img.naturalHeight;
				const ctx = c.getContext("2d", { willReadFrequently: true });
				ctx.drawImage(img, 0, 0);
				const r = decodeAny(ctx, c.width, c.height);
				setRes(r || { none: true, w: c.width, h: c.height });
				if (r && can("users.view")) api("/users/" + r.uid).then(setUser, () => setUser({ missing: true }));
			} catch (e) {
				setRes({ error: e.message || String(e) });
			} finally { setBusy(false); }
		}, 30);
		img.onerror = () => { setBusy(false); setRes({ error: t("That file could not be read as an image.") }); };
		img.src = url;
	}

	return (
		<>
			<PageHead crumbs={[{ label: t("Access") }, { label: t("Watermark") }]} title={t("Watermark")}
				sub={t("Every page of the panel carries the viewing admin's user id in an invisible pattern. Drop a screenshot, or any crop of one at least 30 x 30 px, to read it back.")} />
			<Box title={t("Screenshot")}>
				<div className={"wm-drop" + (over ? " over" : "")} role="button" tabIndex={0}
					onClick={() => input.current.click()}
					onKeyDown={e => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); input.current.click(); } }}
					onDragOver={e => { e.preventDefault(); setOver(true); }} onDragLeave={() => setOver(false)}
					onDrop={e => { e.preventDefault(); setOver(false); load(e.dataTransfer.files[0]); }}>
					{t("Drop an image here, paste it, or click to choose a file.")}
				</div>
				<input ref={input} type="file" accept="image/*" hidden onChange={e => { load(e.target.files[0]); e.target.value = ""; }} />
				{src && <img className="wm-preview" src={src} alt={t("Screenshot")} />}
			</Box>
			{busy && <Notice>{t("Reading the watermark...")}</Notice>}
			{res && res.error && <Notice kind="error">{res.error}</Notice>}
			{res && res.none && (
				<Notice kind="warn">{t("No watermark found in this {w} x {h} image. Very small crops of text, heavily compressed or shrunk images can lose it; use the largest, least edited copy you have.", { w: res.w, h: res.h })}</Notice>
			)}
			{res && res.uid != null && (
				<Box title={t("Found")} right={<Button onClick={() => (window.location.hash = "users/" + res.uid)}>{t("Open user")}</Button>}>
					<KV rows={[
						[t("User id"), <a href={"#users/" + res.uid}>{res.uid}</a>],
						user && !user.missing && [t("Username"), user.name],
						user && user.missing && [t("Username"), t("(no such user)")],
						[t("Match"), Math.round(res.confidence * 100) + "%"],
						[t("Usable area"), Math.round(res.coverage * 100) + "%"],
						res.scale !== 1 && [t("Image scale"), res.scale + "x"],
						res.region && [t("Found in"), res.region],
					]} />
				</Box>
			)}
		</>
	);
}

// whole image first; a big screenshot that only partly shows the panel gets its parts tried too
function decodeAny(ctx, w, h) {
	const whole = watermark.decode(ctx.getImageData(0, 0, w, h));
	if (whole) return whole;
	if (w < 200 && h < 200) return null;
	const parts = [];
	for (const [fx, fy] of [[0, 0], [0.5, 0], [0, 0.5], [0.5, 0.5], [0.25, 0.25]]) parts.push([Math.floor(w * fx), Math.floor(h * fy), Math.ceil(w / 2), Math.ceil(h / 2)]);
	for (const [x, y, pw, ph] of parts) {
		const r = watermark.decode(ctx.getImageData(x, y, Math.min(pw, w - x), Math.min(ph, h - y)));
		if (r) return { ...r, region: `${x},${y} ${pw}x${ph}` };
	}
	return null;
}
