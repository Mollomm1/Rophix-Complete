import React, { useCallback, useEffect, useRef, useState } from "react";
import { apiCall, useAuthStore } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import { gameUrl } from "../games/shared";

import { T } from "../../i18n";

const n = v => Number(v || 0).toLocaleString("en-US");
const ctr = (c, i) => (i ? (c / i * 100).toFixed(2) : "0.00") + "%";

function left(end) {
	const ms = new Date(end) - Date.now();
	if (ms <= 0) return "";
	const h = Math.floor(ms / 36e5), m = Math.floor(ms % 36e5 / 6e4);
	return h > 0 ? h + "h " + m + "m left" : m + "m left";
}

function errText(e, fallback) {
	return (e && e.errors && e.errors[0] && e.errors[0].message) || (e && e.message) || fallback;
}

function BidForm({ minBid, busy, onRun, label }) {
	const [bid, setBid] = useState("");
	return (
		<span className="ad-bid-form">
			<span className="icon-robux-16x16" />
			<input className="text-box text-box-small ad-bid-input" type="text" inputMode="numeric" placeholder={String(minBid)} value={bid}
				onChange={e => setBid(e.target.value.replace(/[^0-9]/g, ""))} />
			<button type="button" className="btn-small btn-primary" disabled={busy || !bid || Number(bid) < minBid} onClick={() => onRun(Number(bid), () => setBid(""))}>{label || T("Rophix.Develop:Action.Run")}</button>
		</span>
	);
}

function Header({ title }) {
	return (
		<table className="section-header">
			<tbody><tr><td className="content-title"><div><h2 className="header-text">{title}</h2><span className="aside-text" /></div></td></tr></tbody>
		</table>
	);
}

