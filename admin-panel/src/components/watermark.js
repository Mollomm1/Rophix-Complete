import React, { useEffect, useRef } from "react";
import { watermark } from "../watermark";

// Full-viewport overlay carrying the admin's user id (see ../watermark.js). The canvas is backed
// in device pixels so a screenshot holds the tile at exactly 1:1, whatever the zoom or DPR.
export default function Watermark({ uid }) {
	const ref = useRef(null);
	useEffect(() => {
		const canvas = ref.current;
		if (!canvas || uid == null) return;
		const { P, alpha } = watermark;
		const bits = watermark.tileBits(Number(uid));
		const tile = document.createElement("canvas");
		tile.width = tile.height = P;
		const tctx = tile.getContext("2d");
		const img = tctx.createImageData(P, P);
		for (let i = 0; i < bits.length; i++) {
			const v = bits[i] ? 255 : 0;
			img.data[i * 4] = img.data[i * 4 + 1] = img.data[i * 4 + 2] = v;
			img.data[i * 4 + 3] = alpha;
		}
		tctx.putImageData(img, 0, 0);

		let size = [0, 0];
		const draw = () => {
			const [w, h] = size;
			if (!w || !h) return;
			if (canvas.width !== w || canvas.height !== h) { canvas.width = w; canvas.height = h; }
			const ctx = canvas.getContext("2d");
			ctx.clearRect(0, 0, w, h);
			ctx.imageSmoothingEnabled = false;
			ctx.fillStyle = ctx.createPattern(tile, "repeat");
			ctx.fillRect(0, 0, w, h);
		};
		const fallback = () => {
			const dpr = window.devicePixelRatio || 1;
			size = [Math.round(canvas.clientWidth * dpr), Math.round(canvas.clientHeight * dpr)];
			draw();
		};
		let ro = null, exact = false;
		try {
			ro = new ResizeObserver(entries => {
				const e = entries[entries.length - 1];
				const dp = e.devicePixelContentBoxSize && e.devicePixelContentBoxSize[0];
				if (dp) { exact = true; size = [dp.inlineSize, dp.blockSize]; draw(); } else fallback();
			});
			ro.observe(canvas, { box: "device-pixel-content-box" });
		} catch (e) {
			// Safari: no device-pixel-content-box
			ro = new ResizeObserver(fallback);
			ro.observe(canvas);
		}
		// zoom changes DPR without always resizing the element (the exact observer already fires then)
		let mq = null;
		const onDpr = () => { if (!exact) fallback(); watchDpr(); };
		const watchDpr = () => {
			if (mq) mq.removeEventListener("change", onDpr);
			mq = window.matchMedia(`(resolution: ${window.devicePixelRatio || 1}dppx)`);
			mq.addEventListener("change", onDpr);
		};
		watchDpr();
		fallback();
		return () => { ro.disconnect(); if (mq) mq.removeEventListener("change", onDpr); };
	}, [uid]);
	return <canvas ref={ref} className="wm-overlay" aria-hidden="true" />;
}
