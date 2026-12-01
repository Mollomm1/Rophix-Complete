import React, { useEffect, useState } from "react";
import { GroupModal } from "../tabs";
import { t, useApi, errText } from "../shared";
import { T } from "../../../i18n";

const CATEGORIES = [
	["groupPostsPermissions", "Heading.PostsPermissions", [
		["viewWall", "ViewWall", "Label.ViewWall"], ["postToWall", "PostToWall", "Label.PostToWall"], ["deleteFromWall", "DeleteFromWall", "Label.DeleteFromWall"],
		["viewStatus", "ViewStatus", "Label.ViewStatus"], ["postToStatus", "PostToStatus", "Label.PostToStatus"]]],
	["groupMembershipPermissions", "Heading.MembershipPermissions", [
		["changeRank", "ChangeRank", "Label.ChangeRanks"], ["inviteMembers", "InviteMembers", "Label.InviteMembers"], ["removeMembers", "RemoveMembers", "Label.RemoveMembers"]]],
	["groupManagementPermissions", "Heading.ManagementPermissions", [
		["manageRelationships", "ManageRelationships", "Label.ManageRelationships"], ["viewAuditLogs", "ViewAuditLogs", "Label.ViewAuditLogs"]]],
	["groupEconomyPermissions", "Heading.EconomyPermissions", [
		["spendGroupFunds", "SpendGroupFunds", "Label.SpendGroupFund"], ["advertiseGroup", "AdvertiseGroup", "Label.AdvertiseGroup"],
		["createItems", "CreateItems", "Label.CreateItem"], ["manageItems", "ManageItems", "Label.ManageItems"],
		["manageGroupGames", "ManageGroupGames", "Label.ManageGroupGames"]]]
];
const GUEST = ["viewWall", "postToWall", "viewStatus"];