export function UserAdsView() {
	const { apiUrl } = useConfigStore();
	const { refresh } = useAuthStore();
	const [rows, setRows] = useState(null);
	const [minBid, setMinBid] = useState(1);
	const [busy, setBusy] = useState(0);
	const [msg, setMsg] = useState(null);

	const load = useCallback(() => {
		apiCall(apiUrl("games", "/v1/user-ads"), { method: "GET" })
			.then(r => { setRows(r.data || []); setMinBid(r.minBid || 1); })
			.catch(() => setRows([]));
	}, [apiUrl]);
	useEffect(() => { load(); }, [load]);

	async function run(ad, bid, reset) {
		setBusy(ad.id); setMsg(null);
		try {
			await apiCall(apiUrl("games", "/v1/user-ads/" + ad.id + "/run"), { method: "POST", body: JSON.stringify({ bid }) });
			reset();
			setMsg({ ok: true, id: ad.id, text: T("Rophix.Develop:Label.YourAdIsRunningForThe") });
			refresh && refresh();
			load();
		} catch (e) { setMsg({ ok: false, id: ad.id, text: errText(e, T("Rophix.Develop:Label.TheBidCouldNotBeProcessed")) }); }
		setBusy(0);
	}

	async function remove(ad) {
		setBusy(ad.id);
		try { await apiCall(apiUrl("games", "/v1/user-ads/" + ad.id + "/delete"), { method: "POST" }); load(); }
		catch (e) { setMsg({ ok: false, id: ad.id, text: errText(e, T("Rophix.Develop:Label.CouldNotDeleteTheAd")) }); }
		setBusy(0);
	}

	return (
		<>
			<Header title={T("Rophix.Develop:Label.UserAds")} />
			<div className="items-container">
				{rows === null && <div className="build-loading-container"><div className="buildpage-loading-container"><span className="spinner spinner-default" /></div></div>}
				{rows && rows.length === 0 && <div className="develop-empty">{T("Rophix.Develop:Label.YouHavenTCreatedAnyAds")}</div>}
				{rows && rows.map(ad => (
					<React.Fragment key={ad.id}>
						<table className="item-table user-ad-row">
							<tbody>
								<tr>
									<td className="image-col">
										<a href={ad.targetUrl} className="item-image user-ad-image" title={ad.targetUrl}><img src={ad.imageUrl} alt={ad.name} /></a>
									</td>
									<td className="name-col">
										<a className="title" href={ad.targetUrl}>{ad.name}</a>
										<table className="details-table">
											<tbody>
												<tr><td className="item-date"><span>{T("Rophix.Develop:Label.Advertising")}</span><a href={ad.targetUrl}>{ad.targetName || ad.targetUrl}</a></td></tr>
												<tr><td className="item-date"><span>{T("Rophix.Develop:Label.Size")}</span>{ad.sizeName} ({ad.width}x{ad.height})</td></tr>
												<tr><td className="item-date"><span>{T("Rophix.Develop:Label.Status")}</span>{ad.moderationStatus === "Declined" ? T("Rophix.Develop:Label.DeclinedByAModerator") : ad.moderationStatus === "Pending" ? T("Rophix.Develop:Label.WaitingForApproval") : ad.isRunning ? T("Rophix.Develop:Label.RunningBid", { time: left(ad.runEnd), bid: n(ad.bid) }) : T("Rophix.Develop:Label.NotRunning")}</td></tr>
												<tr>
													<td className="activate-cell">
														{!ad.isRunning && ad.moderationStatus !== "Pending" && ad.moderationStatus !== "Declined" && <BidForm minBid={minBid} busy={busy === ad.id} onRun={(bid, reset) => run(ad, bid, reset)} />}
														{msg && msg.id === ad.id && <span className={msg.ok ? "status-confirm" : "status-error"}> {msg.text}</span>}
													</td>
												</tr>
											</tbody>
										</table>
									</td>
									<td className="stats-col">
										<div className="totals-label">{T("Rophix.Develop:Label.Clicks")} <span>{n(ad.isRunning ? ad.runClicks : ad.clicks)}</span></div>
										<div className="totals-label">{T("Rophix.Develop:Label.Impressions")} <span>{n(ad.isRunning ? ad.runImpressions : ad.impressions)}</span></div>
										<div className="totals-label">{T("Rophix.Develop:Label.CTR")} <span>{ad.isRunning ? ctr(ad.runClicks, ad.runImpressions) : ctr(ad.clicks, ad.impressions)}</span></div>
										<div className="totals-label">{T("Rophix.Develop:Label.TotalBid")} <span>{n(ad.totalBid)}</span></div>
									</td>
									<td className="edit-col">
										{!ad.isRunning && <a className="row-btn" href="#" onClick={e => { e.preventDefault(); remove(ad); }}>{T("CommonUI.Controls:Action.Delete")}</a>}
									</td>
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

export function SponsoredView() {
	const { apiUrl } = useConfigStore();
	const { refresh } = useAuthStore();
	const [games, setGames] = useState(null);
	const [runs, setRuns] = useState(null);
	const [pick, setPick] = useState("");
	const [busy, setBusy] = useState(0);
	const [msg, setMsg] = useState(null);

	const load = useCallback(() => {
		apiCall(apiUrl("games", "/v1/sponsored-games"), { method: "GET" })
			.then(r => setRuns(r.data || []))
			.catch(() => setRuns([]));
	}, [apiUrl]);
	useEffect(() => {
		load();
		apiCall(apiUrl("develop", "/v1/user/universes?limit=100"), { method: "GET" })
			.then(r => { const g = r.data || []; setGames(g); if (g[0]) setPick(String(g[0].id)); })
			.catch(() => setGames([]));
	}, [load]);

	async function stop(r) {
		setBusy(r.id); setMsg(null);
		try {
			await apiCall(apiUrl("games", "/v1/sponsored-games/" + r.id + "/stop"), { method: "POST" });
			setMsg({ ok: true, id: r.id, text: T("Rophix.Develop:Label.StoppedUnspentRobuxWereReturned") });
			refresh && refresh();
			load();
		} catch (e) { setMsg({ ok: false, id: r.id, text: errText(e, T("Rophix.Develop:Label.CouldNotStopTheAd")) }); }
		setBusy(0);
	}

	const when = d => new Date(d).toLocaleString();

	return (
		<>
			<div id="upload-iframe" className="develop-upload">
				<div id="container">
					<h3>{T("Rophix.Develop:Label.SponsorAnExperience")}</h3>
					<div id="upload-form-container">
						{games && games.length === 0 && <div className="form-row">{T("Rophix.Develop:Label.YouDonTHaveAnyExperiences")}</div>}
						{games && games.length > 0 && (
							<div className="form-row submit-buttons">
								<label htmlFor="sponsor-game">{T("Rophix.Develop:Label.Experience")}</label>
								<select id="sponsor-game" className="text-box text-box-medium" value={pick} onChange={e => setPick(e.target.value)}>
									{games.map(g => <option key={g.id} value={g.id}>{g.name}</option>)}
								</select>
								<a className="btn-medium btn-primary sponsor-create-btn" href={"/sponsored-games/create?universeId=" + pick}>{T("Rophix.Develop:Label.CreateAd")}</a>
							</div>
						)}
					</div>
				</div>
			</div>
			<Header title={T("Rophix.Develop:Label.SponsoredGames")} />
			<div className="items-container">
				{runs === null && <div className="build-loading-container"><div className="buildpage-loading-container"><span className="spinner spinner-default" /></div></div>}
				{runs && runs.length === 0 && <div className="develop-empty">{T("Rophix.Develop:Label.YouHavenTSponsoredAnyGames")}</div>}
				{runs && runs.map(r => (
					<React.Fragment key={r.id}>
						<table className="item-table">
							<tbody>
								<tr>
									<td className="image-col">
										<a href={gameUrl(r.rootPlaceId, r.gameName)} className="item-image"><Thumb kind="gameicon" id={r.universeId} size="150x150" alt={r.gameName} /></a>
									</td>
									<td className="name-col">
										<a className="title" href={gameUrl(r.rootPlaceId, r.gameName)}>{r.name || r.gameName}</a>
										<table className="details-table">
											<tbody>
												<tr><td className="item-date"><span>{T("Rophix.Develop:Label.Experience")}</span>{r.gameName}</td></tr>
												<tr><td className="item-date"><span>{T("Rophix.Develop:Label.Schedule")}</span>{when(r.startTime)} - {when(r.endTime)}</td></tr>
												<tr><td className="item-date"><span>{T("Rophix.Develop:Label.Status")}</span>{r.status}{r.status === "Running" ? ", " + left(r.endTime) : ""}</td></tr>
												{msg && msg.id === r.id && <tr><td><span className={msg.ok ? "status-confirm" : "status-error"}>{msg.text}</span></td></tr>}
											</tbody>
										</table>
									</td>
									<td className="stats-col">
										<div className="totals-label">{T("Rophix.Develop:Label.Impressions")} <span>{n(r.impressions)}</span></div>
										<div className="totals-label">{T("Rophix.Develop:Label.Clicks")} <span>{n(r.clicks)}</span></div>
										<div className="totals-label">{T("Rophix.Develop:Label.CTR")} <span>{ctr(r.clicks, r.impressions)}</span></div>
										<div className="totals-label">{T("Rophix.Develop:Label.Spent")} <span>{n(r.spent)} / {n(r.totalBudget)}</span></div>
									</td>
									<td className="edit-col">
										{(r.status === "Running" || r.status === "Scheduled") && <a className="row-btn" href="#" onClick={e => { e.preventDefault(); if (busy !== r.id) stop(r); }}>{T("CommonUI.Controls:Action.Stop")}</a>}
									</td>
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
