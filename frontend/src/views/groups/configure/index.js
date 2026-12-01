import React, { useCallback, useEffect, useRef, useState } from "react";
import { SITE_NAME } from "../../../i18n";
import { Redirect, useLocation } from "react-router-dom";
import { useAuthStore } from "../../../stores/AuthStore";
import { useConfigStore } from "../../../stores/ConfigStore";
import Thumb from "../../../components/common/thumb";
import SystemFeedback, { useSystemFeedback } from "../../../components/common/systemFeedback";
import { GroupModal } from "../tabs";
import { t, abbreviate, groupUrl, profileUrl, useApi, errText } from "../shared";
import { SearchDropdown, useOutside } from "./common";
import Members from "./members";
import { RoleEditor, CreateRoleModal } from "./roles";
import { Summary, Sales, Payouts } from "./revenue";
import { Allies, Enemies } from "./affiliates";
import AuditLog from "./audit";
import "../../../styles/pages/groups/details.css";
import "../../../styles/pages/groups/configure.css";

const stateFromHash = () => {
	const m = (window.location.hash || "").replace(/^#!?\/?/, "").split("/");
	return { name: m[0] || "", sub: m[1] || "" };
};

function Information({ ctx, flash, reload }) {
	const api = useApi();
	const { apiUrl } = useConfigStore();
	const { group, meta } = ctx;
	const [description, setDescription] = useState(group.description || "");
	const [saving, setSaving] = useState(false);
	const [iconBusy, setIconBusy] = useState(false);
	const [iconVersion, setIconVersion] = useState(0);
	const [owner, setOwner] = useState(null);
	const fileRef = useRef(null);
	const max = meta.groupConfiguration.descriptionMaxLength;

	async function saveDescription() {
		setSaving(true);
		try {
			await api("groups", "/v1/groups/" + group.id + "/description", "PATCH", { description });
			flash(t("Message.SettingUpdated"));
			reload();
		} catch (e) { flash(errText(e), "warning"); }
		finally { setSaving(false); }
	}

	async function upload(e) {
		const f = e.target.files && e.target.files[0];
		if (!f) return;
		setIconBusy(true);
		const form = new FormData();
		form.append("files", f);
		try {
			const res = await fetch(apiUrl("groups", "/v1/groups/icon?groupId=" + group.id), { method: "PATCH", credentials: "include", body: form });
			const body = await res.json().catch(() => null);
			if (!res.ok) flash((body && body.errors && body.errors[0] && body.errors[0].message) || t("Message.InvalidFileType"), "warning");
			else { flash(t("Message.SettingUpdated")); setIconVersion(Date.now()); }
		} catch (err) { flash(t("Message.DefaultError"), "warning"); }
		finally { setIconBusy(false); fileRef.current.value = ""; }
	}

	return (
		<div className="section configure-group-information">
			<div className="container-header"><h2>{t("Heading.Information")}</h2></div>
			<div className="section-content remove-panel configure-group-information">
				<div className="form-group border-bottom">
					<span>{t("Label.Owner")}</span>
					{ctx.isOwner && (
						<div className="owner-link-buttons">
							<button className="save-button btn-secondary-md change-owner-link-button" onClick={() => setOwner({ pick: null })}>{t("Label.ChangeOwner")}</button>
						</div>
					)}
				</div>
				<span className="text-label">{group.owner ? group.owner.displayName : t("Label.NoOne")}</span>
			</div>
			<div className="section-content remove-panel configure-group-information">
				<div className="form-group border-bottom"><span>{t("Label.Icon")}</span></div>
				<div className="configure-group-icon">
					<span className="thumbnail-2d-container group-icon-preview"><Thumb kind="group" id={group.id} size="150x150" version={iconVersion} alt={group.name} /></span>
					<input ref={fileRef} type="file" accept=".png,.jpg,.jpeg,.bmp,image/png,image/jpeg,image/bmp" disabled={iconBusy} onChange={upload} />
				</div>
			</div>
			<div className="section-content remove-panel configure-group-information">
				<div className="form-group border-bottom"><span>{t("Heading.Description")}</span></div>
				<div className="form-group form-has-feedback">
					<textarea className="form-control input-field" rows="6" maxLength={max} value={description} onChange={e => setDescription(e.target.value)} />
					<p className="form-control-label">{description.length + "/" + max}</p>
				</div>
				<button className="save-button btn-secondary-md" disabled={saving || description === (group.description || "")} onClick={saveDescription}>{t("Action.Save")}</button>
			</div>

			{owner && (
				<ChangeOwner ctx={ctx} onClose={() => setOwner(null)} onDone={() => { setOwner(null); window.location.href = groupUrl(group); }} flash={flash} />
			)}
		</div>
	);
}

function ChangeOwner({ ctx, onClose, onDone, flash }) {
	const api = useApi();
	const [pick, setPick] = useState(null);
	const [loading, setLoading] = useState(false);
	const [error, setError] = useState("");
	const [busy, setBusy] = useState(false);
	async function select(u) {
		setLoading(true);
		setError("");
		try {
			const r = await api("groups", "/v1/users/" + u.id + "/groups/roles");
			const g = (r.data || []).find(x => x.group.id === ctx.group.id);
			if (!g || u.id === ctx.me.id) { setPick(null); setError(t("Message.UserNotInGroup")); }
			else setPick({ id: u.id, displayName: u.displayName, role: g.role.name });
		} catch (e) { setError(t("Message.DefaultError")); }
		finally { setLoading(false); }
	}
	async function change() {
		setBusy(true);
		try {
			await api("groups", "/v1/groups/" + ctx.group.id + "/change-owner", "POST", { userId: pick.id });
			onDone();
		} catch (e) { flash(errText(e), "warning"); setBusy(false); }
	}
	return (
		<GroupModal title={t("Label.ChangeOwner")} onClose={onClose} buttons={(
			<>
				<button type="button" className="modal-button btn-primary-md" disabled={loading || !pick || busy} onClick={change}>{t("Action.OK")}</button>
				<button type="button" className="modal-button btn-secondary-md" onClick={onClose}>{t("Action.Cancel")}</button>
			</>
		)}>
			<div id="change-owner">
				<p className="body-text text-description">{t("Label.SelectNewOwner")}</p>
				<SearchDropdown targetType="User" onSelect={select} error={error} />
				<div className="avatar-card">
					{loading && <span className="spinner spinner-sm" />}
					{pick && !loading && (
						<div className="avatar-card-container">
							<div className="avatar avatar-headshot avatar-headshot-sm">
								<a className="avatar-card-link" href={profileUrl(pick.id)} target="_blank" rel="noreferrer"><span className="avatar-card-image thumbnail-2d-container"><Thumb kind="headshot" id={pick.id} size="48x48" alt="" /></span></a>
							</div>
							<div className="avatar-card-caption">
								<div className="text-overflow avatar-name">{pick.displayName}</div>
								<div className="avatar-card-label text-overflow">{pick.role}</div>
							</div>
						</div>
					)}
				</div>
				<div className="border-warning group-modal-warning">
					<span className="icon-warning-orange" />
					<span id="change-owner-warning" className="text-warning form-warning-text">{t("Description.ChangeOwnerWarning")}</span>
				</div>
			</div>
		</GroupModal>
	);
}

function Settings({ ctx, flash, onSettings }) {
	const api = useApi();
	const s = ctx.settings;
	async function set(patch) {
		const next = { ...s, ...patch };
		onSettings(next);
		try {
			await api("groups", "/v1/groups/" + ctx.group.id + "/settings", "PATCH", patch);
			flash(t("Message.SettingUpdated"));
		} catch (e) { onSettings(s); flash(errText(e), "warning"); }
	}
	const check = (id, label, key) => (
		<div className="checkbox">
			<input id={id} type="checkbox" checked={!!s[key]} onChange={e => set({ [key]: e.target.checked })} />
			<label htmlFor={id}>{t(label)}</label>
		</div>
	);
	return (
		<div className="section configure-group-settings">
			<div className="container-header"><h2>{t("Heading.Settings")}</h2></div>
			<div className="section-content">
				<div className="form-group">
					<label className="text-label">{t("Heading.JoinRequirements")}</label>
					<div className="radio">
						<input type="radio" id="anyone-can-join" name="join" checked={!s.isApprovalRequired} onChange={() => set({ isApprovalRequired: false })} />
						<label htmlFor="anyone-can-join">{t("Label.AnyoneCanJoin")}</label>
					</div>
					<div className="radio">
						<input type="radio" id="manual-approval" name="join" checked={!!s.isApprovalRequired} onChange={() => set({ isApprovalRequired: true })} />
						<label htmlFor="manual-approval">{t("Label.ManualApproval")}</label>
					</div>
				</div>
				<div className="rbx-divider" />
				{check("funds-visible", "Label.FundsVisible", "areGroupFundsVisible")}
				{check("games-visible", "Label.GamesVisible", "areGroupGamesVisible")}
				{check("allow-enemies", "Label.AllowDeclarations ", "areEnemiesAllowed")}
			</div>
		</div>
	);
}

function Menu({ options, state, go }) {
	const [open, setOpen] = useState(false);
	const ref = useOutside(open, () => setOpen(false));
	const cur = options.find(o => o.name === state.name) || options[0];
	return (
		<configure-group-menu>
			<div className="menu-vertical-container">
				<ul id="groups-configure-vertical-menu" className="menu-vertical submenus">
					{options.map(o => (
						<li key={o.name} className={"menu-option" + (cur && cur.name === o.name ? " active" : "")}>
							<a className="menu-option-content" onClick={() => go(o.name, o.subs && o.subs.length ? o.subs[0].name : "")}>
								<span className="menu-text font-caption-header text-overflow">{o.label}</span>
								{o.pending > 0 && <span className="notification-blue notification menu-pill">{abbreviate(o.pending)}</span>}
								{o.subs && o.subs.length > 0 && <span className="icon-right-16x16" />}
							</a>
							{o.subs && o.subs.length > 0 && (
								<div className="menu-secondary-container">
									<ul className="menu-secondary">
										{o.subs.map(s => (
											<li key={s.name} className={"menu-secondary-option text-overflow" + (cur && cur.name === o.name && state.sub === s.name ? " active" : "")}
												onClick={e => { e.stopPropagation(); go(o.name, s.name); }}>
												<span className="menu-text font-caption-header">{s.label}</span>
											</li>
										))}
									</ul>
								</div>
							)}
						</li>
					))}
				</ul>
			</div>
			<div className="menu-dropdown-container input-group-btn" ref={ref}>
				<div className={"input-group-btn menu-dropdown" + (open === "main" ? " open" : "")}>
					<button type="button" className="input-dropdown-btn" onClick={() => setOpen(open === "main" ? false : "main")}>
						<span className="rbx-selection-label">{cur ? cur.label : ""}</span><span className="icon-down-16x16" />
					</button>
					<ul id="groups-configure-dropdown-menu" className="dropdown-menu" role="menu">
						{options.map(o => (
							<li key={o.name} className={cur && cur.name === o.name ? "active" : undefined} onClick={() => { setOpen(false); go(o.name, o.subs && o.subs.length ? o.subs[0].name : ""); }}>
								<a className="menu-option-content"><span>{o.label}</span></a>
							</li>
						))}
					</ul>
				</div>
				{cur && cur.subs && cur.subs.length > 0 && (
					<div className={"input-group-btn submenu-dropdown" + (open === "sub" ? " open" : "")}>
						<button type="button" className="input-dropdown-btn" onClick={() => setOpen(open === "sub" ? false : "sub")}>
							<span className="rbx-selection-label">{(cur.subs.find(s => s.name === state.sub) || cur.subs[0]).label}</span><span className="icon-down-16x16" />
						</button>
						<ul className="dropdown-menu" role="menu">
							{cur.subs.map(s => (
								<li key={s.name} className={state.sub === s.name ? "active" : undefined} onClick={() => { setOpen(false); go(cur.name, s.name); }}><a>{s.label}</a></li>
							))}
						</ul>
					</div>
				)}
			</div>
		</configure-group-menu>
	);
}

export default function ConfigureGroup() {
	const { user } = useAuthStore();
	const api = useApi();
	const location = useLocation();
	const groupId = Number(new URLSearchParams(location.search).get("id"));
	const [alert, flash] = useSystemFeedback();
	const [group, setGroup] = useState(null);
	const [membership, setMembership] = useState(null);
	const [roles, setRoles] = useState(null);
	const [settings, setSettings] = useState(null);
	const [meta, setMeta] = useState(null);
	const [funds, setFunds] = useState(null);
	const [pending, setPending] = useState(0);
	const [error, setError] = useState("");
	const [state, setState] = useState(stateFromHash);
	const [creatingRole, setCreatingRole] = useState(false);

	const loadGroup = useCallback(() => api("groups", "/v1/groups/" + groupId).then(g => { setGroup(g); document.title = t("Heading.ConfigureGroup", { groupName: g.name }) + " - " + SITE_NAME; }), [groupId]);
	const loadRoles = useCallback(() => api("groups", "/v1/groups/" + groupId + "/roles").then(r => setRoles(r.roles || [])), [groupId]);
	const loadFunds = useCallback(() => api("economy", "/v1/groups/" + groupId + "/currency").then(r => setFunds(r.robux)).catch(() => setFunds(null)), [groupId]);
	const loadPending = useCallback(() => api("groups", "/v1/groups/" + groupId + "/join-requests?limit=100").then(r => setPending((r.data || []).length)).catch(() => setPending(0)), [groupId]);

	useEffect(() => {
		if (!user || !groupId) return;
		Promise.all([
			loadGroup(), loadRoles(),
			api("groups", "/v1/groups/" + groupId + "/membership").then(setMembership),
			api("groups", "/v1/groups/" + groupId + "/settings").then(setSettings),
			api("groups", "/v1/groups/configuration/metadata").then(setMeta)
		]).catch(() => setError(t("Message.LoadGroupError")));
	}, [groupId, user && user.id]);

	useEffect(() => {
		const on = () => setState(stateFromHash());
		window.addEventListener("hashchange", on);
		return () => window.removeEventListener("hashchange", on);
	}, []);

	const perms = membership && membership.permissions;
	useEffect(() => {
		if (!perms) return;
		if (perms.groupEconomyPermissions.spendGroupFunds) loadFunds();
		if (perms.groupMembershipPermissions.inviteMembers) loadPending();
	}, [!!perms]);

	if (!user) return <Redirect to={"/login?ReturnUrl=" + encodeURIComponent("/groups/configure?id=" + groupId)} />;
	if (!groupId) return <Redirect to="/my/groups" />;
	if (error) return <div className="section-content-off">{error}</div>;
	if (!group || !membership || !roles || !settings || !meta) return <div className="spinner spinner-default" />;
	if (!membership.canConfigure) return <Redirect to={groupUrl(group)} />;

	const isOwner = !!(group.owner && group.owner.userId === user.id);
	const myRank = isOwner ? 255 : membership.userRole.role.rank;
	const memberPerms = perms.groupMembershipPermissions;
	const options = [];
	if (isOwner) options.push({ name: "information", label: t("Heading.Information") }, { name: "settings", label: t("Heading.Settings") });
	if (memberPerms.changeRank || memberPerms.removeMembers || memberPerms.inviteMembers) options.push({ name: "members", label: t("Heading.Members"), pending });
	if (isOwner) options.push({ name: "roles", label: t("Heading.Roles"), subs: roles.slice().reverse().map(r => ({ name: String(r.id), label: r.name })) });
	if (perms.groupEconomyPermissions.spendGroupFunds) options.push({ name: "revenue", label: t("Heading.Revenue"), subs: [
		{ name: "summary", label: t("Heading.Summary") }, { name: "sales", label: t("Heading.Sales") }] },
		{ name: "payouts", label: t("Heading.Payouts") });
	if (perms.groupManagementPermissions.manageRelationships) options.push({ name: "affiliates", label: t("Heading.Affiliates"), subs: [
		{ name: "allies", label: t("Heading.Allies") }].concat(settings.areEnemiesAllowed ? [{ name: "enemies", label: t("Heading.Enemies") }] : []) });
	if (perms.groupManagementPermissions.viewAuditLogs) options.push({ name: "auditLog", label: t("Heading.AuditLog") });

	const cur = options.find(o => o.name === state.name) || options[0];
	const sub = cur && cur.subs && cur.subs.length ? (cur.subs.find(s => s.name === state.sub) || cur.subs[0]).name : "";
	const go = (name, s) => { window.location.hash = "!/" + name + (s ? "/" + s : ""); setState({ name, sub: s || "" }); };
	const ctx = { group, membership, perms, roles, settings, meta, me: { id: user.id }, isOwner, myRank, pendingCount: pending };
	const role = cur && cur.name === "roles" ? roles.find(r => String(r.id) === sub) : null;

	return (
		<div id="group-container" className="group-page">
			<SystemFeedback alert={alert} />
			<div className="section configure-group">
				<div className="container-header">
					<h1 className="configure-group-title"><span>{t("Heading.ConfigureGroup", { groupName: group.name })}</span></h1>
					<div>
						<span className="text-label">{t("Label.ByOwner")}</span>{" "}
						{group.owner
							? <div className="group-owner-configure-container"><a href={profileUrl(group.owner.userId)} className="text-name name">{group.owner.displayName}</a></div>
							: <span className="group-owner-name">{t("Label.NoOne")}</span>}
						{funds === null && <a href={groupUrl(group)} className="btn-secondary-xs btn-more see-all-link-icon">{t("Action.BackToGroup")}</a>}
					</div>
					{funds !== null && (
						<div>
							<span className="text-label icon-robux-container">
								<span>{t("Label.GroupFunds")}</span> <span className="icon-robux-16x16" /> <span className="text-robux">{funds.toLocaleString()}</span>
							</span>
							<a href={groupUrl(group)} className="btn-secondary-xs btn-more see-all-link-icon">{t("Action.BackToGroup")}</a>
						</div>
					)}
				</div>
				<div className="col-xs-12">
					<div className="tab-content-group">
						<Menu options={options} state={{ name: cur ? cur.name : "", sub }} go={go} />
						<div className="tab-content configure-group-details">
							{cur && cur.name === "information" && <Information ctx={ctx} flash={flash} reload={loadGroup} />}
							{cur && cur.name === "settings" && <Settings ctx={ctx} flash={flash} onSettings={setSettings} />}
							{cur && cur.name === "members" && <Members ctx={ctx} flash={flash} onCount={() => { loadPending(); loadRoles(); loadGroup(); }} />}
							{cur && cur.name === "roles" && (
								<div className="section configure-group-roles">
									<div className="container-header">
										<h2 className="group-title-with-input">{t("Heading.Roles")}</h2>
										<button type="button" className="btn-secondary-md" onClick={() => setCreatingRole(true)}>{t("Action.CreateRole")}</button>
									</div>
									{role && <RoleEditor key={role.id} ctx={ctx} role={role} flash={flash} onChanged={gone => { loadRoles(); if (gone) go("roles", ""); }} />}
								</div>
							)}
							{cur && cur.name === "revenue" && sub === "summary" && <Summary ctx={ctx} />}
							{cur && cur.name === "revenue" && sub === "sales" && <Sales ctx={ctx} />}
							{cur && cur.name === "payouts" && <Payouts ctx={ctx} flash={flash} funds={funds} reloadFunds={loadFunds} />}
							{cur && cur.name === "affiliates" && sub === "allies" && <Allies ctx={ctx} flash={flash} />}
							{cur && cur.name === "affiliates" && sub === "enemies" && <Enemies ctx={ctx} flash={flash} />}
							{cur && cur.name === "auditLog" && <AuditLog ctx={ctx} />}
						</div>
					</div>
				</div>
			</div>
			{creatingRole && (
				<CreateRoleModal ctx={ctx} balance={user.robux || 0} onClose={() => setCreatingRole(false)}
					onCreated={r => { setCreatingRole(false); flash(t("Message.RoleUpdateSuccess")); loadRoles().then(() => go("roles", String(r.id))); }} />
			)}
		</div>
	);
}
