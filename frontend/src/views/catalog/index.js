import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useHistory, useLocation } from "react-router-dom";
import { useConfigStore } from "../../stores/ConfigStore";
import { apiCall } from "../../stores/AuthStore";
import SearchOptions from "./components/searchOptions";
import MobileSearchOptions from "./components/mobileSearchOptions";
import Dropdown from "./components/dropdown";
import ItemCard from "./components/itemCard";

const cardKey = x => (x.itemType === "Bundle" ? "B" : "A") + x.id;
const keyItem = k => ({ itemType: k[0] === "B" ? "Bundle" : "Asset", id: Number(k.slice(1)) });
import Ad from "../../components/common/ad";
import { t, PAGE_SIZE, Q } from "./constants";
import "../../styles/pages/catalog/index.css";

import { T } from "../../i18n";
function num(v) {
	if (v == null || v === "") return null;
	const n = Number(v);
	return isNaN(n) ? null : n;
}

function readQuery(search) {
	const p = new URLSearchParams(search);
	const g = k => p.get(k) || p.get(k.toLowerCase());
	return {
		category: num(g(Q.category)),
		subcategory: num(g(Q.subcategory)),
		keyword: g(Q.keyword) || "",
		sortType: num(g(Q.sortType)) || 0,
		sortAggregation: num(g(Q.sortAggregation)) || 5,
		currencyType: num(g(Q.currencyType)) || 0,
		pxMin: num(g(Q.pxMin)),
		pxMax: num(g(Q.pxMax)),
		creatorName: g(Q.creatorName) || "",
		creatorId: num(g(Q.creatorId)) || 0,
		includeNotForSale: g(Q.includeNotForSale) === "true",
		genres: (g(Q.genres) || "").split(",").map(Number).filter(n => n > 0),
		page: Math.max(1, num(g(Q.page)) || 1)
	};
}

function writeQuery(q) {
	const p = new URLSearchParams();
	const put = (k, v, skip) => { if (v != null && v !== "" && v !== skip) p.set(k, String(v)); };
	put(Q.category, q.category);
	put(Q.subcategory, q.subcategory);
	put(Q.keyword, q.keyword);
	put(Q.sortType, q.sortType, 0);
	put(Q.sortAggregation, q.sortAggregation, 5);
	put(Q.currencyType, q.currencyType, 0);
	put(Q.pxMin, q.pxMin);
	put(Q.pxMax, q.pxMax);
	put(Q.creatorName, q.creatorName);
	put(Q.creatorId, q.creatorId, 0);
	if (q.genres && q.genres.length) p.set(Q.genres, q.genres.join(","));
	if (q.includeNotForSale) p.set(Q.includeNotForSale, "true");
	put(Q.page, q.page, 1);
	const s = p.toString();
	return s ? "?" + s : "";
}

