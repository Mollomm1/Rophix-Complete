import React, { useEffect, useState } from "react";
import { t } from "../../constants";

export default function SearchOptions({ menu, query, onCategory, onFilters }) {
	const [open, setOpen] = useState(query.category);
	const [creatorName, setCreatorName] = useState(query.creatorName || "");
	const [currency, setCurrency] = useState(query.currencyType || 0);
	const [pxMin, setPxMin] = useState(query.pxMin == null ? "" : query.pxMin);
	const [pxMax, setPxMax] = useState(query.pxMax == null ? "" : query.pxMax);
	const genres = query.genres || [];

	useEffect(() => { setOpen(query.category); }, [query.category]);

	const showCreator = (menu.categoriesWithCreator || []).indexOf(query.category) !== -1;
	const creatorPick = query.creatorName ? "custom" : (query.creatorId || 0);

	function categoryClick(e, cat) {
		e.preventDefault();
		setOpen(open === cat.categoryId ? null : cat.categoryId);
		onCategory(cat, null);
	}

	function toggleGenre(id) {
		const next = genres.indexOf(id) === -1 ? genres.concat([id]) : genres.filter(g => g !== id);
		onFilters({ genres: next });
	}

	function applyPrice(type) {
		onFilters({ currencyType: type, pxMin: pxMin === "" ? null : Number(pxMin), pxMax: pxMax === "" ? null : Number(pxMax) });
	}

	return (
		<div id="search-options" className="search-options">
			<form name="forms.searchOptionsForm" className="border-right search-options-form" noValidate onSubmit={e => e.preventDefault()}>
				<div>
					<div className="border-bottom category-section">
						<h3 className="font-header-1 search-options-header">{t("Heading.CatalogCategory")}</h3>
						<ul id="category-panel-group" className="panel-group">
							{(menu.categories || []).filter(c => c.categoryId !== 15).map(cat => {
								const expanded = open === cat.categoryId;
								const subs = cat.subcategories || [];
								return (
									<li key={cat.categoryId} className="font-header-2 text-subheader panel panel-default">
										<a className="small text menu-link text-link-secondary panel-heading" aria-expanded={expanded} onClick={e => categoryClick(e, cat)}>
											{cat.categoryId === menu.allCategories
												? <span className="category-view-all">{t("Action.ViewAllItems")}</span>
												: <span className="category-name">{cat.name}</span>}
											{subs.length > 0 && <span className={expanded ? "toggle-submenu icon-minus" : "icon-plus toggle-submenu"} />}
										</a>
										<div id={"category-" + cat.categoryId} className={"panel-collapse collapse" + (expanded && subs.length ? " in" : "")} aria-expanded={expanded}>
											<ul className="subcategory-menu">
												{subs.map(sub => (
													<li key={sub.subcategoryId} className="top-border">
														<a
															className={"small text menu-link text-link-secondary" + (query.category === cat.categoryId && query.subcategory === sub.subcategoryId ? " active" : "")}
															onClick={e => { e.preventDefault(); onCategory(cat, sub); }}
														>
															{sub.name}
														</a>
													</li>
												))}
											</ul>
										</div>
									</li>
								);
							})}
						</ul>
					</div>

					<div>
						<h3 className="font-header-1 search-options-header filters-header">{t("Label.Filter.Filters")}</h3>
						<div className="border-bottom filters-section">
							{menu.genres && menu.genres.length > 0 && (
								<div>
									<div className="font-header-2 filter-label">{t("Label.Filter.Genre")}</div>
									<div>
										<a className="small text all-genres-filter menu-link" onClick={() => onFilters({ genres: [] })}>{t("Label.AllGenres")}</a>
										<ul>
											{menu.genres.map(g => (
												<li key={g.genre} className="checkbox top-border font-caption-body">
													<input id={"genre-" + g.genre} type="checkbox" checked={genres.indexOf(g.genre) !== -1} onChange={() => toggleGenre(g.genre)} />
													<label htmlFor={"genre-" + g.genre}>{g.name}</label>
												</li>
											))}
										</ul>
									</div>
								</div>
							)}

							{showCreator && <div className="filter-label font-header-2">{t("Label.Filter.Creator")}</div>}
							<div>
								{showCreator && (
									<ul>
										{(menu.creatorFilters || []).map(c => (
											<li key={c.userId} className="radio top-border font-caption-body">
												<input type="radio" name="radio-creator" id={"radio-creator-" + c.userId} checked={creatorPick === c.userId}
													onChange={() => onFilters({ creatorId: c.userId, creatorName: "" })} />
												<label htmlFor={"radio-creator-" + c.userId}>{c.name}</label>
											</li>
										))}
										<li className="radio top-border font-caption-body">
											<input type="radio" name="radio-creator" id="radio-creator-custom" checked={creatorPick === "custom"} onChange={() => { }} />
											<label htmlFor="radio-creator-custom" className="has-input">
												<input className="form-control input-field username-input font-caption-body" type="text" name="creatorName" maxLength={20}
													placeholder={t("Label.Username")} value={creatorName} onChange={e => setCreatorName(e.target.value)} />
												<button type="button" className="btn-secondary-xs btn-update-filter" disabled={!creatorName.trim()}
													onClick={() => onFilters({ creatorName: creatorName.trim(), creatorId: 0 })}>{t("Action.Go")}</button>
											</label>
										</li>
									</ul>
								)}
							</div>

							<div className="filter-label font-header-2">{t("Label.Filter.Price")}</div>
							<div>
								<ul>
									{(menu.priceFilters || []).map(p => (
										<li key={p.currencyType} className="radio top-border font-caption-body">
											<input type="radio" name="radio-price" id={"radio-price-" + p.currencyType} checked={currency === p.currencyType}
												onChange={() => { setCurrency(p.currencyType); if (p.currencyType !== menu.customRobuxFilter) onFilters({ currencyType: p.currencyType, pxMin: null, pxMax: null }); }} />
											{p.currencyType === menu.customRobuxFilter || p.currencyType === menu.robuxFilter ? (
												<label htmlFor={"radio-price-" + p.currencyType} className="has-input">
													<input className="form-control input-field input-number price-input font-caption-body" type="number" pattern="[0-9]*" min="0" name="minPrice"
														placeholder={t("Label.Filter.PriceMin")} value={pxMin} onFocus={() => setCurrency(p.currencyType)} onChange={e => setPxMin(e.target.value)} />
													<input className="form-control input-field input-number price-input font-caption-body" type="number" pattern="[0-9]*" min="0" name="maxPrice"
														placeholder={t("Label.Filter.PriceMax")} value={pxMax} onFocus={() => setCurrency(p.currencyType)} onChange={e => setPxMax(e.target.value)} />
													<button type="button" className="btn-secondary-xs btn-update-filter" disabled={currency !== p.currencyType}
														onClick={() => applyPrice(p.currencyType)}>{t("Action.Go")}</button>
												</label>
											) : (
												<label htmlFor={"radio-price-" + p.currencyType}> {p.name} </label>
											)}
										</li>
									))}
								</ul>
							</div>

							<div className="font-header-2 filter-label">{t("Label.Filter.UnavailableItems")}</div>
							<div>
								<ul>
									<li className="radio top-border font-caption-body">
										<input type="radio" name="radio-unavailable" id="radio-unavailable-hide" checked={!query.includeNotForSale} onChange={() => onFilters({ includeNotForSale: false })} />
										<label htmlFor="radio-unavailable-hide">{t("Label.Filter.Hide")}</label>
									</li>
									<li className="radio top-border font-caption-body">
										<input type="radio" name="radio-unavailable" id="radio-unavailable-show" checked={!!query.includeNotForSale} onChange={() => onFilters({ includeNotForSale: true })} />
										<label htmlFor="radio-unavailable-show">{t("Label.Filter.Show")}</label>
									</li>
								</ul>
							</div>
						</div>
					</div>
				</div>
			</form>
		</div>
	);
}