// configureGroupRole
export function RoleEditor({ ctx, role, flash, onChanged }) {
	const api = useApi();
	const { group, meta } = ctx;
	const rc = meta.roleConfiguration;
	const [name, setName] = useState(role.name);
	const [description, setDescription] = useState(role.description || "");
	const [rank, setRank] = useState(role.rank);
	const [perms, setPerms] = useState(null);
	const [shown, setShown] = useState({});
	const [saving, setSaving] = useState(false);
	const [del, setDel] = useState(false);
	const fixedRank = role.rank === 0 || role.rank === 255;
	const isOwnerRole = role.rank === 255;

	useEffect(() => {
		setName(role.name); setDescription(role.description || ""); setRank(role.rank); setPerms(null);
		const path = role.rank === 0 ? "/v1/groups/" + group.id + "/roles/guest/permissions" : "/v1/groups/" + group.id + "/roles/" + role.id + "/permissions";
		api("groups", path).then(r => setPerms(r.permissions)).catch(() => setPerms(null));
	}, [role.id]);

	const rankError = !fixedRank && (rank < 1 || rank > 254 || !Number.isInteger(Number(rank))) ? t("Message.InvalidRank") : "";
	const dirty = name !== role.name || description !== (role.description || "") || Number(rank) !== role.rank;

	async function save() {
		setSaving(true);
		try {
			await api("groups", "/v1/groups/" + group.id + "/rolesets/" + role.id, "PATCH", { name: name.trim(), description, rank: Number(rank) });
			flash(t("Message.RoleUpdateSuccess"));
			onChanged();
		} catch (e) { flash(errText(e), "warning"); }
		finally { setSaving(false); }
	}

	async function toggle(cat, key, apiName) {
		const next = !perms[cat][key];
		setPerms(p => ({ ...p, [cat]: { ...p[cat], [key]: next } }));
		try {
			await api("groups", "/v1/groups/" + group.id + "/roles/" + role.id + "/permissions", "PATCH", { permissions: { [apiName]: next } });
			flash(t("Message.PermissionUpdateSuccess"));
		} catch (e) {
			setPerms(p => ({ ...p, [cat]: { ...p[cat], [key]: !next } }));
			flash(errText(e), "warning");
		}
	}

	async function remove() {
		setDel(false);
		try {
			await api("groups", "/v1/groups/" + group.id + "/rolesets/" + role.id, "DELETE");
			flash(t("Message.RoleDeleteSuccess"));
			onChanged(true);
		} catch (e) { flash(errText(e, "Message.CannotDeleteRole"), "warning"); }
	}

	return (
		<div>
			<div className="section-content remove-panel">
				<div className={"form-group form-has-feedback" + (!name ? " form-has-error" : "")}>
					<label className="text-label" htmlFor="role-name">{t("Label.Name")}</label>
					<input id="role-name" className="form-control input-field" maxLength={rc.nameMaxLength} value={name} disabled={role.rank === 0} onChange={e => setName(e.target.value)} />
					<p className="form-control-label">{name ? name.length + "/" + rc.nameMaxLength : t("Message.NameFieldEmpty")}</p>
				</div>
				<div className="form-group form-has-feedback">
					<label className="text-label" htmlFor="role-description">{t("Heading.Description")}</label>
					<textarea id="role-description" className="form-control input-field" rows="4" maxLength={rc.descriptionMaxLength} value={description} disabled={role.rank === 0} onChange={e => setDescription(e.target.value)} />
					{description.length > 0 && <p className="form-control-label">{description.length + "/" + rc.descriptionMaxLength}</p>}
				</div>
				<div className={"form-group form-has-feedback" + (rankError ? " form-has-error" : "")}>
					<label className="text-label" htmlFor="role-rank"><span>{t("Heading.Rank")}</span> ({rc.minRank}-{rc.maxRank})</label>
					<input id="role-rank" className="form-control input-field input-number" type="number" min="1" max="254" value={rank} disabled={fixedRank} onChange={e => setRank(e.target.value)} />
					{rankError && <p className="form-control-label">{rankError}</p>}
				</div>
				{role.rank !== 0 && (
					<div className="input-group-btn">
						<button type="button" className="save-button btn-secondary-md" disabled={!dirty || !name.trim() || !!rankError || saving} onClick={save}>{t("Action.Save")}</button>
					</div>
				)}
			</div>
			{perms && !isOwnerRole && CATEGORIES.map(([cat, heading, rows]) => {
				const list = rows.filter(([key]) => role.rank !== 0 || GUEST.indexOf(key) !== -1);
				if (!list.length) return null;
				const open = shown[cat] !== false;
				return (
					<div key={cat}>
						<div className="container-header">
							<h2>{t(heading)}</h2>
							<a className="btn-fixed-width btn-secondary-xs btn-more see-all-link" onClick={() => setShown(s => ({ ...s, [cat]: !open }))}>{open ? T("Feature.Catalog:Label.Filter.Hide") : T("Feature.Catalog:Label.Filter.Show")}</a>
						</div>
						{open && (
							<div className="section-content">
								{list.map(([key, apiName, label]) => (
									<div key={key} className="permission-row">
										<button id={key + "-toggle"} role="switch" aria-checked={perms[cat][key]} className={"btn-toggle" + (perms[cat][key] ? " on" : "")} onClick={() => toggle(cat, key, apiName)}>
											<span className="toggle-flip" /><span id="toggle-on" className="toggle-on" /><span id="toggle-off" className="toggle-off" />
										</button>
										<label htmlFor={key + "-toggle"}>{t(label)}</label>
										<div className="rbx-divider" />
									</div>
								))}
							</div>
						)}
					</div>
				);
			})}
			{!fixedRank && (
				<div>
					<div className="container-header"><h2>{t("Action.DeleteRole")}</h2></div>
					<div className="section-content section-delete-role">
						{role.memberCount === 0 ? <span>{t("Label.PermDeleteRole")}</span> : <span>{t("Message.RoleWithUsers", { amount: role.memberCount })}</span>}
						<button className="btn-alert-md save-button" disabled={role.memberCount > 0} onClick={() => setDel(true)} id="btn-delete-role">{t("Action.DeleteRole")}</button>
					</div>
				</div>
			)}
			{del && (
				<GroupModal title={t("Action.DeleteRole")} onClose={() => setDel(false)} buttons={(
					<>
						<button className="modal-button btn-alert-md" onClick={remove}>{t("Action.Delete")}</button>
						<button className="modal-button btn-control-md" onClick={() => setDel(false)}>{t("Action.Cancel")}</button>
					</>
				)}>
					<p className="body-text text-description">{t("Label.PermDeleteRole")}</p>
				</GroupModal>
			)}
		</div>
	);
}

