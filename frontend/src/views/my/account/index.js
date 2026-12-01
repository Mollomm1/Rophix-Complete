import React, { useCallback, useEffect, useRef, useState } from "react";
import { useAuthStore, apiCall } from "../../../stores/AuthStore";
import { useConfigStore } from "../../../stores/ConfigStore";
import Modal from "../../../components/common/modal";
import ConfirmModal from "../../../components/common/confirmModal";
import SystemFeedback, { useSystemFeedback } from "../../../components/common/systemFeedback";
import "../../../styles/pages/settings/index.css";

import { T, SITE_NAME, formatDate, formatRelative } from "../../../i18n";
import { ageOn, MIN_SIGNUP_AGE } from "../../signup/age";
import { takeDiscordError } from "../../login/discordError";
const TABS = [
	{ key: "info", label: T("Feature.AccountSettings:Heading.AccountInfo") },
	{ key: "security", label: T("Feature.AccountSettings:Heading.Tab.Security") },
	{ key: "privacy", label: T("Feature.AccountSettings:Heading.Tab.Privacy") },
	{ key: "billing", label: T("Feature.AccountSettings:Heading.Billing") }
];
const MONTHS = [T("CommonUI.Controls:Label.January"), T("CommonUI.Controls:Label.February"), T("CommonUI.Controls:Label.March"), T("CommonUI.Controls:Label.April"), T("CommonUI.Controls:Label.May"), T("CommonUI.Controls:Label.June"), T("CommonUI.Controls:Label.July"), T("CommonUI.Controls:Label.August"), T("CommonUI.Controls:Label.September"), T("CommonUI.Controls:Label.October"), T("CommonUI.Controls:Label.November"), T("CommonUI.Controls:Label.December")];
const THIS_YEAR = new Date().getFullYear();

function birthYears(saved) {
	const ys = Array.from({ length: 100 }, (_, i) => THIS_YEAR - MIN_SIGNUP_AGE - i);
	if (saved && saved > ys[0]) ys.unshift(saved);
	return ys;
}
const CONTACT = [["AllUsers", T("Feature.AccountSettings:Label.DropDown.Everyone")], ["FriendsFollowingAndFollowers", T("Feature.AccountSettings:Label.DropDown.Followers")], ["FriendsAndFollowing", T("Feature.AccountSettings:Label.DropDown.Following")], ["Friends", T("Feature.AccountSettings:Heading.Friends")], ["NoOne", T("Feature.AccountSettings:Label.DropDown.NoOne")]];
const TRADE = [["All", T("Feature.AccountSettings:Label.DropDown.Everyone")], ["Followers", T("Feature.AccountSettings:Label.DropDown.Followers")], ["Following", T("Feature.AccountSettings:Label.DropDown.Following")], ["Friends", T("Feature.AccountSettings:Heading.Friends")], ["NoOne", T("Feature.AccountSettings:Label.DropDown.NoOne")]];

