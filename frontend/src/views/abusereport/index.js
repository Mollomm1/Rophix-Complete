import React, { useEffect, useState } from "react";
import { useParams, useLocation } from "react-router-dom";
import "../../styles/pages/abusereport";
import { apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import { T } from "../../i18n";

const KINDS = { userprofile: "User", user: "User", asset: "Asset", badge: "Badge", message: "Message", gameupdate: "GameUpdate", group: "Group" };

const THIS = {
	User: "Rophix.AbuseReport:Label.ThisUser", Asset: "Rophix.AbuseReport:Label.ThisAsset", Badge: "Rophix.AbuseReport:Label.ThisBadge",
	GameUpdate: "Rophix.AbuseReport:Label.ThisGameUpdate", Group: "Rophix.AbuseReport:Label.ThisGroup", Message: "Rophix.AbuseReport:Label.ThisUser",
};

const CATEGORIES = [
	["Swearing", "Rophix.Common:Label.InappropriateLanguageProfanityAdultContent"],
	["PersonalInfo", "Feature.AccountSettings:Label.ReportOAuthAskPrivateInfo"],
	["Bullying", "Rophix.Common:Label.BullyingHarassmentDiscrimination"],
	["Dating", "Feature.NotApproved:Label.AbuseType.Dating"],
	["Exploiting", "Rophix.Common:Label.ExploitingCheatingScamming"],
	["AccountTheft", "Feature.AccountSettings:Label.ReportOAuthAccountTheft"],
	["InappropriateContent", "Feature.AccountSettings:Label.ReportOAuthInappropriateContent"],
	["RealLifeThreats", "Rophix.Common:Label.RealLifeThreatsSuicideThreats"],
	["InaccurateMaturity", "Rophix.Common:Label.InaccurateContentMaturityEGBlood"],
	["Other", "Feature.AccountSettings:Label.ReportOAuthOther"],
];

function safeRedirect(u) {
	if (!u) return null;
	if (u.startsWith("/") && !u.startsWith("//")) return u;
	try { const x = new URL(u); return x.origin === window.location.origin ? x.pathname + x.search + x.hash : null; } catch (e) { return null; }
}

export default function ReportAbuse() {
	const { kind } = useParams();
	const qs = new URLSearchParams(useLocation().search);
	const { apiUrl } = useConfigStore();
	const type = KINDS[(kind || "").toLowerCase()];
	const id = parseInt(qs.get("id") || qs.get("Id") || "", 10) || 0;
	const back = safeRedirect(qs.get("RedirectUrl") || qs.get("redirectUrl") || qs.get("redirecturl"));

	const [name, setName] = useState(null);
	const [category, setCategory] = useState("");
	const [comment, setComment] = useState("");
	const [error, setError] = useState("");
	const [missing, setMissing] = useState(false);
	const [busy, setBusy] = useState(false);
	const [done, setDone] = useState(false);

	useEffect(() => {
		if (!type || !id) return;
		const get = (svc, path) => apiCall(apiUrl(svc, path), { method: "GET" });
		let p = null;
		if (type === "User") p = get("users", "/v1/users/" + id).then(u => u.displayName || u.name);
		else if (type === "Asset") p = get("catalog", "/v1/catalog/items/" + id + "/details").then(a => a.name);
		else if (type === "Badge") p = get("badges", "/v1/badges/" + id).then(b => b.displayName || b.name);
		else if (type === "GameUpdate") p = get("games", "/v1/games?universeIds=" + id).then(r => r.data && r.data[0] && r.data[0].name);
		else if (type === "Group") p = get("groups", "/v1/groups/" + id).then(g => g.name);
		if (p) p.then(n => setName(n || null)).catch(e => { if (type === "User" && e && e.status === 404) setMissing(true); });
	}, [type, id, apiUrl]);

	async function submit(e) {
		e.preventDefault();
		if (busy) return;
		if (!category) { setError(T("Rophix.Common:Label.PleaseSelectACategory")); return; }
		setBusy(true); setError("");
		try {
			await apiCall(apiUrl("usermoderation", "/v1/abuse-reports"), { method: "POST", body: JSON.stringify({ targetType: type, targetId: id, category, comment: comment.trim() }) });
			setDone(true);
		} catch (x) {
			setError((x && x.message) || T("Rophix.AbuseReport:Label.SomethingWentWrong"));
		} finally { setBusy(false); }
	}

	const heading = type === "Message"
		? T("Rophix.AbuseReport:Label.TellUsMessage")
		: T("Rophix.AbuseReport:Label.TellUs", { name: name || T(THIS[type]) });

	return (
		<div className="content abuse-report-page" id="content">
			<div id="report-container">
				<div className="container-header">
					<h1>{T("Feature.GameDetails:Label.ReportAbuse")}</h1>
				</div>
				<div id="report-body" className="section-content">
					{!type || !id || missing ? (
						<p className="text-secondary">{T("Rophix.AbuseReport:Label.NothingToReport")}</p>
					) : done ? (
						<div className="report-thanks">
							<h4>{T("Rophix.AbuseReport:Heading.Thanks")}</h4>
							<p>{T("Rophix.AbuseReport:Label.ThanksBody")}</p>
							<a className="btn-secondary-md" href={back || "/home"}>{T("Rophix.AbuseReport:Action.Continue")}</a>
						</div>
					) : (
						<>
							<div id="report-header" className="section-header">
								<h4>{heading}</h4>
							</div>
							<div id="report-form">
								<form id="form" onSubmit={submit}>
									<div id="form-row-subject" className="form-group">
										<label className="text-label" htmlFor="ReportCategory">{T("Rophix.Common:Label.Subject")}</label>
										<div className="rbx-select-group">
											<select id="ReportCategory" className="form-control input-field rbx-select" value={category}
												onChange={e => { setCategory(e.target.value); setError(""); }}>
												<option value="">{T("Rophix.Common:Label.PleaseSelectACategory")}</option>
												{CATEGORIES.map(([v, k]) => <option key={v} value={v}>{T(k)}</option>)}
											</select>
										</div>
									</div>
									<div id="form-row-comment" className="form-group">
										<label className="text-label" htmlFor="Comment">{T("Rophix.Common:Label.Comment")}</label>
										<textarea className="form-control input-field report-comment" id="Comment" rows="5" maxLength={1000}
											value={comment} onChange={e => setComment(e.target.value)} />
									</div>
									{error && <div className="text-error report-error">{error}</div>}
									<div className="form-group submit-group">
										<button type="submit" id="report-abuse" className="btn-secondary-sm" disabled={busy}>{T("Feature.GameDetails:Label.ReportAbuse")}</button>
									</div>
								</form>
							</div>
						</>
					)}

					<div className="section-header">
						<h4>{T("Rophix.Common:Label.NotSureIfTheThingYou")}</h4>
					</div>
					<div className="basic-rules-preface">{T("Rophix.Common:Label.SomeOfTheBasicRulesOf")}</div>
					<div id="basic-rules-list-container" className="basic-rules-list-container">
						<ul id="basic-rules-list" className="basic-rules-list">
							<li>{T("Rophix.Common:Label.NoSwearWords")}</li>
							<li>{T("Rophix.Common:Label.NoAccountSharingOrTrading")}</li>
							<li>{T("Rophix.Common:Label.NoDatingNoAskingForBoyfriends")}</li>
							<li>{T("Rophix.Common:Label.NoAskingRealLifeInfoAbout")}</li>
						</ul>
					</div>
					<div id="basic-rules-footer">{T("Rophix.Common:Label.UsersWhoDonTFollowThe")}</div>
					<br />
				</div>
			</div>
		</div>
	);
}
