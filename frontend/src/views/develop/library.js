import React, { useCallback, useEffect, useState } from "react";
import { useHistory, useLocation } from "react-router-dom";
import { apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import { slug } from "../catalog/constants";

import { T, SITE_NAME } from "../../i18n";
export default function LibraryTab() {
	const location = useLocation();
	const history = useHistory();
	const { apiUrl } = useConfigStore();
	const q = new URLSearchParams(location.search);
	const keyword = (q.get("Keyword") || q.get("keyword") || "").trim();
	const category = Number(q.get("Category") || q.get("category")) || 6;
	const [input, setInput] = useState(keyword);
	const [data, setData] = useState(null);
	const [cursors, setCursors] = useState([""]);

	const load = useCallback(c => {
		setData(d => (d ? { ...d, data: null } : null));
		apiCall(apiUrl("catalog", "/v1/library/search?category=" + category + "&limit=30" + (keyword ? "&keyword=" + encodeURIComponent(keyword) : "") + (c ? "&cursor=" + c : "")), { method: "GET" })
			.then(setData).catch(() => setData({ data: [], categories: [] }));
	}, [category, keyword]);

	useEffect(() => {
		document.title = "Library - " + SITE_NAME;
		setInput(keyword);
		setCursors([""]);
		load("");
	}, [category, keyword]);

	const go = (cat, kw) => history.push("/develop/library?CatalogContext=2&Category=" + cat + (kw ? "&Keyword=" + encodeURIComponent(kw) : ""));
	const cats = (data && data.categories) || [];
	const catName = data ? data.categoryName : "";
	const rows = data && data.data;
	const page = cursors.length;

	return (
		<table id="build-page">
			<tbody>
				<tr>
					<td className="menu-area divider-right">
						{cats.map(c => (
							<a key={c.id} href={"/develop/library?CatalogContext=2&Category=" + c.id}
								className={"tab-item" + (c.id === category ? " tab-item-selected" : "")}
								onClick={e => { e.preventDefault(); go(c.id, keyword); }}>{c.name}</a>
						))}
					</td>
					<td className="content-area">
						<div className="library-head">
							<h2 className="header-text">{keyword ? T("Rophix.Develop:Heading.ResultsFor", { keyword: keyword }) : catName}</h2>
							<form className="library-search" onSubmit={e => { e.preventDefault(); go(category, input.trim()); }}>
								<input className="text-box" placeholder={T("Rophix.Develop:Label.SearchCategory", { category: catName || T("CommonUI.Features:Label.Library") })} value={input} onChange={e => setInput(e.target.value)} />
								<button type="submit">{T("CommonUI.Controls:Action.Search")}</button>
							</form>
						</div>
						{!rows && <div className="build-loading-container"><span className="spinner spinner-default" /></div>}
						{rows && rows.length === 0 && (
							<div className="develop-empty">{keyword ? T("Rophix.Develop:Message.NoResultsIn", { keyword: keyword, category: catName }) : T("Rophix.Develop:Message.LibraryEmpty", { items: (catName || T("Rophix.Develop:Label.Plural.Items")).toLowerCase() })}</div>
						)}
						{rows && rows.length > 0 && (
							<div className="library-grid">
								{rows.map(a => (
									<div key={a.id} className={"library-card" + (category === 9 ? " audio-card" : "")}>
										<a href={"/library/" + a.id + "/" + slug(a.name)} className="library-thumb"><Thumb kind="asset" id={a.id} size="150x150" alt={a.name} /></a>
										<a href={"/library/" + a.id + "/" + slug(a.name)} className="library-name" title={a.name}>{a.name}</a>
										<div className="library-by">{T("Rophix.Develop:Label.Creator")} <a href={"/users/" + a.creatorTargetId + "/profile"}>{a.creatorName}</a></div>
									</div>
								))}
							</div>
						)}
						{data && (page > 1 || data.nextPageCursor) && (
							<div className="library-pager">
								<a href="#" className="btn-control btn-control-small" onClick={e => { e.preventDefault(); if (page < 2) return; const c = cursors.slice(0, -1); setCursors(c); load(c[c.length - 1]); }}>{T("CommonUI.Controls:Label.Previous")}</a>
								<span>{T("CommonUI.Controls:Label.CurrentPage", { currentPage: page })}</span>
								<a href="#" className="btn-control btn-control-small" onClick={e => { e.preventDefault(); if (!data.nextPageCursor) return; setCursors(cursors.concat(data.nextPageCursor)); load(data.nextPageCursor); }}>{T("CommonUI.Controls:Action.Next")}</a>
							</div>
						)}
					</td>
				</tr>
			</tbody>
		</table>
	);
}