function readTab() {
	const h = (window.location.hash || "").replace(/^#!?\/?/, "");
	return TABS.some(t => t.key === h) ? h : "info";
}

export default function AccountSettings() {
	const { user, refresh, logout } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const api = useCallback((service, path, method, body) => apiCall(apiUrl(service, path), {
		method: method || "GET",
		body: body === undefined ? undefined : JSON.stringify(body)
	}), [apiUrl]);
	const [tab, setTab] = useState(readTab);
	const [alert, flash, clearAlert] = useSystemFeedback(); // same slide banner as avatar
	const [modal, setModal] = useState(null);
	const [sessionsKey, setSessionsKey] = useState(0); // bump to reload "where you're logged in"

	useEffect(() => {
		const on = () => setTab(readTab());
		window.addEventListener("hashchange", on);
		return () => window.removeEventListener("hashchange", on);
	}, []);

	useEffect(() => {
		document.title = "Settings - " + SITE_NAME;
		const main = document.getElementById("container-main");
		if (main) main.classList.add("settings-mode");
		return () => { if (main) main.classList.remove("settings-mode"); };
	}, []);

	useEffect(() => { clearAlert(); }, [tab]);

	if (!user) return null;

	return (
		<div className="settings-page">
			<div className="row page-content new-username-pwd-rule" id="user-account">
				<SystemFeedback alert={alert} onClose={clearAlert} />
				<div className="user-account-base">
					<div className="section">
						<div className="container-header">
							<h1 className="user-account-header">{T("Rophix.Account:Label.MySettings")}</h1>
						</div>
						<TabDropdown tab={tab} />
					</div>

					<div id="settings-container">
						<div className="left-navigation">
							<ul id="vertical-menu" className="menu-vertical submenus" role="tablist">
								{TABS.map(t => (
									<li key={t.key} role="presentation" className={"menu-option" + (tab === t.key ? " active" : "")}>
										<a href={hashHref(t.key)} role="tab" className="menu-item menu-option-content"><span className="font-caption-header">{t.label}</span></a>
									</li>
								))}
							</ul>
						</div>

						<div className="tab-content rbx-tab-content">
							{tab === "info" && <InfoTab api={api} user={user} flash={flash} openModal={setModal} />}
							{tab === "security" && <SecurityTab api={api} flash={flash} openModal={setModal} reloadKey={sessionsKey} />}
							{tab === "privacy" && <PrivacyTab api={api} flash={flash} />}
							{tab === "billing" && <BillingTab user={user} />}
						</div>
					</div>
				</div>
			</div>

			{modal === "displayName" && <DisplayNameModal api={api} user={user} onClose={() => setModal(null)} onDone={() => { setModal(null); refresh(); flash(T("Rophix.Account:Label.YourDisplayNameWasChanged")); }} />}
			{modal === "username" && <UsernameModal api={api} user={user} onClose={() => setModal(null)} onDone={() => { setModal(null); refresh(); flash(T("Rophix.Account:Label.YourUsernameWasChanged")); }} />}
			{modal === "password" && <PasswordModal api={api} onClose={() => setModal(null)} onDone={() => { setModal(null); flash(T("Rophix.Account:Label.YourPasswordWasChangedYourOther")); }} />}
			{modal === "signout" && (
				<ConfirmModal title={T("Feature.AccountSettings:Heading.SecureSignOut")} danger confirmText={T("Rophix.Account:Label.SignOut")}
					body={T("Rophix.Account:Description.SecureSignOut")}
					onClose={() => setModal(null)}
					onConfirm={async () => {
						try { await api("auth", "/v1/logoutfromallsessionsandreauthenticate", "POST", {}); flash(T("Rophix.Account:Label.AllOtherSessionsWereSignedOut")); setSessionsKey(k => k + 1); }
						catch (e) { flash(e.message || T("Feature.Friends:Message.ForGeneralError"), "warning"); }
						setModal(null);
					}} />
			)}
		</div>
	);
}

const hashHref = k => window.location.pathname + "#!/" + k;

function TabDropdown({ tab }) {
	const [open, setOpen] = useState(false);
	const ref = useRef(null);
	useEffect(() => {
		if (!open) return;
		const off = e => { if (ref.current && !ref.current.contains(e.target)) setOpen(false); };
		document.addEventListener("mousedown", off);
		return () => document.removeEventListener("mousedown", off);
	}, [open]);
	const current = TABS.find(t => t.key === tab) || TABS[0];
	return (
		<div className="tab-dropdown">
			<div ref={ref} className={"input-group-btn dropdown" + (open ? " open" : "")}>
				<button type="button" className="input-dropdown-btn dropdown-toggle" aria-haspopup="true" aria-expanded={open} onClick={() => setOpen(o => !o)}>
					<span className="rbx-selection-label">{current.label}</span>
					<span className="icon-down-16x16" />
				</button>
				<ul className="dropdown-menu" role="menu">
					{TABS.map(t => (
						<li key={t.key} role="presentation">
							<a href={hashHref(t.key)} role="menuitem" onClick={() => setOpen(false)}>{t.label}</a>
						</li>
					))}
				</ul>
			</div>
		</div>
	);
}

function Section({ title, id, children, className }) {
	return (
		<div className="section" id={id}>
			<div className="container-header"><h3>{title}</h3></div>
			<div className={"section-content remove-panel " + (className || "")}>
				<div className="col-sm-12">{children}</div>
			</div>
		</div>
	);
}

function EditIcon({ className, title, onClick }) {
	return <span className={className + " icon-edit"} title={title} role="button" tabIndex={0} onClick={onClick} onKeyDown={e => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); onClick(); } }} />;
}

function Select({ value, onChange, children, id, className, label }) {
	return (
		<div id={id} className={"rbx-select-group select-group " + (className || "")}>
			<select className="input-field rbx-select select-option" aria-label={label} value={value} onChange={e => onChange(e.target.value)}>{children}</select>
			<span className="icon-arrow icon-down-16x16" />
		</div>
	);
}

