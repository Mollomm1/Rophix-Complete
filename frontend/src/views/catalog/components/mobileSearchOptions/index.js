import React, { useState } from "react";
import { t } from "../../constants";

export default function MobileSearchOptions({ menu, query, onApply, onCancel }) {
	const [tab, setTab] = useState("category");
	const [open, setOpen] = useState(query.category);
	const [d, setD] = useState({
		category: query.category,
		subcategory: query.subcategory,
		currencyType: query.currencyType || 0,
		pxMin: query.pxMin == null ? "" : query.pxMin,
		pxMax: query.pxMax == null ? "" : query.pxMax,
		creatorId: query.creatorId || 0,
		creatorName: query.creatorName || "",
		genres: query.genres || [],
		includeNotForSale: !!query.includeNotForSale,
		sortType: query.sortType || 0,
		sortAggregation: query.sortAggregation || 5
	});
	const set = patch => setD(o => ({ ...o, ...patch }));

	const cats = (menu.categories || []).filter(c => c.categoryId !== 15);
	const cur = cats.find(c => c.categoryId === d.category);
	const subName = cur && d.subcategory != null && ((cur.subcategories || []).find(s => s.subcategoryId === d.subcategory) || {});
	const showCreator = (menu.categoriesWithCreator || []).indexOf(d.category) !== -1;
	const creatorPick = d.creatorName ? "custom" : d.creatorId;
	const sorts = (menu.sortMenu && menu.sortMenu.sortOptions) || [];
	const aggs = (menu.sortMenu && menu.sortMenu.sortAggregations) || [];
	const sortObj = sorts.find(s => s.sortType === d.sortType);
	const freeOnly = d.currencyType === menu.freeFilter;

	function categoryClick(cat) {
		const subs = cat.subcategories || [];
		setOpen(open === cat.categoryId ? null : cat.categoryId);
		if (!subs.length) set({ category: cat.categoryId, subcategory: null, genres: [] });
	}

	function apply() {
		onApply({
			category: d.category,
			subcategory: d.subcategory,
			currencyType: d.currencyType,
			pxMin: d.pxMin === "" ? null : Number(d.pxMin),
			pxMax: d.pxMax === "" ? null : Number(d.pxMax),
			creatorId: d.creatorName ? 0 : d.creatorId,
			creatorName: d.creatorName.trim(),
			genres: d.genres,
			includeNotForSale: d.includeNotForSale,
			sortType: d.sortType,
			sortAggregation: d.sortAggregation
		});
	}

	const tabLink = (key, label) => (
		<li className={"rbx-tab" + (tab === key ? " active" : "")}>
			<a className="rbx-tab-heading" onClick={() => setTab(key)}><span className="font-header-1">{t(label)}</span></a>
		</li>
	);

	return (
		<div id="mobile-search-options" className="mobile-panel mobile-search-options">
			<form name="forms.searchOptionsForm" className="search-options-form" role="form" noValidate onSubmit={e => { e.preventDefault(); apply(); }}>
				<div className="rbx-tabs-horizontal">
					<ul id="horizontal-tabs" className="nav nav-tabs" role="tablist">
						{tabLink("category", "Label.Filter.Category")}
						{tabLink("filter", "Label.Filter.Filter")}
						{tabLink("sorting", "Label.Filter.Sorting")}
					</ul>
					<div className="tab-content rbx-tab-content">
						<div id="category-tab" className={"section-content tab-pane" + (tab === "category" ? " active" : "")}>
							<ul id="category-panel-group" className="panel-group">
								{cats.map(cat => {
									const subs = cat.subcategories || [];
									const selected = cat.categoryId === d.category;
									return (
										<li key={cat.categoryId} className="panel panel-default">
											<a className={"panel-heading" + (selected ? " font-bold" : "")} role="tab" onClick={() => categoryClick(cat)}>
												{selected && <span className="icon-checkmark-blue selected-icon" />}
												{" "}{cat.categoryId === menu.allCategories ? t("Action.ViewAllItems") : cat.name}{" "}
												{selected && subName && subName.name ? <span>({subName.shortName || subName.name})</span> : null}
												{subs.length > 0 && <span className="icon-down-16x16 arrow-icon" />}
											</a>
											{subs.length > 0 && (
												<div className={"panel-collapse collapse" + (open === cat.categoryId ? " in" : "")} role="tabpanel">
													<ul>
														{subs.map(sub => (
															<li key={sub.subcategoryId} className="radio top-border">
																<input type="radio" name="radio-category" id={"mobile-radio-cat-" + cat.categoryId + "-" + sub.subcategoryId}
																	checked={selected && d.subcategory === sub.subcategoryId}
																	onChange={() => set({ category: cat.categoryId, subcategory: sub.subcategoryId, genres: [] })} />
																<label htmlFor={"mobile-radio-cat-" + cat.categoryId + "-" + sub.subcategoryId}>{sub.name}</label>
															</li>
														))}
													</ul>
												</div>
											)}
										</li>
									);
								})}
							</ul>
						</div>

						<div id="filter-tab" className={"tab-pane" + (tab === "filter" ? " active" : "")}>
							<h4 className="font-header-2">{t("Label.Filter.Price")}</h4>
							<div className="section-content">
								<ul>
									{(menu.priceFilters || []).map(p => (
										<li key={p.currencyType} className="radio top-border">
											<input type="radio" name="radio-price" id={"mobile-radio-price-" + p.currencyType} checked={d.currencyType === p.currencyType}
												onChange={() => set({ currencyType: p.currencyType })} />
											{p.currencyType === menu.customRobuxFilter || p.currencyType === menu.robuxFilter ? (
												<label htmlFor={"mobile-radio-price-" + p.currencyType} className="has-input">
													<input className="form-control input-field input-number price-input" type="number" pattern="[0-9]*" min="0"
														placeholder={t("Label.Filter.PriceMin")} value={d.pxMin} onFocus={() => set({ currencyType: p.currencyType })} onChange={e => set({ pxMin: e.target.value })} />
													<input className="form-control input-field input-number price-input" type="number" pattern="[0-9]*" min="0"
														placeholder={t("Label.Filter.PriceMax")} value={d.pxMax} onFocus={() => set({ currencyType: p.currencyType })} onChange={e => set({ pxMax: e.target.value })} />
												</label>
											) : (
												<label htmlFor={"mobile-radio-price-" + p.currencyType}>{p.name}</label>
											)}
										</li>
									))}
								</ul>
							</div>

							{showCreator && <div className="font-header-2">{t("Label.Filter.Creator")}</div>}
							{showCreator && (
								<div className="section-content">
									<ul>
										{(menu.creatorFilters || []).map(c => (
											<li key={c.userId} className="radio top-border">
												<input type="radio" name="radio-creator" id={"mobile-radio-creator-" + c.userId} checked={creatorPick === c.userId}
													onChange={() => set({ creatorId: c.userId, creatorName: "" })} />
												<label htmlFor={"mobile-radio-creator-" + c.userId}>{c.name}</label>
											</li>
										))}
										<li className="radio top-border">
											<input type="radio" name="radio-creator" id="mobile-radio-creator-custom" checked={creatorPick === "custom"} onChange={() => { }} />
											<label htmlFor="mobile-radio-creator-custom" className="has-input">
												<input className="form-control input-field username-input" type="text" maxLength={20} placeholder={t("Label.Username")}
													value={d.creatorName} onChange={e => set({ creatorName: e.target.value })} />
											</label>
										</li>
									</ul>
								</div>
							)}

							{menu.genres && menu.genres.length > 0 && (
								<div>
									<div className="text-label">{t("Label.Filter.Genre")}</div>
									<div className="section-content">
										<ul>
											{menu.genres.map(g => (
												<li key={g.genre} className="checkbox top-border">
													<input id={"mobile-genre-" + g.genre} type="checkbox" checked={d.genres.indexOf(g.genre) !== -1}
														onChange={() => set({ genres: d.genres.indexOf(g.genre) === -1 ? d.genres.concat([g.genre]) : d.genres.filter(x => x !== g.genre) })} />
													<label htmlFor={"mobile-genre-" + g.genre}>{g.name}</label>
												</li>
											))}
										</ul>
									</div>
								</div>
							)}

							<div className="font-header-2">{t("Label.Filter.UnavailableItems")}</div>
							<div className="section-content">
								<ul>
									<li className="radio top-border">
										<input type="radio" name="radio-unavailable" id="mobile-radio-unavailable-hide" checked={!d.includeNotForSale} onChange={() => set({ includeNotForSale: false })} />
										<label htmlFor="mobile-radio-unavailable-hide">{t("Label.Filter.Hide")}</label>
									</li>
									<li className="radio top-border">
										<input type="radio" name="radio-unavailable" id="mobile-radio-unavailable-show" checked={d.includeNotForSale} onChange={() => set({ includeNotForSale: true })} />
										<label htmlFor="mobile-radio-unavailable-show">{t("Label.Filter.Show")}</label>
									</li>
								</ul>
							</div>
						</div>

						<div id="sorting-tab" className={"tab-pane" + (tab === "sorting" ? " active" : "")}>
							<div className="section-content">
								<ul>
									{sorts.filter(s => !(s.isPriceRelated && freeOnly)).map(s => (
										<li key={s.sortType} className="radio top-border">
											<input type="radio" name="radio-sort" id={"radio-sort-" + s.sortType} checked={d.sortType === s.sortType} onChange={() => set({ sortType: s.sortType })} />
											<label htmlFor={"radio-sort-" + s.sortType}>{s.name}</label>
										</li>
									))}
								</ul>
							</div>
							{sortObj && sortObj.hasSubMenu && (
								<div>
									<div className="text-label">{t("Label.Filter.ByTime")}</div>
									<div className="section-content">
										<ul>
											{aggs.map(a => (
												<li key={a.sortAggregation} className="radio top-border">
													<input type="radio" name="radio-sub-sort" id={"radio-sub-sort-" + a.sortAggregation} checked={d.sortAggregation === a.sortAggregation}
														onChange={() => set({ sortAggregation: a.sortAggregation })} />
													<label htmlFor={"radio-sub-sort-" + a.sortAggregation}>{a.name}</label>
												</li>
											))}
										</ul>
									</div>
								</div>
							)}
						</div>
					</div>
				</div>
				<div className="button-container">
					<button id="cancel-button" type="button" className="btn-control-lg" onClick={onCancel}>{t("Action.Filter.Cancel")}</button>
					<button type="submit" className="btn-primary-lg apply-button">{t("Action.Filter.Apply")}</button>
				</div>
			</form>
		</div>
	);
}
