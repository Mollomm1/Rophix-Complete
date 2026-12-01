import { useEffect } from "react";

export default function GameRefer() {
	useEffect(() => {
		const id = new URLSearchParams(window.location.search).get("PlaceId");
		window.location.replace(id && /^\d+$/.test(id) ? "/games/" + id : "/games");
	}, []);
	return null;
}
