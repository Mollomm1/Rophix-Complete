import React from "react";
import Thumb from "../../../../components/common/thumb";
import { t, slug, priceStatusText } from "../../constants";

export default function ItemCard({ id, item, bundle }) {
	const href = (bundle ? "/bundles/" : "/catalog/") + id + "/" + slug(item && item.name);
	const restriction = item && item.itemRestrictions && item.itemRestrictions.length
		? (item.itemRestrictions.indexOf("LimitedUnique") !== -1 ? "icon-limited-unique-label" : "icon-limited-label")
		: null;

	return (
		<li className="list-item item-card">
			<a href={href} className="item-card-container" title={item ? item.name : ""}>
				<div className="item-card-link">
					<div className="item-card-thumb-container">
						<span className="thumbnail-2d-container item-card-thumb">
							<Thumb kind={bundle ? "bundle" : "asset"} id={id} size="150x150" alt={item ? item.name : ""} />
						</span>
						{restriction && <span className={restriction} />}
					</div>
				</div>
				{item ? (
					<div className="item-card-caption">
						<div className="item-card-name-link">
							<div className="item-card-name" title={item.name}>{item.name}</div>
						</div>
						{(item.unitsAvailableForConsumption != null || item.creatorTargetId !== 1 || !!(item.price && item.lowestPrice)) && (
						<div className="item-card-secondary-info text-secondary">
							{item.unitsAvailableForConsumption != null && (
								<div className="text-overflow item-card-label">
									<span>{t("Label.Card.Remaining")}</span> <span>{item.unitsAvailableForConsumption.toLocaleString()}</span>
								</div>
							)}
							{item.creatorTargetId !== 1 && ( // house items never showed a creator in 2021
							<div className="text-overflow item-card-label">
								<span>{t("Label.ByCreatorLink")} </span>
								<a className="creator-name text-link" href={"/users/" + item.creatorTargetId + "/profile"} onClick={e => e.stopPropagation()}>
									{item.creatorName}
								</a>
							</div>
							)}
							{item.price && item.lowestPrice ? ( // 2021: creator price struck through when resellers are cheaper to show
								<div className="text-overflow item-card-label">
									<span>{t("Label.Card.PriceWas")}</span> <span className="icon-robux-gray-16x16" /> <span className="strike-through">{item.price.toLocaleString()}</span>
								</div>
							) : null}
						</div>
						)}
						{item.priceStatus ? (
							<div className="text-overflow item-card-price font-header-2 text-subheader">
								<span className={"text text-label" + (item.priceStatus === "Free" ? " text-robux-tile" : "")}>{priceStatusText(item.priceStatus)}</span>
							</div>
						) : (
							<div className="text-overflow item-card-price font-header-2 text-subheader">
								<span className="icon icon-robux-16x16" />{" "}
								<span className="text-robux-tile">{(item.lowestPrice || item.price || 0).toLocaleString()}</span>
							</div>
						)}
					</div>
				) : (
					<ul className="item-card-caption-progressive-loading shimmer-lines">
						<li className="placeholder shimmer-line" />
						<li className="placeholder shimmer-line" />
						<li className="placeholder shimmer-line" />
					</ul>
				)}
			</a>
		</li>
	);
}
