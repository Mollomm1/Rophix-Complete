import React, { useCallback, useEffect, useRef, useState } from "react";
import { apiCall, useAuthStore } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import { slug } from "../catalog/constants";
import { gameUrl } from "../games/shared";

import { T } from "../../i18n";
const COST = 100;
const n = v => Number(v || 0).toLocaleString("en-US");
const date = s => { const d = new Date(s); return isNaN(d) ? "" : (d.getMonth() + 1) + "/" + d.getDate() + "/" + d.getFullYear(); };

function CreateBadgeForm({ games, onDone }) {
	const { apiUrl } = useConfigStore();
	const { refresh } = useAuthStore();
	const fileRef = useRef(null);
	const [game, setGame] = useState(games[0] ? String(games[0].id) : "");
	const [name, setName] = useState("");
	const [desc, setDesc] = useState("");
	const [busy, setBusy] = useState(false);
	const [result, setResult] = useState(null);

	async function create(e) {
		e.preventDefault();
		if (busy) return;
		const file = fileRef.current && fileRef.current.files[0];
		if (!game) return setResult({ ok: false, text: T("Rophix.Develop:Label.PickAGame") });
		if (!file) return setResult({ ok: false, text: T("Rophix.Develop:Label.PleaseChooseAnImage") });
		if (!name.trim()) return setResult({ ok: false, text: T("Rophix.Develop:Label.NameIsRequired") });
		const form = new FormData();
		form.append("request.name", name.trim());
		form.append("request.description", desc);
		form.append("request.paymentSourceType", "1");
		form.append("request.expectedCost", String(COST));
		form.append("request.files", file);
		setBusy(true);
		setResult(null);
		try {
			const res = await fetch(apiUrl("badges", "/v1/universes/" + game + "/badges"), { method: "POST", credentials: "include", body: form });
			const body = await res.json().catch(() => null);
			if (!res.ok) setResult({ ok: false, text: (body && body.errors && body.errors[0] && body.errors[0].message) || T("Rophix.Develop:Label.BadgeCreationFailed") });
			else {
				setResult({ ok: true, text: T("Rophix.Develop:Response.Created", { name: name.trim() }) });
				setName(""); setDesc("");
				fileRef.current.value = "";
				refresh && refresh();
				onDone && onDone();
			}
		} catch (err) {
			setResult({ ok: false, text: T("Rophix.Develop:Label.BadgeCreationFailed") });
		}
		setBusy(false);
	}

	return (
		<div id="upload-iframe" className="develop-upload">
			<form id="upload-form" onSubmit={create}>
				<div id="container">
					<h3>{T("Rophix.Develop:Label.CreateABadge")}</h3>
					<div id="upload-form-container">
						<div className="form-row">
							<label htmlFor="badge-game">{T("Rophix.Develop:Label.Game")}</label>
							<select id="badge-game" className="text-box text-box-medium" value={game} onChange={e => setGame(e.target.value)}>
								{games.map(g => <option key={g.id} value={g.id}>{g.name}</option>)}
							</select>
						</div>
						<div className="form-row">
							<label htmlFor="file">{T("Rophix.Develop:Label.FindYourImage")}</label>
							<input id="file" type="file" accept=".png,.jpg,.jpeg,.bmp" ref={fileRef} />
						</div>
						<div className="form-row">
							<label htmlFor="name">{T("Feature.AccountSettings:Label.AgedUpDisplayName")}</label>
							<input id="name" type="text" className="text-box text-box-medium" maxLength={50} value={name} onChange={e => setName(e.target.value)} />
						</div>
						<div className="form-row">
							<label htmlFor="badge-desc">{T("Rophix.Develop:Label.Description")}</label>
							<textarea id="badge-desc" className="text-box text-box-medium badge-description" maxLength={1000} rows={4} value={desc} onChange={e => setDesc(e.target.value)} />
						</div>
						<div className="form-row submit-buttons">
							<button id="upload-button" type="submit" className="btn-medium btn-primary" disabled={busy}>{T("Rophix.Develop:Label.CreateBadgeFor")} <span className="icon-robux-white-16x16" /> {COST}</button>
							{result && <div id="upload-result" className={result.ok ? "status-confirm" : "status-error"}>{result.text}</div>}
						</div>
					</div>
				</div>
			</form>
		</div>
	);
}