export function CreateRoleModal({ ctx, balance, onClose, onCreated }) {
	const api = useApi();
	const rc = ctx.meta.roleConfiguration;
	const [name, setName] = useState("");
	const [description, setDescription] = useState("");
	const [rank, setRank] = useState("");
	const [touched, setTouched] = useState({});
	const [busy, setBusy] = useState(false);
	const [error, setError] = useState("");
	const remaining = balance - rc.cost;

	async function create() {
		setBusy(true);
		setError("");
		try {
			const r = await api("groups", "/v1/groups/" + ctx.group.id + "/rolesets/create", "POST", { name: name.trim(), description, rank: Number(rank) });
			onCreated(r);
		} catch (e) { setError(errText(e, "Message.UnableToPurchaseRole")); setBusy(false); }
	}

	return (
		<GroupModal title={t("Action.CreateRole")} onClose={onClose}
			buttons={(
				<>
					<button type="button" className="modal-button btn-secondary-md" onClick={onClose}>{t("Action.Cancel")}</button>
					<button type="button" className="modal-button btn-growth-md purchase-button" disabled={!name.trim() || !rank || remaining < 0 || busy} onClick={create}>
						<span className="icon-robux-white-16x16" /> <span>{rc.cost}</span>
					</button>
				</>
			)}
			footer={(
				<div className="modal-footer-note">
					{!error && remaining >= 0 && <div className="text-footer">{t("Message.TransactionsBalance", { balance: "R$" + remaining.toLocaleString() })}</div>}
					{!error && remaining < 0 && <div className="text-footer text-error">{t("Message.NotEnoughFunds")}</div>}
					{error && <div className="text-footer text-error">{error}</div>}
				</div>
			)}>
			<p className="body-text text-description">{t("Message.PurchaseRole", { cost: "R$" + rc.cost })}</p>
			<div className={"form-group form-has-feedback" + (touched.name && !name ? " form-has-error" : "")}>
				<label className="text-label" htmlFor="new-role-name">{t("Label.Name")}</label>
				<input id="new-role-name" className="form-control input-field" maxLength={rc.nameMaxLength} value={name} onChange={e => setName(e.target.value)} onBlur={() => setTouched(x => ({ ...x, name: true }))} />
				{touched.name && !name && <p className="form-control-label">{t("Message.NameFieldEmpty")}</p>}
				{name.length > 0 && <p className="form-control-label">{name.length + "/" + rc.nameMaxLength}</p>}
			</div>
			<div className="form-group form-has-feedback">
				<label className="text-label" htmlFor="new-role-description">{t("Heading.Description")}</label>
				<textarea id="new-role-description" className="form-control input-field" rows="4" maxLength={rc.descriptionMaxLength} value={description} onChange={e => setDescription(e.target.value)} />
			</div>
			<div className={"form-group form-has-feedback" + (touched.rank && !rank ? " form-has-error" : "")}>
				<label className="text-label" htmlFor="new-role-rank"><span>{t("Heading.Rank")}</span> <span>(1-254)</span></label>
				<input id="new-role-rank" className="form-control input-field input-number" type="number" min="1" max="254" value={rank} onChange={e => setRank(e.target.value)} onBlur={() => setTouched(x => ({ ...x, rank: true }))} />
			</div>
		</GroupModal>
	);
}
