import React, { useEffect, useState } from "react";
import { useConfigStore } from "../../../stores/ConfigStore";

const kinds = {
	headshot: "AvatarHeadShot",
	bust: "AvatarBust",
	avatar: "Avatar",
	asset: "Asset",
	outfit: "Outfit",
	bundle: "BundleThumbnail",
	group: "GroupIcon",
	badge: "BadgeIcon",
	gameicon: "GameIcon",
	gamethumb: "GameThumbnail",
	gamepass: "GamePass",
	placeicon: "PlaceIcon",
	devproduct: "DeveloperProduct",
};

const stateIcon = {
	Pending: "shimmer",
	Error: "icon-broken",
	InReview: "icon-in-review",
	Blocked: "icon-blocked"
};

export default function Thumb({ kind, id, size, className, alt, version, placeholder, extra, onState }) {
	const { apiUrl } = useConfigStore();
	const [src, setSrc] = useState(null);
	const [state, setState] = useState("Pending");
	const key = (kind || "") + ":" + id + ":" + (size || "150x150") + ":" + (version || 0) + ":" + (extra || 0);

	useEffect(() => {
		let dead = false;
		let timer = null;
		async function once() {
			if (kind === "tryon" || kind === "tryonbundle") {
				const path = kind === "tryon" ? "/v1/users/avatar-try-on?userId=" + id + "&assetId=" + extra : "/v1/users/avatar-try-on-bundle?userId=" + id + "&bundleId=" + extra;
				const t = await fetch(apiUrl("thumbnails", path), { credentials: "include" }).catch(() => null);
				if (!t || !t.ok) return { state: "Error" };
				return (await t.json().catch(() => null)) || { state: "Error" };
			}
			const r = await fetch(apiUrl("thumbnails", "/v1/batch"), {
				method: "POST",
				credentials: "include",
				headers: { "Content-Type": "application/json" },
				body: JSON.stringify([{
					requestId: "t",
					targetId: Number(id),
					type: kinds[kind] || "Asset",
					size: size || "150x150",
					isCircular: false,
				}]),
			}).catch(() => null);
			if (!r || !r.ok) return { state: "Error" };
			const j = await r.json().catch(() => null);
			const row = j && j.data && j.data[0];
			if (!row) return { state: "Error" };
			if (row.state === "Completed" && !row.imageUrl) return { state: "Error" };
			return row;
		}
		async function load() {
			if (!id) { setState("Error"); return; }
			let row = await once();
			let tries = 0;
			while (row.state === "Pending" && !dead && tries < 100) {
				tries++;
				await new Promise(r => { timer = setTimeout(r, Math.min(4000, 1000 + tries * 500)); });
				if (dead) return;
				row = await once();
			}
			if (dead) return;
			if (row.state === "Completed") {
				const url = version ? row.imageUrl + (row.imageUrl.includes("?") ? "&" : "?") + "v=" + version : row.imageUrl;
				const im = new Image();
				im.onload = () => { if (!dead) { setSrc(url); setState("Completed"); } };
				im.onerror = () => { if (!dead) setState("Error"); };
				im.src = url;
				return;
			}
			setState(row.state);
		}
		setSrc(null);
		setState("Pending");
		load();
		return () => { dead = true; if (timer) clearTimeout(timer); };
	}, [key]);
	useEffect(() => { if (onState) onState(state); }, [state]);

	if (src && state === "Completed") {
		return (
			<img
				alt={alt || ""}
				className={className}
				src={src}
				onError={() => { setSrc(null); setState("Error"); }}
			/>
		);
	}

	if (placeholder && state === "Pending") return placeholder;
	return <span className={"thumbnail-state " + (stateIcon[state] || "icon-unknown") + (className ? " " + className : "")} title={alt || ""} />;
}
