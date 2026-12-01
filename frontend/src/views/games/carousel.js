import React, { useEffect, useState } from "react";
import { useConfigStore } from "../../stores/ConfigStore";
import { apiCall } from "../../stores/AuthStore";
import Thumb from "../../components/common/thumb";

import { T } from "../../i18n";
const ytThumb = hash => "https://img.youtube.com/vi/" + hash + "/hqdefault.jpg";

export function useGameMedia(universeId, size, reload) {
	const { apiUrl } = useConfigStore();
	const [media, setMedia] = useState(null);
	const [urls, setUrls] = useState({});
	useEffect(() => {
		let dead = false, timer = null;
		(async () => {
			const m = await apiCall(apiUrl("games", "/v2/games/" + universeId + "/media")).catch(() => null);
			if (dead) return;
			const data = (m && m.data) || [];
			setMedia(data);
			let left = data.filter(x => x.assetType === "Image").map(x => x.imageId);
			for (let tries = 0; left.length && tries < 30 && !dead; tries++) {
				if (tries) await new Promise(r => { timer = setTimeout(r, 2000); });
				const t = await apiCall(apiUrl("thumbnails", "/v1/games/" + universeId + "/thumbnails?size=" + size + "&format=Png&thumbnailIds=" + left.join(","))).catch(() => null);
				if (dead) return;
				const done = {};
				((t && t.data) || []).forEach(r => { if (r.state === "Completed" && r.imageUrl) done[r.targetId] = r.imageUrl; });
				setUrls(u => ({ ...u, ...done }));
				left = left.filter(id => !done[id]);
			}
		})();
		return () => { dead = true; clearTimeout(timer); };
	}, [universeId, size, reload]);
	return [media, urls, setMedia];
}

export default function GameCarousel({ universeId, name }) {
	const [items, urls] = useGameMedia(universeId, "768x432");
	const [i, setI] = useState(0);
	const [hover, setHover] = useState(false);
	const [playing, setPlaying] = useState(false);

	const n = items ? items.length : 0;
	useEffect(() => {
		if (n < 2 || hover || playing) return undefined;
		const t = setTimeout(() => setI(x => (x + 1) % n), 5000);
		return () => clearTimeout(t);
	}, [n, i, hover, playing]);

	if (!items || n === 0) {
		return (
			<div id="carousel-game-details" className="carousel slide">
				<div className="carousel-inner" role="listbox">
					<div className="item active"><span><Thumb kind="gamethumb" id={universeId} size="768x432" className="carousel-thumb" alt={name} /></span></div>
				</div>
			</div>
		);
	}

	const go = d => { setPlaying(false); setI(x => (x + d + n) % n); };
	return (
		<div id="carousel-game-details" className={"carousel slide" + (hover ? " hover" : "")} onMouseEnter={() => setHover(true)} onMouseLeave={() => setHover(false)}>
			<div className="carousel-inner" role="listbox">
				{items.map((x, k) => (
					<div key={x.id} className={"item" + (k === i ? " active" : "")}>
						{x.assetType === "YouTubeVideo" ? (
							playing && k === i ? (
								<div className="flex-video widescreen">
									<iframe title={x.videoTitle || name} src={"https://www.youtube-nocookie.com/embed/" + x.videoHash + "?autoplay=1&rel=0"} frameBorder="0" allow="autoplay; encrypted-media; picture-in-picture" allowFullScreen />
								</div>
							) : (
								<a className="video-thumb-link" title={x.videoTitle} onClick={() => setPlaying(true)}>
									<img className="carousel-thumb video-thumb" src={ytThumb(x.videoHash)} alt={x.videoTitle || name} />
									<span className="video-play-button"><span className="icon-play" /></span>
								</a>
							)
						) : (
							<span>{urls[x.imageId] ? <img className="carousel-thumb" src={urls[x.imageId]} alt={name} /> : <span className="carousel-thumb carousel-pending shimmer" />}</span>
						)}
					</div>
				))}
			</div>
			{n > 1 && (
				<>
					<a className="left carousel-control" role="button" onClick={() => go(-1)}><span className="icon-carousel-left" aria-hidden="true" /><span className="sr-only">{T("CommonUI.Controls:Label.Previous")}</span></a>
					<a className="right carousel-control" role="button" onClick={() => go(1)}><span className="icon-carousel-right" aria-hidden="true" /><span className="sr-only">{T("CommonUI.Controls:Action.Next")}</span></a>
				</>
			)}
		</div>
	);
}