function InfoTab({ api, user, flash, openModal }) {
	const [loaded, setLoaded] = useState(false);
	const [birth, setBirth] = useState({ birthMonth: 1, birthDay: 1, birthYear: 2000 });
	const [gender, setGender] = useState(1);
	const [description, setDescription] = useState("");
	const [theme, setTheme] = useState("Light");
	const [orig, setOrig] = useState(null);
	const [busy, setBusy] = useState(false);
	const [social, setSocial] = useState(null);
	const [socialOrig, setSocialOrig] = useState(null);
	const [socialBusy, setSocialBusy] = useState(false);
	const [discord, setDiscord] = useState(undefined); // undefined: loading, null: couldn't load
	const [linking, setLinking] = useState(false);

	useEffect(() => {
		let dead = false;
		api("auth", "/v1/discord")
			.then(r => { if (!dead) setDiscord(r || { linked: false }); })
			.catch(() => { if (!dead) setDiscord(null); });
		return () => { dead = true; };
	}, [user.id]);

	// back from Discord: ?discordLinked=1 or ?discordError=<code>
	useEffect(() => {
		const err = takeDiscordError();
		let linked = false;
		try {
			const url = new URL(window.location.href);
			if (url.searchParams.get("discordLinked")) {
				linked = true;
				url.searchParams.delete("discordLinked");
				window.history.replaceState(window.history.state, "", url.pathname + url.search + url.hash);
			}
		} catch (e) { /* old browser */ }
		if (!err && !linked) return;
		// after the page's own clearAlert on mount
		const t = setTimeout(() => err ? flash(err, "warning") : flash(T("Rophix.Account:Label.DiscordLinked")), 0);
		return () => clearTimeout(t);
	}, []);

	async function linkDiscord() {
		if (linking) return;
		setLinking(true);
		try {
			const r = await api("auth", "/v1/discord/link", "POST", {});
			if (!r || !r.discordUrl) throw null;
			window.location.href = r.discordUrl;
		} catch (e) {
			flash((e && e.message) || T("Feature.Friends:Message.ForGeneralError"), "warning");
			setLinking(false);
		}
	}

	useEffect(() => {
		let dead = false;
		Promise.all([
			api("accountinformation", "/v1/birthdate").catch(() => null),
			api("accountinformation", "/v1/gender").catch(() => null),
			api("accountinformation", "/v1/description").catch(() => null),
			api("accountsettings", "/v1/themes/User/" + user.id).catch(() => null),
			api("accountinformation", "/v1/promotion-channels").catch(() => null)
		]).then(([b, g, d, t, p]) => {
			if (dead) return;
			const o = {
				birth: b && b.birthYear ? b : { birthMonth: 1, birthDay: 1, birthYear: 2000 },
				gender: (g && g.gender) || 1,
				description: (d && d.description) || "",
				theme: (t && t.themeType) || "Light"
			};
			setBirth(o.birth); setGender(o.gender); setDescription(o.description); setTheme(o.theme); setOrig(o); setLoaded(true);
			const s = {
				facebook: (p && p.facebook) || "", twitter: (p && p.twitter) || "", youtube: (p && p.youtube) || "", twitch: (p && p.twitch) || "",
				visibility: (p && p.promotionChannelsVisibilityPrivacy) || "AllUsers"
			};
			setSocial(s); setSocialOrig(s);
		});
		return () => { dead = true; };
	}, [user.id]);

	const birthChanged = orig && (orig.birth.birthMonth !== birth.birthMonth || orig.birth.birthDay !== birth.birthDay || orig.birth.birthYear !== birth.birthYear);
	const tooYoung = birthChanged && ageOn(birth.birthYear, birth.birthMonth, birth.birthDay, new Date()) < MIN_SIGNUP_AGE;

	async function saveInfo() {
		if (tooYoung) { flash(T("Rophix.Account:Label.MustBe13"), "warning"); return; }
		setBusy(true);
		try {
			if (birthChanged)
				await api("accountinformation", "/v1/birthdate", "POST", birth);
			if (orig.gender !== gender) await api("accountinformation", "/v1/gender", "POST", { gender });
			if (orig.description !== description) await api("accountinformation", "/v1/description", "POST", { description });
			if (orig.theme !== theme) {
				await api("accountsettings", "/v1/themes/User/" + user.id, "PATCH", { themeType: theme });
				window.dispatchEvent(new CustomEvent("rophix:theme", { detail: theme })); // BaseWrap swaps light/dark live
			}
			setOrig({ birth, gender, description, theme });
			flash(T("Rophix.Account:Label.YourSettingsWereSaved"));
		} catch (e) { flash(e.message || T("Feature.Friends:Message.ForGeneralError"), "warning"); }
		finally { setBusy(false); }
	}

	async function saveSocial() {
		setSocialBusy(true);
		try {
			await api("accountinformation", "/v1/promotion-channels", "POST", {
				facebook: social.facebook, twitter: social.twitter, youtube: social.youtube, twitch: social.twitch,
				promotionChannelsVisibilityPrivacy: social.visibility
			});
			setSocialOrig(social);
			flash(T("Rophix.Account:Label.YourSocialNetworksWereSaved"));
		} catch (e) { flash(e.message || T("Feature.Friends:Message.ForGeneralError"), "warning"); }
		finally { setSocialBusy(false); }
	}

	const days = new Date(birth.birthYear, birth.birthMonth, 0).getDate();
	const dirty = orig && JSON.stringify(orig) !== JSON.stringify({ birth, gender, description, theme });
	const socialDirty = socialOrig && JSON.stringify(socialOrig) !== JSON.stringify(social);
	const setMonth = m => setBirth(b => ({ ...b, birthMonth: m, birthDay: Math.min(b.birthDay, new Date(b.birthYear, m, 0).getDate()) }));
	const setYear = y => setBirth(b => ({ ...b, birthYear: y, birthDay: Math.min(b.birthDay, new Date(y, b.birthMonth, 0).getDate()) }));
	const field = (key, label, placeholder) => (
		<div className={"form-group " + key + "-container"}>
			<label className="text-label account-settings-label" htmlFor={key}>{label}</label>
			<input className="form-control input-field" id={key} placeholder={placeholder} value={social[key]}
				onChange={e => { const v = e.target.value; setSocial(s => ({ ...s, [key]: v })); }} />
		</div>
	);

	return (
		<>
			<Section title={T("Feature.AccountSettings:Heading.AccountInfo")} id="account-info" className="settings-account-info-container">
				<div className="form-group">
					<span className="text-label account-settings-label">{T("Feature.AccountSettings:Label.DisplayNameSetting")} </span>
					<span className="account-field-display-name">{user.displayName}</span>
					<EditIcon className="account-change-displayname" title={T("Feature.AccountSettings:Label.ConfigureDN")} onClick={() => openModal("displayName")} />
				</div>
				<div className="form-group">
					<span className="text-label account-settings-label">{T("Authentication.Login:Label.UsernameWithColumn")} </span>
					<span className="account-field-username">{user.username}</span>
					<EditIcon className="account-change-username" title={T("Feature.AccountSettings:Description.Dialog.ChangeUsernameTitle")} onClick={() => openModal("username")} />
				</div>
				<div className="form-group account-discord-row">
					<span className="text-label account-settings-label">{T("Rophix.Account:Label.DiscordWithColon")} </span>
					{discord === undefined ? (
						<span className="account-field-discord account-field-muted">...</span>
					) : discord === null ? (
						<span className="account-field-discord account-field-muted">-</span>
					) : discord.linked ? (
						<span className="account-field-discord">{discord.username || T("Rophix.Account:Label.DiscordLinkedNoName")}</span>
					) : (
						<>
							<span className="account-field-discord account-field-muted">{T("Rophix.Account:Label.DiscordNotLinked")}</span>
							<button type="button" className="btn-control-xs account-link-discord" disabled={linking} onClick={linkDiscord}>
								{T("Rophix.Account:Action.LinkDiscordNow")}
							</button>
						</>
					)}
				</div>
				<div className="form-group">
					<span className="text-label account-settings-label">{T("Authentication.Login:Label.PasswordWithColumn")} </span>
					<span className="account-field-password">********</span>
					<EditIcon className="account-change-password" title={T("Feature.AccountSecurityPrompt:Action.AbortDismissForeverChangePassword")} onClick={() => openModal("password")} />
				</div>
			</Section>

			<Section title={T("Feature.AccountSettings:Heading.Personal")} id="personal" className="settings-personal-container personal-settings-refactor-enabled">
				{!loaded ? <div className="spinner spinner-default" /> : (
					<>
						<div className="form-group description-container">
							<textarea className="form-control input-field personal-field-description" placeholder={T("Feature.AccountSettings:Example.Description")}
								rows="4" maxLength={1000} value={description} onChange={e => setDescription(e.target.value)} />
							<span className="small text">{T("Feature.AccountSettings:Description.HelpText.Description")}</span>
						</div>

						<div className="form-group birthday-container">
							<span className="text-label label-mobile">{T("Feature.AccountSettings:Label.Birthday")}</span>
							<div className="form-control fake-input-lg">
								<label className="text-label label-desktop">{T("Feature.AccountSettings:Label.Birthday")}</label>
								<Select className="month" label={T("Feature.AccountSettings:Label.FastTrack.ReportMonth")} value={birth.birthMonth} onChange={v => setMonth(Number(v))}>
									{MONTHS.map((m, i) => <option key={m} value={i + 1}>{m}</option>)}
								</Select>
								<Select className="day" label={T("CommonUI.Controls:Label.Day")} value={birth.birthDay} onChange={v => setBirth(b => ({ ...b, birthDay: Number(v) }))}>
									{Array.from({ length: days }, (_, i) => i + 1).map(d => <option key={d} value={d}>{d}</option>)}
								</Select>
								<Select className="year" label={T("Feature.AccountSettings:Label.FastTrack.ReportYear")} value={birth.birthYear} onChange={v => setYear(Number(v))}>
									{/* 13+: the newest year is the one you turn 13 in; an older saved year stays pickable so the page still shows it */}
									{birthYears(orig ? orig.birth.birthYear : null).map(y => <option key={y} value={y}>{y}</option>)}
								</Select>
							</div>
							{tooYoung && <div className="text-error account-birthday-error">{T("Rophix.Account:Label.MustBe13")}</div>}
						</div>

						<div className="form-group gender-container">
							<label className="text-label label-mobile">{T("Feature.AccountSettings:Label.Gender")}</label>
							<div className="form-control fake-input-lg">
								<label className="text-label label-desktop">{T("Feature.AccountSettings:Label.Gender")}</label>
								<button type="button" id="MaleButton" className="border-left gender-button" title={T("Authentication.SignUp:Label.Male")} aria-pressed={gender === 2} onClick={() => setGender(gender === 2 ? 1 : 2)}>
									<div className={"gender-icon icon-male" + (gender === 2 ? " selected" : "")} />
								</button>
								<button type="button" id="FemaleButton" className="border-left gender-button" title={T("Authentication.SignUp:Label.Female")} aria-pressed={gender === 3} onClick={() => setGender(gender === 3 ? 1 : 3)}>
									<div className={"gender-icon icon-female" + (gender === 3 ? " selected" : "")} />
								</button>
							</div>
						</div>

						<div className="form-group themes-choose-container">
							<label className="text-label label-mobile">{T("Feature.AccountSettings:Label.ThemeTitle")}</label>
							<div className="form-control fake-input-lg">
								<label className="text-label label-desktop">{T("Feature.AccountSettings:Label.ThemeTitle")}</label>
								<Select id="themes-list" className="col-xs-12 col-sm-6" label={T("Feature.AccountSettings:Label.ThemeTitle")} value={theme} onChange={setTheme}>
									<option value="Light">{T("Feature.AccountSettings:Label.LightTheme")}</option>
									<option value="Dark">{T("Feature.AccountSettings:Label.DarkTheme")}</option>
									<option value="OG">OG</option>
								</Select>
							</div>
						</div>

						<div className="form-group col-sm-2 save-settings-container">
							<button type="button" id="SaveInfoSettings" className="btn-control-sm acct-settings-btn" disabled={busy || !dirty} onClick={saveInfo}>{T("CommonUI.Controls:Action.Save")}</button>
						</div>
					</>
				)}
			</Section>

			<Section title={T("Feature.AccountSettings:Heading.SocialNetworks")} id="social-networks" className="settings-social-networks-container">
				{!social ? <div className="spinner spinner-default" /> : (
					<>
						{field("facebook", "Facebook", "e.g. www.facebook.com/Rophix")}
						{field("twitter", "Twitter", "e.g. @Rophix")}
						{field("youtube", "YouTube", "e.g. www.youtube.com/user/roblox")}
						{field("twitch", "Twitch", "e.g. www.twitch.tv/roblox/profile")}
						<div className="form-group visible-container">
							<label className="text-label account-settings-label">{T("Feature.AccountSettings:Label.SocialLinksVisibility")}</label>
							<Select id="visible-to" label={T("Feature.AccountSettings:Label.SocialLinksVisibility")} value={social.visibility} onChange={v => setSocial(s => ({ ...s, visibility: v }))}>
								{CONTACT.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
							</Select>
						</div>
						<div className="form-group col-sm-12 save-settings-container">
							<button type="button" id="save-social-settings" className="btn-control-sm acct-settings-btn" disabled={socialBusy || !socialDirty} onClick={saveSocial}>{T("CommonUI.Controls:Action.Save")}</button>
						</div>
					</>
				)}
			</Section>
		</>
	);
}

function SecurityTab({ api, flash, openModal, reloadKey }) {
	const [sessions, setSessions] = useState(null);
	const [cursor, setCursor] = useState("");
	const [loadingMore, setLoadingMore] = useState(false);
	const [failed, setFailed] = useState(false);
	const [busy, setBusy] = useState(null);

	const load = useCallback(async (from) => {
		const q = "?desiredLimit=" + SESSIONS_PAGE + (from ? "&nextCursor=" + encodeURIComponent(from) : "");
		const r = await api("apis", "/token-metadata-service/v1/sessions" + q);
		return { list: (r && r.sessions) || [], next: r && r.hasMore ? r.nextCursor || "" : "" };
	}, [api]);

	useEffect(() => {
		let live = true;
		setFailed(false);
		load("").then(r => { if (live) { setSessions(r.list); setCursor(r.next); } }).catch(() => { if (live) { setSessions([]); setFailed(true); } });
		return () => { live = false; };
	}, [load, reloadKey]);

	const more = async () => {
		setLoadingMore(true);
		try { const r = await load(cursor); setSessions(s => s.concat(r.list.filter(x => !s.some(y => y.token === x.token)))); setCursor(r.next); }
		catch (e) { flash(e.message || T("Feature.Friends:Message.ForGeneralError"), "warning"); }
		setLoadingMore(false);
	};

	const logOut = async (token) => {
		setBusy(token);
		try {
			await api("apis", "/token-metadata-service/v1/logout", "POST", { token });
			setSessions(s => s.filter(x => x.token !== token));
			flash(T("Rophix.Account:Label.SessionWasLoggedOut"));
		} catch (e) { flash(e.message || T("Feature.Friends:Message.ForGeneralError"), "warning"); }
		setBusy(null);
	};

	return (
		<div className="section">
			<div className="container-header">
				<h3>{T("Rophix.Account:Heading.WhereYouReLoggedIn")}</h3>
			</div>
			<div className="section-content settings-security-setting-container">
				<div className="col-sm-12">
					<div className="form-group account-security-settings-container">
						<span className="security-settings-text">{T("Feature.AccountSettings:Label.SignOutAllSessions")}</span>
						<button id="SignOut" type="button" className="btn-control-sm acct-settings-btn" onClick={() => openModal("signout")}>{T("Feature.AccountSettings:Action.SignoutAllSessions")}</button>
					</div>
					{sessions === null && <div className="spinner spinner-default" />}
					{failed && <><div className="rbx-divider" /><p className="text-footer">{T("Feature.Friends:Message.ForGeneralError")}</p></>}
					{sessions && sessions.map(x => (
						<React.Fragment key={x.token}>
							<div className="rbx-divider" />
							<div className="form-group account-security-settings-container account-session">
								{!x.isCurrentSession && (
									<button type="button" className="btn-control-sm acct-settings-btn" disabled={busy === x.token} onClick={() => logOut(x.token)}>
										{T("Authentication.AccountSwitch:Action.Logout")}
									</button>
								)}
								<div className="text-label">{agentName(x.agent)}</div>
								<div className="text-date-hint">
									{x.isCurrentSession
										? T("Rophix.Account:Label.CurrentSession")
										: x.lastAccessedTimestampEpochMilliseconds
											? T("Rophix.Account:Label.LastActive", { time: formatRelative(x.lastAccessedTimestampEpochMilliseconds) })
											: null}
								</div>
							</div>
						</React.Fragment>
					))}
					{cursor && (
						<>
							<div className="rbx-divider" />
							<button type="button" className="btn-control-sm account-session-more" disabled={loadingMore} onClick={more}>{T("CommonUI.Controls:Action.SeeMore")}</button>
						</>
					)}
				</div>
			</div>
		</div>
	);
}

const SESSIONS_PAGE = 10;

function agentName(agent) {
	const a = agent || {};
	const os = a.os || "";
	if (a.type === "Studio") return os ? T("Rophix.Account:Label.AgentOnOs", { agent: SITE_NAME + " Studio", os }) : SITE_NAME + " Studio";
	if (a.type === "App") return os ? T("Rophix.Account:Label.AgentOnOs", { agent: SITE_NAME, os }) : SITE_NAME;
	if (a.type === "Browser" && a.value) return os ? T("Rophix.Account:Label.AgentOnOs", { agent: a.value, os }) : a.value;
	return os || T("Rophix.Account:Label.UnknownDevice");
}

function PrivacyRow({ label, value, options, onChange, help }) {
	return (
		<div className="form-group">
			<label className="text-label account-settings-label">{label}</label>
			<div className="rbx-select-group">
				<select className="input-field rbx-select" value={value || ""} onChange={e => onChange(e.target.value)}>
					{options.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
				</select>
			</div>
			{help && <p className="text-footer">{help}</p>}
		</div>
	);
}

function PrivacyTab({ api, flash }) {
	const [p, setP] = useState(null);
	const [blocked, setBlocked] = useState(null);
	const [unblock, setUnblock] = useState(null);

	const loadBlocked = () => api("accountsettings", "/v1/users/get-detailed-blocked-users").then(r => setBlocked(r.blockedUsers || [])).catch(() => setBlocked([]));
	useEffect(() => {
		Promise.all([
			api("accountsettings", "/v1/private-message-privacy"),
			api("accountsettings", "/v1/app-chat-privacy"),
			api("accountsettings", "/v1/inventory-privacy"),
			api("accountsettings", "/v1/trade-privacy"),
			api("accountsettings", "/v1/follow-me-privacy").catch(() => ({}))
		]).then(([m, c, i, t, f]) => setP({ ...m, ...c, ...i, ...t, ...f })).catch(() => setP({}));
		loadBlocked();
	}, []);

	const save = (path, key) => async v => {
		const before = p[key];
		setP(x => ({ ...x, [key]: v }));
		try { await api("accountsettings", path, "POST", { [key]: v }); flash(T("Rophix.Account:Label.YourPrivacySettingsWereSaved")); }
		catch (e) { setP(x => ({ ...x, [key]: before })); flash(e.message || T("Feature.Friends:Message.ForGeneralError"), "warning"); }
	};

	return (
		<>
			<Section title={T("Feature.AccountSettings:Heading.ContactSettings")} className="settings-privacy-container">
				{!p ? <div className="spinner spinner-default" /> : (
					<div className="privacy-section">
						<PrivacyRow label={T("Feature.AccountSettings:Label.WhoCanMessageMe")} value={p.privateMessagePrivacy} options={CONTACT} onChange={save("/v1/private-message-privacy", "privateMessagePrivacy")} />
						<PrivacyRow label={T("Feature.AccountSettings:Label.WhoCanChatInGame")} value={p.appChatPrivacy} options={CONTACT} onChange={save("/v1/app-chat-privacy", "appChatPrivacy")}
							help={T("Rophix.Account:Description.ChatPrivacyHelp")} />
					</div>
				)}
			</Section>
			<Section title={T("Feature.AccountSettings:Heading.OtherSettings")} className="settings-privacy-container">
				{!p ? <div className="spinner spinner-default" /> : (
					<div className="privacy-section">
						<PrivacyRow label={T("Feature.AccountSettings:Label.WhoCanJoinGame")} value={p.followMePrivacy} options={CONTACT} onChange={save("/v1/follow-me-privacy", "followMePrivacy")}
							help={T("Feature.AccountSettings:Label.ToolTip.WhoCanJoinGame")} />
						<PrivacyRow label={T("Feature.AccountSettings:Label.WhoCanSeeInventory")} value={p.inventoryPrivacy} options={CONTACT} onChange={save("/v1/inventory-privacy", "inventoryPrivacy")} />
						<PrivacyRow label={T("Feature.AccountSettings:Label.WhoCanTradeWithMe")} value={p.tradePrivacy} options={TRADE} onChange={save("/v1/trade-privacy", "tradePrivacy")} />
					</div>
				)}
			</Section>
			<Section title={T("Feature.AccountSettings:Heading.BlockedUsers")} className="settings-privacy-blocked-users">
				{blocked === null ? <div className="spinner spinner-default" /> : blocked.length === 0 ? (
					<p className="text-description">{T("Rophix.Account:Label.YouHavenTBlockedAnyoneBlock")}</p>
				) : (
					<ul>
						{blocked.map(b => (
							<li key={b.userId} className="blocked-users-item clearfix">
								<a className="text-name blocked-user-name text-overflow" href={"/users/" + b.userId + "/profile"}>{b.displayName}</a>
								<button type="button" className="btn-control-sm blocked-users-btn" onClick={() => setUnblock(b)}>{T("Feature.AccountSettings:Action.Unblock")}</button>
							</li>
						))}
					</ul>
				)}
			</Section>
			{unblock && (
				<ConfirmModal title={T("Feature.Profile:Action.UnblockUser")} confirmText={T("Feature.AccountSettings:Action.Unblock")} body={T("Rophix.Account:Description.UnblockUser", { username: unblock.displayName })}
					onClose={() => setUnblock(null)}
					onConfirm={async () => {
						try { await api("accountsettings", "/v1/users/" + unblock.userId + "/unblock", "POST", {}); flash(T("Rophix.Account:Response.UserUnblocked", { username: unblock.displayName })); loadBlocked(); }
						catch (e) { flash(e.message || T("Feature.Friends:Message.ForGeneralError"), "warning"); }
						setUnblock(null);
					}} />
			)}
		</>
	);
}

function BillingTab({ user }) {
	const { apiUrl } = useConfigStore();
	const [credit, setCredit] = useState(null);
	const [sub, setSub] = useState(undefined);
	const [busy, setBusy] = useState(false);
	const [err, setErr] = useState("");
	const billing = p => apiUrl("billing", p);
	function load() {
		apiCall(billing("/v1/credit"), { method: "GET" }).then(setCredit).catch(() => setCredit(null));
		apiCall(billing("/v1/subscription"), { method: "GET" }).then(r => setSub(r && r.subscription ? r.subscription : null)).catch(() => setSub(null));
	}
	useEffect(load, []);
	async function renewal(on) {
		setBusy(true); setErr("");
		try { await apiCall(billing("/v1/subscription/renewal"), { method: "POST", body: JSON.stringify({ autoRenew: on }) }); load(); }
		catch (e) { setErr(e.message || T("Feature.Friends:Message.ForGeneralError")); }
		finally { setBusy(false); }
	}
	const active = sub && sub.status === "Active";
	return (
		<>
			<Section title={T("Common.AlertsAndOptions:Label.sRobux")} className="settings-billing-container">
				<div className="form-group">
					<p><span className="icon-robux-16x16" /> <span className="text-robux">{Number(user.robux || 0).toLocaleString()}</span></p>
					<a className="btn-secondary-md acct-settings-btn" href="/upgrades/robux?ctx=settings">{T("CommonUI.Controls:Action.BuyRobux")}</a>
				</div>
			</Section>
			<Section title={T("Rophix.Account:Label.RobloxCredit")} className="settings-billing-container">
				<div className="form-group">
					<p>{T("Rophix.Account:Label.YourCreditBalance", { amount: credit ? credit.balanceText : "$0.00" })}</p>
					<a className="btn-secondary-md acct-settings-btn" href="/redeem">{T("Rophix.Account:Action.RedeemCard")}</a>
				</div>
			</Section>
			<Section title={T("Rophix.Account:Label.Membership")} className="settings-billing-container">
				<div className="form-group">
					{active ? (
						<>
							<p>{T("Rophix.Account:Label.SubscriptionPlan", { name: sub.name, price: sub.priceText })}</p>
							<p className="text-secondary">{sub.autoRenew
								? T("Rophix.Account:Label.RenewsOnDate", { date: formatDate(sub.renewsOn) })
								: T("Rophix.Account:Label.EndsOnDate", { date: formatDate(sub.renewsOn) })}</p>
							{sub.autoRenew && credit && credit.balance < sub.price && <p className="text-error">{T("Rophix.Account:Label.NotEnoughCreditToRenew")}</p>}
							{sub.autoRenew
								? <button type="button" className="btn-control-md acct-settings-btn" disabled={busy} onClick={() => renewal(false)}>{T("Rophix.Account:Action.CancelRenewal")}</button>
								: <button type="button" className="btn-secondary-md acct-settings-btn" disabled={busy} onClick={() => renewal(true)}>{T("Rophix.Account:Action.ResumeRenewal")}</button>}
							{err && <p className="text-error">{err}</p>}
						</>
					) : (
						<>
							<p>{user.premium ? T("Rophix.Account:Label.YouHaveRobloxPremium") : T("Rophix.Account:Label.YouDonTHaveAMembership")}</p>
							{sub && sub.status === "Lapsed" && <p className="text-error">{T("Rophix.Account:Label.SubscriptionLapsed")}</p>}
							{!user.premium && <a className="btn-secondary-md acct-settings-btn acct-upgrade-membership" href="/premium/membership?ctx=settings">{T("Feature.Item:Action.GetPremium")}</a>}
						</>
					)}
				</div>
			</Section>
		</>
	);
}

function FieldError({ text }) {
	return text ? <p className="text-error modal-error-message">{text}</p> : null;
}

function DisplayNameModal({ api, user, onClose, onDone }) {
	const [name, setName] = useState(user.displayName || "");
	const [err, setErr] = useState("");
	const [busy, setBusy] = useState(false);
	async function go() {
		setBusy(true); setErr("");
		try { await api("users", "/v1/users/" + user.id + "/display-names", "PATCH", { newDisplayName: name.trim() }); onDone(); }
		catch (e) { setErr(e.message || T("Feature.Friends:Message.ForGeneralError")); setBusy(false); }
	}
	return (
		<Modal title={T("Feature.AccountSettings:Label.ConfigureDN")} className="modal-window" onClose={onClose}
			footer={<div className="modal-buttons"><button type="button" className="btn-primary-md modal-button" disabled={busy || !name.trim() || name.trim() === user.displayName} onClick={go}>{T("CommonUI.Controls:Action.Save")}</button><button type="button" className="btn-control-md modal-button" onClick={onClose}>{T("CommonUI.Controls:Action.Cancel")}</button></div>}>
			<form className="form-horizontal" onSubmit={e => { e.preventDefault(); go(); }}>
				<div className="form-group">
					<label className="form-control-label" htmlFor="display-name-input">{T("Feature.AccountSettings:Label.DisplayNameSettingV2")}</label>
					<input id="display-name-input" className="form-control input-field" maxLength={20} autoFocus value={name} onChange={e => setName(e.target.value)} />
					<p className="text-footer">{T("Rophix.Account:Label.3To20CharactersLettersNumbers")}</p>
					<FieldError text={err} />
				</div>
			</form>
		</Modal>
	);
}

function UsernameModal({ api, user, onClose, onDone }) {
	const [name, setName] = useState("");
	const [password, setPassword] = useState("");
	const [err, setErr] = useState("");
	const [busy, setBusy] = useState(false);
	const short = (user.robux || 0) < 1000;
	async function go() {
		setBusy(true); setErr("");
		try { await api("auth", "/v1/username", "POST", { username: name.trim(), password }); onDone(); }
		catch (e) { setErr(e.message || T("Feature.Friends:Message.ForGeneralError")); setBusy(false); }
	}
	return (
		<Modal title={T("Feature.AccountSettings:Description.Dialog.ChangeUsernameTitle")} className="modal-window" onClose={onClose}
			footer={<div className="modal-buttons"><button type="button" className="btn-primary-md modal-button" disabled={busy || short || !name.trim() || !password} onClick={go}>{T("Feature.Chat:Label.BuyButton")} <span className="icon-robux-white-16x16" /> 1,000</button><button type="button" className="btn-control-md modal-button" onClick={onClose}>{T("CommonUI.Controls:Action.Cancel")}</button></div>}>
			<form className="form-horizontal" onSubmit={e => { e.preventDefault(); if (!short) go(); }}>
				<div className="form-group">
					<label className="form-control-label" htmlFor="username-input">{T("Rophix.Account:Label.NewUsername")}</label>
					<input id="username-input" className="form-control input-field" maxLength={20} autoFocus value={name} onChange={e => setName(e.target.value)} />
				</div>
				<div className="form-group">
					<label className="form-control-label" htmlFor="username-password">{T("Feature.AccountSecurityPrompt:Label.CurrentPassword")}</label>
					<input id="username-password" type="password" className="form-control input-field" value={password} onChange={e => setPassword(e.target.value)} autoComplete="current-password" />
					<FieldError text={err || (short ? T("Rophix.Account:Label.YouNeed1000RobuxTo") : "")} />
				</div>
				<p className="change-username-important-info text-description">{T("Rophix.Account:Label.ChangingYourUsernameCosts1000")}</p>
			</form>
		</Modal>
	);
}

function PasswordModal({ api, onClose, onDone }) {
	const [cur, setCur] = useState("");
	const [next, setNext] = useState("");
	const [again, setAgain] = useState("");
	const [err, setErr] = useState("");
	const [busy, setBusy] = useState(false);
	const mismatch = again && next !== again;
	async function go() {
		if (mismatch) return;
		setBusy(true); setErr("");
		try { await api("auth", "/v1/user/passwords/change", "POST", { currentPassword: cur, newPassword: next }); onDone(); }
		catch (e) { setErr(e.message || T("Feature.Friends:Message.ForGeneralError")); setBusy(false); }
	}
	return (
		<Modal title={T("Feature.AccountSecurityPrompt:Action.AbortDismissForeverChangePassword")} className="modal-window" onClose={onClose}
			footer={<div className="modal-buttons"><button type="button" className="btn-primary-md modal-button" disabled={busy || !cur || !next || next !== again} onClick={go}>{T("Feature.AccountSettings:Action.Dialog.ChangePassword")}</button><button type="button" className="btn-control-md modal-button" onClick={onClose}>{T("CommonUI.Controls:Action.Cancel")}</button></div>}>
			<form className="form-horizontal" onSubmit={e => { e.preventDefault(); go(); }}>
				<div className="form-group">
					<label className="form-control-label" htmlFor="pw-current">{T("Feature.AccountSecurityPrompt:Label.CurrentPassword")}</label>
					<input id="pw-current" type="password" className="form-control input-field" autoFocus value={cur} onChange={e => setCur(e.target.value)} autoComplete="current-password" />
				</div>
				<div className="form-group">
					<label className="form-control-label" htmlFor="pw-new">{T("Feature.AccountSecurityPrompt:Label.NewPassword")}</label>
					<input id="pw-new" type="password" className="form-control input-field" value={next} onChange={e => setNext(e.target.value)} autoComplete="new-password" />
				</div>
				<div className="form-group">
					<label className="form-control-label" htmlFor="pw-again">{T("Feature.AccountSettings:Label.Dialog.ChangePasswordConfirm")}</label>
					<input id="pw-again" type="password" className="form-control input-field" value={again} onChange={e => setAgain(e.target.value)} autoComplete="new-password" />
					<FieldError text={err || (mismatch ? T("Authentication.SignUp:Response.PasswordMismatch") : "")} />
				</div>
			</form>
		</Modal>
	);
}
