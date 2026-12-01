import React, { useEffect, useState } from "react";
import { useLocation } from "react-router-dom";
import { apiCall, useAuthStore } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import "../../styles/pages/userAds.css";

import { T, formatDate, formatTime, SITE_NAME } from "../../i18n";

const AGES = [{ id: "Under13", label: "<13" }, { id: "13Plus", label: "13+" }];
const DEVICES = ["Phone", "Computer", "Tablet", "Console"];
const pad = n => (n < 10 ? "0" : "") + n;
const local = d => d.getFullYear() + "-" + pad(d.getMonth() + 1) + "-" + pad(d.getDate()) + "T" + pad(d.getHours()) + ":" + pad(d.getMinutes());
function stamp(d) {
	return formatDate(d, { month: "2-digit", day: "2-digit", year: "numeric" }) + ", " + formatTime(d, { hour: "2-digit", minute: "2-digit" });
}
function parse(v) {
	const m = /^(\d{4})-(\d{2})-(\d{2})[T ](\d{2}):(\d{2})/.exec(v || "");
	const d = m ? new Date(+m[1], +m[2] - 1, +m[3], +m[4], +m[5]) : new Date(v);
	return isNaN(d) ? null : d;
}

const EXAMPLES = [{ up: 8, playing: 45 }, { up: 2, playing: 79 }, null, { up: 5, playing: 90 }, { up: 8, playing: 82 }, { up: 2, playing: 21 }];

