import React, { useState } from "react";
import Thumb from "../../../components/common/thumb";
import { t, fullDate, profileUrl, useApi } from "../shared";
import { GroupDropdown, Pager, useCursorList } from "./common";

const TYPES = ["DeletePost", "RemoveMember", "AcceptJoinRequest", "DeclineJoinRequest", "PostStatus", "ChangeRank", "SendAllyRequest",
	"CreateEnemy", "AcceptAllyRequest", "DeclineAllyRequest", "DeleteAlly", "DeleteEnemy", "SpendGroupFunds", "ChangeOwner", "Claim",
	"Rename", "ChangeDescription"];

const esc = s => String(s == null ? "" : s).replace(/[&<>"]/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", "\"": "&quot;" }[c]));
const link = (href, text) => "<a class=\"text-link\" href=\"" + href + "\">" + esc(text) + "</a>";

function describe(log) {
	const d = log.description || {};
	const vars = {
		actor: link(profileUrl(log.actor.user.userId), log.actor.user.username),
		user: d.TargetId ? link(profileUrl(d.TargetId), d.TargetName) : "",
		group: esc(d.TargetGroupName),
		oldRoleSet: esc(d.OldRoleSetName), newRoleSet: esc(d.NewRoleSetName),
		newDescription: esc(d.NewDescription), groupStatus: esc(d.Text), postDesc: esc(d.PostDesc),
		newName: esc(d.NewName), oldName: esc(d.OldName), oldDescription: esc(d.OldDescription),
		roleSetName: esc(d.RoleSetName), oldRank: esc(d.OldRank), newRank: esc(d.NewRank),
		amount: d.Amount != null ? "R$" + Number(d.Amount).toLocaleString() : "", item: esc(d.ItemDescription)
	};
	let key = "Message." + log.actionType;
	if (log.actionType === "UpdateRolesetData") {
		if (d.OldName === d.NewName) key = "Message.UpdateRolesetDataDescOnly";
		else if (d.OldDescription === d.NewDescription) key = "Message.UpdateRolesetDataNameOnly";
	}
	const out = t(key, vars);
	return out === key ? vars.actor + " " + esc(log.actionType) : out;
}

export default function AuditLog({ ctx }) {
	const api = useApi();
	const [type, setType] = useState("All");
	const [keyword, setKeyword] = useState("");
	const [userId, setUserId] = useState(null);
	const [notFound, setNotFound] = useState(false);
	const list = useCursorList(cursor => api("groups", "/v1/groups/" + ctx.group.id + "/audit-log?limit=25&sortOrder=Desc"
		+ (type !== "All" ? "&actionType=" + type : "") + (userId ? "&userId=" + userId : "") + (cursor ? "&cursor=" + cursor : "")), [ctx.group.id, type, userId]);

	async function filterKeyword() {
		const k = keyword.trim();
		setNotFound(false);
		if (!k) { setUserId(null); return; }
		try {
			const r = await api("users", "/v1/users/search?keyword=" + encodeURIComponent(k) + "&limit=10");
			const u = (r.data || []).find(x => x.name.toLowerCase() === k.toLowerCase());
			if (u) setUserId(u.id); else setNotFound(true);
		} catch (e) { setNotFound(true); }
	}

	const label = k => (k === "All" ? t("Label.All") : t("Label." + k));
	const rows = notFound ? [] : list.rows || [];
	const day = s => new Date(s).toLocaleDateString("en-US", { month: "short", day: "2-digit", year: "numeric" });
	const time = s => new Date(s).toLocaleTimeString("en-US", { hour: "numeric", minute: "numeric" });

	return (
		<>
			<div className="container-header">
				<h2 className="group-title-with-input">{t("Heading.AuditLog")}</h2>
				<div className="input-group search-container">
					<input className="form-control input-field" placeholder={t("Label.SearchUsers")} value={keyword}
						onChange={e => { setKeyword(e.target.value); if (!e.target.value) { setUserId(null); setNotFound(false); } }}
						onKeyUp={e => { if (e.key === "Enter") filterKeyword(); }} />
					<div className="input-group-btn"><button className="input-addon-btn" type="submit" onClick={filterKeyword}><span className="icon-search" /></button></div>
					<GroupDropdown className="audit-log-type-dropdown" label={label(type)}
						items={["All"].concat(TYPES).map(k => ({ key: k, label: label(k), active: k === type }))} onPick={it => setType(it.key)} />
				</div>
			</div>
			<div className="section">
				{list.busy && !notFound && <div><span className="spinner spinner-default" /></div>}
				{(!list.busy || notFound) && rows.length === 0 && <div className="section-content-off">{list.error ? t("Message.LoadAuditLogsError") : t("Message.NoRecordsFound")}</div>}
				{rows.length > 0 && (
					<table className="audit-log table table-striped">
						<tbody>
							<tr><th className="date">{t("Heading.Date")}</th><th className="user">{t("Heading.User")}</th><th className="description">{t("Heading.Description")}</th></tr>
							{rows.map((log, i) => (
								<tr key={i}>
									<td className="date"><div>{day(log.created)}</div><div>{time(log.created)}</div></td>
									<td className="user">
										<div className="avatar-card">
											<div className="avatar avatar-headshot avatar-headshot-xs">
												<a className="avatar-card-link" href={profileUrl(log.actor.user.userId)}><span className="avatar-card-image thumbnail-2d-container"><Thumb kind="headshot" id={log.actor.user.userId} size="48x48" alt="" /></span></a>
											</div>
											<div className="avatar-card-caption">
												<a className="avatar-card-name text-name text-overflow" href={profileUrl(log.actor.user.userId)}>{log.actor.user.displayName}</a>
												<div className="avatar-card-label text-secondary text-overflow">{"@" + log.actor.user.username}</div>
												<div className="avatar-card-label text-secondary text-overflow">{log.actor.role ? log.actor.role.name : ""}</div>
											</div>
										</div>
									</td>
									<td className="description"><div className="description-text" dangerouslySetInnerHTML={{ __html: describe(log) }} /></td>
								</tr>
							))}
						</tbody>
					</table>
				)}
				<ul className="audit-log vlist">
					{rows.map((log, i) => (
						<li key={i} className="list-item">
							<div className="avatar avatar-headshot avatar-headshot-xs">
								<a className="avatar-card-link" href={profileUrl(log.actor.user.userId)}><span className="avatar-card-image thumbnail-2d-container"><Thumb kind="headshot" id={log.actor.user.userId} size="48x48" alt="" /></span></a>
							</div>
							<div className="audit-log-caption">
								<a className="text-name text-overflow" href={profileUrl(log.actor.user.userId)}>{log.actor.user.displayName}</a>
								<div className="avatar-card-label text-secondary text-overflow">{log.actor.role ? log.actor.role.name : ""}</div>
								<div className="description" dangerouslySetInnerHTML={{ __html: describe(log) }} />
								<div className="text-date-hint">{fullDate(log.created)}</div>
							</div>
						</li>
					))}
				</ul>
				{rows.length > 0 && <Pager {...list.pager} className="table-pager" />}
			</div>
		</>
	);
}