export default function BadgesView({ groupId }) {
	const { apiUrl } = useConfigStore();
	const [games, setGames] = useState(null);
	const [rows, setRows] = useState(null);
	const [busy, setBusy] = useState(0);

	const load = useCallback(async () => {
		setRows(null);
		const u = await apiCall(apiUrl("develop", (groupId ? "/v1/groups/" + groupId + "/universes" : "/v1/user/universes") + "?limit=100"), { method: "GET" }).catch(() => null);
		const gs = (u && u.data) || [];
		setGames(gs);
		let out = [];
		for (const g of gs) {
			const r = await apiCall(apiUrl("badges", "/v1/universes/" + g.id + "/badges?limit=100&sortOrder=Desc"), { method: "GET" }).catch(() => null);
			out = out.concat(((r && r.data) || []).map(b => ({ ...b, game: g })));
		}
		out.sort((a, b) => b.id - a.id);
		setRows(out);
	}, [groupId, apiUrl]);
	useEffect(() => { load(); }, [load]);

	async function toggle(b) {
		setBusy(b.id);
		try {
			await apiCall(apiUrl("badges", "/v1/badges/" + b.id), { method: "PATCH", body: JSON.stringify({ enabled: !b.enabled }) });
			setRows(old => old.map(x => (x.id === b.id ? { ...x, enabled: !b.enabled } : x)));
		} catch (e) { /* stays as is */ }
		setBusy(0);
	}

	return (
		<>
			{games && games.length > 0 && <CreateBadgeForm games={games} onDone={load} />}
			<table className="section-header">
				<tbody><tr><td className="content-title"><div><h2 className="header-text">{T("CommonUI.Features:Label.Badges")}</h2><span className="aside-text" /></div></td></tr></tbody>
			</table>
			<div className="items-container">
				{rows === null && <div className="build-loading-container"><div className="buildpage-loading-container"><span className="spinner spinner-default" /></div></div>}
				{rows && rows.length === 0 && <div className="develop-empty">{T(groupId ? "Rophix.Develop:Message.GroupHasNotCreated" : "Rophix.Develop:Message.YouHaveNotCreated", { items: T("Rophix.Develop:Label.Plural.Badges") })}</div>}
				{rows && rows.map(b => (
					<React.Fragment key={b.id}>
						<table className="item-table">
							<tbody>
								<tr>
									<td className="image-col">
										<a href={"/badges/" + b.id + "/" + slug(b.name)} className="item-image"><Thumb kind="badge" id={b.id} size="150x150" alt={b.name} /></a>
									</td>
									<td className="name-col">
										<a className="title" href={"/badges/" + b.id + "/" + slug(b.name)}>{b.name}</a>
										<table className="details-table">
											<tbody>
												<tr><td className="item-date"><span>{T("Rophix.Develop:Label.Game")}</span><a href={gameUrl(b.game.rootPlaceId, b.game.name)}>{b.game.name}</a></td></tr>
												<tr><td className="item-date"><span>{T("Rophix.Develop:Label.Created")}</span>{date(b.created)}</td></tr>
												<tr>
													<td className="activate-cell">
														<a className={b.enabled ? "place-active" : "place-inactive"} href="#" onClick={e => { e.preventDefault(); if (busy !== b.id) toggle(b); }}>{b.enabled ? T("Rophix.Develop:Label.Enabled") : T("Rophix.Develop:Label.Disabled")}</a>
													</td>
												</tr>
											</tbody>
										</table>
									</td>
									<td className="stats-col">
										<div className="totals-label">{T("Rophix.Develop:Label.WonYesterday")} <span>{n(b.statistics && b.statistics.pastDayAwardedCount)}</span></div>
										<div className="totals-label">{T("Rophix.Develop:Label.WonEver")} <span>{n(b.statistics && b.statistics.awardedCount)}</span></div>
									</td>
									<td className="edit-col" />
									<td className="menu-col" />
								</tr>
							</tbody>
						</table>
						<div className="separator" />
					</React.Fragment>
				))}
			</div>
		</>
	);
}