export default function SponsorGame() {
	const { apiUrl } = useConfigStore();
	const { refresh } = useAuthStore();
	const universeId = Number(new URLSearchParams(useLocation().search).get("universeId")) || 0;
	const now = new Date();
	const [game, setGame] = useState(null);
	const [loadErr, setLoadErr] = useState("");
	const [step, setStep] = useState(1);
	const [name, setName] = useState("");
	const [gender, setGender] = useState("Any");
	const [ages, setAges] = useState(["Under13", "13Plus"]);
	const [devices, setDevices] = useState(["Phone", "Computer", "Tablet"]);
	const [start, setStart] = useState(local(now));
	const [end, setEnd] = useState(local(new Date(now.getTime() + 864e5)));
	const [daily, setDaily] = useState("");
	const [busy, setBusy] = useState(false);
	const [error, setError] = useState("");

	useEffect(() => { document.title = "Sponsored Experience Ad Creation - " + SITE_NAME; }, []);
	useEffect(() => {
		if (!universeId) { setLoadErr(T("Rophix.Develop:Label.PickAnExperienceToSponsor")); return; }
		apiCall(apiUrl("games", "/v1/sponsored-games/eligibility/" + universeId), { method: "GET" })
			.then(setGame).catch(e => setLoadErr((e && e.message) || T("Rophix.Develop:Label.CouldNotLoadTheExperience")));
	}, [universeId]);

	const toggle = (list, set, v) => set(list.indexOf(v) === -1 ? list.concat(v) : list.filter(x => x !== v));
	const s = parse(start), e = parse(end);
	const days = s && e && e > s ? Math.ceil((e - s) / 864e5) : 0;
	const dailyN = Number(daily) || 0;
	const total = dailyN * days;
	const targeting = [gender === "Any" ? T("Rophix.Develop:Label.AnyGender") : gender].concat(AGES.filter(a => ages.indexOf(a.id) !== -1).map(a => a.label), DEVICES.filter(d => devices.indexOf(d) !== -1)).join(", ");

	function review() {
		setError("");
		if (!name.trim()) return setError(T("Rophix.Develop:Label.NameYourAd2"));
		if (!ages.length) return setError(T("Rophix.Develop:Label.PickAtLeastOneAgeGroup"));
		if (!devices.length) return setError(T("Rophix.Develop:Label.PickAtLeastOneDevice"));
		if (!s || !e || e <= s) return setError(T("Rophix.Develop:Label.TheEndTimeHasToBe"));
		if (dailyN < 1) return setError(T("Rophix.Develop:Label.EnterADailyBudget"));
		setStep(2);
	}

	async function run() {
		setBusy(true);
		setError("");
		try {
			await apiCall(apiUrl("games", "/v1/sponsored-games"), {
				method: "POST",
				body: JSON.stringify({ universeId, name: name.trim(), gender, ages, devices, startTime: s.toISOString(), endTime: e.toISOString(), dailyBudget: dailyN })
			});
			refresh && refresh();
			window.location.href = "/develop/creations?View=sponsored";
		} catch (err) {
			setError((err && err.message) || T("Rophix.Develop:Label.TheAdCouldNotBeProcessed"));
			setBusy(false);
		}
	}

	if (loadErr) return <div className="sponsor-create"><h1>{T("Rophix.Develop:Label.SponsoredExperienceAdCreation")}</h1><p className="text-error">{loadErr}</p></div>;
	if (!game) return <div className="sponsor-create"><span className="spinner spinner-default" /></div>;

	return (
		<div className="sponsor-create">
			<h1>{T("Rophix.Develop:Label.SponsoredExperienceAdCreation")}</h1>
			{step === 1 && (
				<div className="sp-form">
					<div className="sp-field">
						<label className="ua-label" htmlFor="sp-name">{T("Rophix.Develop:Label.AdName")}</label>
						<input id="sp-name" className="form-control input-field" maxLength={50} value={name} onChange={ev => setName(ev.target.value)} />
					</div>
					<div className="sp-field">
						<div className="ua-label">{T("Feature.VIPServer:Label.Game")}</div>
						<div className="sp-game">{game.name}</div>
					</div>
					<h2>{T("Rophix.Develop:Label.Targeting")}</h2>
					<div className="sp-field">
						<div className="ua-label">{T("Authentication.SignUp:Label.Gender")}</div>
						{["Any", "Male", "Female"].map(g => (
							<span key={g} className="radio sp-inline"><input type="radio" id={"sp-g-" + g} name="sp-gender" checked={gender === g} onChange={() => setGender(g)} /><label htmlFor={"sp-g-" + g}>{g === "Any" ? T("Rophix.Develop:Label.AnyGender") : g}</label></span>
						))}
					</div>
					<div className="sp-field">
						<div className="ua-label">{T("Rophix.Develop:Label.Age")}</div>
						{AGES.map(a => (
							<span key={a.id} className="checkbox sp-inline"><input type="checkbox" id={"sp-a-" + a.id} checked={ages.indexOf(a.id) !== -1} onChange={() => toggle(ages, setAges, a.id)} /><label htmlFor={"sp-a-" + a.id}>{a.label}</label></span>
						))}
					</div>
					<div className="sp-field">
						<div className="ua-label">{T("Rophix.Develop:Label.Devices")}</div>
						{DEVICES.map(d => (
							<span key={d} className="checkbox sp-inline"><input type="checkbox" id={"sp-d-" + d} checked={devices.indexOf(d) !== -1} onChange={() => toggle(devices, setDevices, d)} /><label htmlFor={"sp-d-" + d}>{d}</label></span>
						))}
					</div>
					<h2>{T("Rophix.Develop:Label.Schedule2")}</h2>
					<div className="sp-field sp-row">
						<div><label className="ua-label" htmlFor="sp-start">{T("Feature.Groups:Action.Start")}</label><input id="sp-start" className="form-control input-field" type="datetime-local" value={start} onChange={ev => setStart(ev.target.value)} /></div>
						<div><label className="ua-label" htmlFor="sp-end">{T("Rophix.Develop:Label.End")}</label><input id="sp-end" className="form-control input-field" type="datetime-local" value={end} onChange={ev => setEnd(ev.target.value)} /></div>
					</div>
					<h2>{T("Rophix.Develop:Label.Budget")}</h2>
					<div className="sp-field">
						<label className="ua-label" htmlFor="sp-daily">{T("Rophix.Develop:Label.DailyBudget")}</label>
						<div className="sp-robux-input"><span className="icon-robux-16x16" /><input id="sp-daily" className="form-control input-field" inputMode="numeric" value={daily} onChange={ev => setDaily(ev.target.value.replace(/[^0-9]/g, ""))} /></div>
						<div className="sp-total text-secondary">{T("Rophix.Develop:Label.TotalBudgetDays", { robux: <><span className="icon-robux-16x16" />{total.toLocaleString("en-US")}</>, days: days })}</div>
					</div>
					{error && <p className="text-error">{error}</p>}
					<div className="ua-buttons"><button type="button" className="btn-primary-md" onClick={review}>{T("CommonUI.Controls:Action.Next")}</button></div>
				</div>
			)}
			{step === 2 && (
				<>
					<h2>{T("Rophix.Develop:Label.AdPreview")}</h2>
					<ul className="sp-preview">
						{EXAMPLES.map((x, i) => x ? (
							<li key={i} className="sp-card">
								<div className="sp-card-thumb"><span className="icon-placeholder-game" /></div>
								<div className="sp-card-name">{T("Rophix.Develop:Label.ExampleExperience")}</div>
								<div className="sp-card-info"><span className="icon-votes-gray" />{x.up}<span className="icon-playing-counts-gray" />{x.playing}</div>
							</li>
						) : (
							<li key={i} className="sp-card">
								<div className="sp-card-thumb"><Thumb kind="gameicon" id={game.universeId} size="150x150" alt={game.name} /></div>
								<div className="sp-card-name">{game.name}</div>
								<div className="sp-card-ad" />
							</li>
						))}
					</ul>
					<h2>{T("CommonUI.Controls:Label.Summary")}</h2>
					<div className="sp-summary">
						<div><b>{T("Rophix.Develop:Label.AdName2")}</b> {name.trim()}</div>
						<div><b>{T("Rophix.Develop:Label.Targeting2")}</b> {targeting}</div>
						<div><b>{T("Rophix.Develop:Label.Schedule")}</b> {stamp(s)} - {stamp(e)}</div>
						<div><b>{T("Rophix.Develop:Label.DailyBudget2")}</b><span className="icon-robux-16x16" />{dailyN.toLocaleString("en-US")}</div>
						<div><b>{T("Rophix.Develop:Label.TotalBudget")}</b><span className="icon-robux-16x16" />{total.toLocaleString("en-US")}</div>
						<p className="sp-escrow">{T("Rophix.Develop:Label.RobuxWillBeImmediatelyHeldIn")}</p>
					</div>
					<div className="sp-footer">
						<span className="text-error sp-eligible">{!game.isEligible ? T("Rophix.Develop:Label.YourExperienceIsCurrentlyNotEligible") : error}</span>
						<span className="ua-buttons">
							<button type="button" className="btn-control-md" disabled={busy} onClick={() => setStep(1)}>{T("Feature.VerificationUpsell:Action.Edit")}</button>
							<button type="button" className="btn-primary-md" disabled={busy || !game.isEligible} onClick={run}>{T("Common.AssetTypes:Label.Run")}</button>
						</span>
					</div>
				</>
			)}
		</div>
	);
}