export default function Catalog() {
	const { apiUrl } = useConfigStore();
	const location = useLocation();
	const history = useHistory();
	const query = useMemo(() => readQuery(location.search), [location.search]);

	const [menu, setMenu] = useState(null);
	const [menuError, setMenuError] = useState(false);
	const [ids, setIds] = useState([]);
	const [details, setDetails] = useState({});
	const [loading, setLoading] = useState(true);
	const [error, setError] = useState(false);
	const [hasNext, setHasNext] = useState(false);
	const [keyword, setKeyword] = useState(query.keyword);
	const [catOpen, setCatOpen] = useState(false);
	const [optsOpen, setOptsOpen] = useState(false);
	const phoneQuery = typeof window !== "undefined" && window.matchMedia ? window.matchMedia("(max-width: 767px)") : null;
	const [isPhone, setIsPhone] = useState(!!(phoneQuery && phoneQuery.matches));
	const [loadingMore, setLoadingMore] = useState(false);
	const lastFetch = useRef(null);
	const catRef = useRef(null);

	const api = useCallback((service, path, method, body) => apiCall(apiUrl(service, path), {
		method: method || "GET",
		body: body === undefined ? undefined : JSON.stringify(body)
	}), [apiUrl]);

	useEffect(() => {
		api("catalog", "/v1/search/navigation-menu-items").then(setMenu).catch(() => setMenuError(true));
	}, [api]);

	useEffect(() => { setKeyword(query.keyword); }, [query.keyword]);

	useEffect(() => {
		if (!phoneQuery) return;
		const on = () => setIsPhone(phoneQuery.matches);
		phoneQuery.addEventListener ? phoneQuery.addEventListener("change", on) : phoneQuery.addListener(on);
		return () => { phoneQuery.removeEventListener ? phoneQuery.removeEventListener("change", on) : phoneQuery.removeListener(on); };
	}, []);

	useEffect(() => {
		const main = document.getElementById("container-main");
		if (!main) return;
		main.classList.add("full-screen", "catalog-mode");
		return () => main.classList.remove("full-screen", "catalog-mode");
	}, []);

	useEffect(() => {
		if (!catOpen) return;
		const close = e => { if (catRef.current && !catRef.current.contains(e.target)) setCatOpen(false); };
		document.addEventListener("mousedown", close);
		return () => document.removeEventListener("mousedown", close);
	}, [catOpen]);

	const isSplash = query.category == null && !query.keyword;
	const category = query.category == null ? (query.keyword ? 1 : 0) : query.category;

	useEffect(() => {
		let dead = false;
		async function run() {
			setLoading(true);
			setError(false);
			try {
				const p = new URLSearchParams();
				p.set("category", category);
				if (query.subcategory != null) p.set("subcategory", query.subcategory);
				if (query.keyword) p.set("keyword", query.keyword);
				p.set("sortType", query.sortType);
				p.set("sortAggregation", query.sortAggregation);
				if (query.currencyType) p.set("currencyType", query.currencyType);
				if (query.pxMin != null) p.set("pxMin", query.pxMin);
				if (query.pxMax != null) p.set("pxMax", query.pxMax);
				if (query.creatorName) p.set("creatorName", query.creatorName);
				if (query.creatorId) p.set("creatorTargetId", query.creatorId);
				if (query.genres.length) p.set("genres", query.genres.join(","));
				if (query.includeNotForSale) p.set("includeNotForSale", "true");
				p.set("limit", PAGE_SIZE);
				if (query.page > 1) p.set("cursor", (query.page - 1) * PAGE_SIZE); // cursor is an offset
				let r = await api("catalog", "/v1/search/items?" + p.toString());
				if (dead) return;
				if (isSplash && (!r.data || !r.data.length)) {
					p.set("category", 1);
					r = await api("catalog", "/v1/search/items?" + p.toString());
					if (dead) return;
				}
				const list = (r.data || []).map(cardKey);
				lastFetch.current = { params: p.toString(), page: query.page };
				setIds(list);
				setHasNext(!!r.nextPageCursor);
				setLoading(false);
				if (!list.length) return;
				const d = await api("catalog", "/v1/catalog/items/details", "POST", { items: list.map(keyItem) });
				if (dead) return;
				const map = {};
				(d.data || []).forEach(x => { map[cardKey(x)] = x; });
				setDetails(map);
			} catch (e) {
				if (!dead) { setError(true); setLoading(false); setIds([]); }
			}
		}
		run();
		return () => { dead = true; };
	}, [api, location.search]);

	const loadMore = useCallback(async () => {
		const lf = lastFetch.current;
		if (!lf || loadingMore) return;
		setLoadingMore(true);
		try {
			const p = new URLSearchParams(lf.params);
			p.set("cursor", lf.page * PAGE_SIZE);
			const r = await api("catalog", "/v1/search/items?" + p.toString());
			const list = (r.data || []).map(cardKey);
			lastFetch.current = { params: lf.params, page: lf.page + 1 };
			setIds(old => old.concat(list.filter(id => old.indexOf(id) === -1)));
			setHasNext(!!r.nextPageCursor);
			if (list.length) {
				const d = await api("catalog", "/v1/catalog/items/details", "POST", { items: list.map(keyItem) });
				setDetails(old => { const m = { ...old }; (d.data || []).forEach(x => { m[cardKey(x)] = x; }); return m; });
			}
		} catch (e) { setHasNext(false); }
		finally { setLoadingMore(false); }
	}, [api, loadingMore]);

	useEffect(() => {
		if (!isPhone || !hasNext || loading || optsOpen) return;
		const check = () => {
			if (window.innerHeight + window.scrollY >= document.documentElement.scrollHeight - 400) loadMore();
		};
		window.addEventListener("scroll", check, { passive: true });
		check();
		return () => window.removeEventListener("scroll", check);
	}, [isPhone, hasNext, loading, optsOpen, loadMore, ids.length]);

	function go(patch) {
		history.push("/catalog" + writeQuery({ ...query, page: 1, ...patch }));
	}

	function onCategory(cat, sub) {
		go({ category: cat.categoryId, subcategory: sub ? sub.subcategoryId : null, genres: [] });
	}

	function onSearch(e) {
		if (e) e.preventDefault();
		go({ keyword: keyword.trim(), category: query.category == null ? 1 : query.category });
	}

	const catObj = menu && (menu.categories || []).find(c => c.categoryId === category);
	const subObj = catObj && query.subcategory != null && (catObj.subcategories || []).find(s => s.subcategoryId === query.subcategory);
	const isDefaultSub = !subObj || (catObj.subcategories[0] && subObj.subcategoryId === catObj.subcategories[0].subcategoryId);
	const sortOpt = menu && menu.sortMenu.sortOptions.find(s => s.sortType === query.sortType);
	const aggOpt = menu && menu.sortMenu.sortAggregations.find(s => s.sortAggregation === query.sortAggregation);
	const searchable = menu ? (menu.categories || []).filter(c => c.isSearchable).sort((a, b) => a.orderIndex - b.orderIndex) : [];
	const freeOnly = menu && query.currencyType === menu.freeFilter;
	const customPrice = menu && query.currencyType === menu.customRobuxFilter && (query.pxMin != null || query.pxMax != null);

	return (
		<div className="catalog-page">
			<div id="Leaderboard-Abp" className="abp leaderboard-abp">
				<Ad slot={1} title="Roblox_Catalog_Top_728x90" name="Roblox_Catalog_Top_728x90" adSlot="Roblox_Catalog_Top_728x90" />
			</div>
			<div className="catalog-container">
				<div id="catalog-container">
					<div>
						<div className="alert-system-feedback">
							<div className="alert alert-warning">
								<span className="alert-content">{t("Response.Error.Filter")}</span>
								<span className="icon-close-white" />
							</div>
						</div>
						<div id="catalog-content" className="clearfix catalog-content catalog-full-screen">
							<div id="main-view" style={optsOpen ? { display: "none" } : undefined}>
								<div className="search-bars">
									<h1 className="heading"><a href="/catalog">{t("Heading.AvatarShop")}</a></h1>
									<a className="btn-growth-md buy-robux" href="/upgrades/robux?ctx=catalogNew">{t("Action.BuyRobux")}</a>
									<div>
										<div className="mobile-search-container">
											<div className="search-bar">
												<button id="search-options-button" type="button" className="btn-generic-menu-black-md mobile-menu-button" onClick={() => setOptsOpen(true)}>
													<span className="icon-menu-black" />
												</button>
												<form name="forms.keywordForm" className="form-horizontal search-form" onSubmit={onSearch}>
													<div className="form-group">
														<div className="input-group">
															<input className="form-control input-field" placeholder={t("Label.SearchField")} type="text" maxLength={50}
																value={keyword} onChange={e => setKeyword(e.target.value)} />
															<div className="input-group-btn">
																<button className="input-addon-btn" type="submit"><span className="icon-search" /></button>
															</div>
														</div>
													</div>
												</form>
											</div>
										</div>
									</div>
									<div className="clearfix">
										<div>
											<form className="search-container" onSubmit={onSearch}>
												<div className="input-group">
													<input className="form-control input-field search-input" placeholder={t("Label.SearchField")} maxLength={50}
														value={keyword} onChange={e => setKeyword(e.target.value)} />
													<div ref={catRef} className={"input-group-btn" + (catOpen ? " open" : "")}>
														<button type="button" className="input-dropdown-btn category-options" aria-haspopup="true" aria-expanded={catOpen} onClick={() => setCatOpen(!catOpen)}>
															<span className="text-overflow rbx-selection-label">{catObj ? catObj.name : T("Feature.Catalog:LabelAllCategories")}</span>
															<span className="icon-down-16x16" />
														</button>
														<ul className="dropdown-menu">
															{searchable.map(c => (
																<li key={c.categoryId}>
																	<a onClick={() => { setCatOpen(false); go({ category: c.categoryId, subcategory: null, keyword: keyword.trim() }); }}>{c.name}</a>
																</li>
															))}
														</ul>
														<button className="input-addon-btn" type="submit"><span className="icon-search" /></button>
													</div>
												</div>
											</form>
										</div>
									</div>
								</div>

								<div>
									<div className="catalog-results">
										{isSplash && (
											<h3 className="featured-items-heading">
												<span className="line-height">{T("Feature.Catalog:Label.FeaturedItemsOnRoblox", { roblox: <span className="text-roblox">{T("Feature.Catalog:LabelRoblox")}</span> })}</span>
												<a className="btn-growth-md buy-robux" href="/upgrades/robux?ctx=catalogNew">{t("Action.BuyRobux")}</a>
											</h3>
										)}
										{!isSplash && (
											<div>
												<div>
													<div className="breadcrumbs">
														<ul className="breadcrumb-container">
															<li><a className="text-link breadcrumb-link" onClick={() => go({ subcategory: null, genres: [] })}>{catObj ? catObj.name : ""}</a></li>
															{!isDefaultSub && (
																<li><span className="icon-right-16x16" /> <a className="text-link breadcrumb-link">{subObj.name}</a></li>
															)}
															{(freeOnly || customPrice || query.creatorName) && <li><span className="icon-right-16x16" /></li>}
															{query.creatorName && (
																<li className="breadcrumb-filter" onClick={() => go({ creatorName: "" })}>
																	<span className="breadcrumb-filter-name">{query.creatorName}</span>
																</li>
															)}
															{(freeOnly || customPrice) && (
																<li className="breadcrumb-filter" onClick={() => go({ currencyType: 0, pxMin: null, pxMax: null })}>
																	{freeOnly && <span className="breadcrumb-filter-name">{t("Label.BreadCrumb.Free")}</span>}
																	{customPrice && (
																		<span className="breadcrumb-filter-name">
																			{query.pxMin != null && query.pxMax == null && <span><span className="icon-robux-gray-16x16" /> <span>{t("Label.BreadCrumb.PriceAbove", { price: query.pxMin })}</span></span>}
																			{query.pxMin != null && query.pxMax != null && <span><span className="icon-robux-gray-16x16" /> {query.pxMin} - <span className="icon-robux-gray-16x16" /> {query.pxMax}</span>}
																			{query.pxMin == null && query.pxMax != null && <span><span className="icon-robux-gray-16x16" /> <span>{t("Label.BreadCrumb.PriceBelow", { price: query.pxMax })}</span></span>}
																		</span>
																	)}
																</li>
															)}
															{query.keyword && (
																<li><span className="icon-right-16x16" /> <a className="text-link breadcrumb-link" onClick={() => go({ keyword: "" })}>{query.keyword}</a></li>
															)}
														</ul>
														{menu && (
															<div className="sort-menus">
																<Dropdown
																	className="sort-dropdown"
																	label={sortOpt ? sortOpt.name : ""}
																	items={menu.sortMenu.sortOptions.filter(s => !(s.isPriceRelated && freeOnly)).map(s => ({ key: s.sortType, label: s.name, s }))}
																	onPick={it => go({ sortType: it.s.sortType })}
																/>
																{sortOpt && sortOpt.hasSubMenu && (
																	<Dropdown
																		className="subsort-dropdown"
																		label={aggOpt ? aggOpt.name : ""}
																		items={menu.sortMenu.sortAggregations.map(s => ({ key: s.sortAggregation, label: s.name, s }))}
																		onPick={it => go({ sortAggregation: it.s.sortAggregation })}
																	/>
																)}
															</div>
														)}
													</div>
												</div>
											</div>
										)}

										<div id="results" className="results-container">
											{!loading && !error && ids.length === 0 && <div className="section-content-off">{t("Response.NoItemsFound")}</div>}
											{!loading && error && <div className="section-content-off">{t("Response.TemporarilyUnavailable")}</div>}
											<ul className={"hlist item-cards-stackable" + (loading ? " faded" : "")}>
												{ids.map(k => <ItemCard key={k} id={Number(k.slice(1))} bundle={k[0] === "B"} item={details[k]} />)}
											</ul>
											{(loading || loadingMore) && <div className="spinner spinner-sm" />}
										</div>

										{isSplash && !isPhone && !loading && ids.length > 0 && (
											<button className="btn-control-md btn-full-width view-all" onClick={() => go({ category: 0, subcategory: 0 })}>
												{t("Label.AllFeaturedItems")}
											</button>
										)}

										{!isSplash && !isPhone && (
											<div className="pager-holder">
												<ul className="pager">
													<li className={"pager-prev" + (query.page > 1 ? "" : " disabled")}>
														<a onClick={() => query.page > 1 && history.push("/catalog" + writeQuery({ ...query, page: query.page - 1 }))}><span className="icon-back" /></a>
													</li>
													<li><span>{T("CommonUI.Controls:Label.CurrentPage", { currentPage: query.page })}</span></li>
													<li className={"pager-next" + (hasNext ? "" : " disabled")}>
														<a onClick={() => hasNext && history.push("/catalog" + writeQuery({ ...query, page: query.page + 1 }))}><span className="icon-next" /></a>
													</li>
												</ul>
											</div>
										)}
									</div>
								</div>
							</div>

							<div>
								{optsOpen && menu && (
									<MobileSearchOptions
										menu={menu}
										query={{ ...query, category }}
										onApply={patch => { setOptsOpen(false); go(patch); }}
										onCancel={() => setOptsOpen(false)}
									/>
								)}
								{menuError && <div className="search-options"><div className="section-content-off">{t("Response.GenericError")}</div></div>}
								{menu && (
									<SearchOptions
										menu={menu}
										query={{ ...query, category }}
										onCategory={onCategory}
										onFilters={patch => go(patch)}
									/>
								)}
							</div>
						</div>
					</div>
				</div>
			</div>
		</div>
	);
}
