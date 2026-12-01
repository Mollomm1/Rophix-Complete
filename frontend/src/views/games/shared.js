import React from "react";
import Thumb from "../../components/common/thumb";

import { T } from "../../i18n";
export function slug(name) {
	return (name || "").replace(/[^a-zA-Z0-9]+/g, "-").replace(/^-+|-+$/g, "") || "unnamed";
}

export const gameUrl = (placeId, name) => "/games/" + placeId + "/" + slug(name);
export const passUrl = (id, name) => "/game-pass/" + id + "/" + slug(name);

export const GEAR_CATEGORIES = [
	["MeleeWeapon", T("Feature.Catalog:LabelGearMelee"), "Melee"], ["RangedWeapon", T("Feature.Catalog:LabelGearRanged"), "Ranged"], ["Explosive", T("Rophix.Games:Label.Explosives"), "Explosive"],
	["PowerUp", T("Rophix.Games:Label.PowerUps"), "PowerUp"], ["NavigationEnhancer", T("Feature.Catalog:LabelGearNavigation"), "Navigation"], ["MusicalInstrument", T("Feature.Catalog:LabelGearMusical"), "Musical"],
	["SocialItem", T("Feature.Catalog:LabelGearSocial"), "Social"], ["BuildingTool", T("Feature.Catalog:LabelGearBuilding"), "Building"], ["Transport", T("Rophix.Games:Label.Transport"), "Transport"],
];

export function abbr(n) {
	n = Number(n) || 0;
	for (const [v, u] of [[1e9, "B"], [1e6, "M"], [1e3, "K"]]) {
		if (n >= v) return (Math.floor(n / v * 10) / 10) + u;
	}
	return String(n);
}

export function votePercent(up, down) {
	up = Number(up) || 0;
	down = Number(down) || 0;
	if (up === 0 && down === 0) return null;
	return Math.min(100, up === 0 ? 0 : down === 0 ? 100 : Math.floor(up / (up + down) * 100)) + "%";
}

export function GameCard({ game }) {
	const vote = votePercent(game.totalUpVotes, game.totalDownVotes);
	return (
		<div className="game-card-container">
			<a className="game-card-link" href={game.isSponsored && game.nativeAdData ? game.nativeAdData : gameUrl(game.placeId, game.name)} id={game.universeId}>
				<div className="game-card-thumb-container">
					<div className="game-card-thumb">
						<span className="thumbnail-2d-container">
							<Thumb kind="gameicon" id={game.universeId} size="150x150" className="game-card-thumb" alt={game.name} />
						</span>
					</div>
				</div>
				<div className="game-card-name game-name-title" title={game.name}>{game.name}</div>
				{game.isSponsored ? <div className="game-card-native-ad">{T("Feature.GamePage:Label.Sponsored")}</div> : <div className="game-card-info">
					<span className="info-label icon-votes-gray" />
					{vote ? <span className="info-label vote-percentage-label">{vote}</span> : <span className="info-label no-vote" />}
					<span className="info-label icon-playing-counts-gray" />
					<span className="info-label playing-counts-label" title={game.playerCount || 0}>{abbr(game.playerCount)}</span>
				</div>}
			</a>
		</div>
	);
}
