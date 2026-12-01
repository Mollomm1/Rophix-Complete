import React, { useEffect, useRef } from "react";
import Thumb from "../../../../../components/common/thumb";

export default function ItemsList({ items, loading, emptyMessage, worn, busy, onItemClick, outfitMenu, openMenuId, onOutfitMenuToggle, onNextPage }) {
	const sentinel = useRef(null);

	useEffect(() => {
		if (!onNextPage || !sentinel.current || typeof IntersectionObserver === "undefined") return;
		const io = new IntersectionObserver(es => { if (es[0].isIntersecting) onNextPage(); }, { rootMargin: "200px" });
		io.observe(sentinel.current);
		return () => io.disconnect();
	}, [onNextPage, items.length]);

	return (
		<div>
			<div className="items-list avatar-item-list">
				<ul className="hlist item-cards-stackable">
					{items.map(item => {
						const isOutfit = item.type === "Outfit";
						const isBundle = item.type === "Bundle";
						const link = isOutfit ? "#" : (isBundle ? "/bundles/" : "/catalog/") + item.id;
						return (
							<li key={item.type + item.id} className="list-item item-card">
								<div className={"item-card-container remove-panel" + (isOutfit ? " outfit-card" : "") + (busy ? " locked-card" : "")}>
									<div className="item-card-link">
										<a
											href={link}
											className="item-card-thumb-container"
											data-item-name={item.name}
											onClick={e => { e.preventDefault(); onItemClick(item); }}
										>
											<span className="thumbnail-2d-container item-card-thumb">
												<Thumb kind={isOutfit ? "outfit" : isBundle ? "bundle" : "asset"} id={item.id} size="150x150" alt={item.name} />
											</span>
										</a>
									</div>
									<div className="item-card-caption">
										{!isOutfit && !isBundle && worn.has(item.id) && (
											<div className="item-card-equipped" data-item-status="equipped">
												<div className="item-card-equipped-label" />
												<span className="icon-check-selection" />
											</div>
										)}
										{isOutfit && (
											<div className={"item-card-menu" + (openMenuId === item.id ? " active" : "")}>
												{outfitMenu.map(opt => (
													<button key={opt.name} type="button" className="btn-secondary-xs" onClick={e => { e.stopPropagation(); opt.run(item); }}>
														{opt.label}
													</button>
												))}
											</div>
										)}
										<a href={link} className="item-card-name-link" onClick={isOutfit ? e => e.preventDefault() : undefined}>
											<div title={item.name} className="text-overflow item-card-name">{item.name}</div>
										</a>
										{isOutfit && item.isEditable && (
											<span className="icon-settings-16x16 edit-outfit" data-item-name={item.name} onClick={() => onOutfitMenuToggle(item)} />
										)}
									</div>
								</div>
							</li>
						);
					})}
				</ul>
				<div ref={sentinel} />
			</div>

			{loading && (
				<div className="loading-animated">
					<span className="spinner spinner-default" />
				</div>
			)}

			{!loading && items.length === 0 && (
				<div className="col-xs-12 section-content-off">{emptyMessage}</div>
			)}
		</div>
	);
}
