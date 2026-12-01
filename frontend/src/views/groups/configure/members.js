import React, { useState } from "react";
import Thumb from "../../../components/common/thumb";
import { GroupModal } from "../tabs";
import { t, abbreviate, profileUrl, useApi, errText } from "../shared";
import { GroupDropdown, Pager, MoreMenu, useCursorList } from "./common";

// configureGroupMemberCard
function MemberCard({ member, configurable, canChange, canExile, onRole, onExile }) {
	return (
		<li className="list-item avatar-card">
			<div className="avatar-card-container">
				<div className="avatar-card-content">
					<div className="avatar avatar-card-fullbody">
						<a href={profileUrl(member.userId)}>
							<span className="avatar-card-image thumbnail-2d-container"><Thumb kind="headshot" id={member.userId} size="150x150" alt={member.displayName} /></span>
						</a>
					</div>
					<div className="avatar-card-caption avatar-card-caption-with-menu">
						<span>
							<div className="group-member-name-container">
								<a href={profileUrl(member.userId)} className="avatar-name text-overflow" title={member.displayName}>{member.displayName}</a>
							</div>
							<div className="avatar-card-label text-overflow">{"@" + member.username}</div>
						</span>
					</div>
					{canExile && (
						<MoreMenu>
							<li id="exile-user"><button onClick={() => onExile(member)}>{t("Action.ExileUser")}</button></li>
						</MoreMenu>
					)}
				</div>
				<GroupDropdown className="avatar-card-btns" label={member.role ? member.role.name : ""} disabled={!canChange}
					items={configurable.map(r => ({ key: r.id, label: r.name, active: member.role && r.id === member.role.id, role: r }))}
					onPick={it => onRole(member, it.role)} />
			</div>
		</li>
	);
}

function MembersList({ ctx, flash }) {
	const api = useApi();
	const { group, roles, myRank, perms } = ctx;
	const all = { id: 0, name: t("Label.All") };
	const [filter, setFilter] = useState(all);
	const [keyword, setKeyword] = useState("");
	const [found, setFound] = useState(null); // search result replaces the list
	const [searchError, setSearchError] = useState("");
	const [modal, setModal] = useState(null);
	const shown = roles.filter(r => r.rank > 0);
	const configurable = shown.filter(r => r.rank < myRank && r.rank < 255);

	const list = useCursorList(cursor => {
		if (filter.id === 0)
			return api("groups", "/v1/groups/" + group.id + "/users?limit=10&sortOrder=Desc" + (cursor ? "&cursor=" + cursor : ""))
				.then(r => ({ ...r, data: (r.data || []).map(x => ({ ...x.user, role: x.role })) }));
		return api("groups", "/v1/groups/" + group.id + "/roles/" + filter.id + "/users?limit=10&sortOrder=Desc" + (cursor ? "&cursor=" + cursor : ""))
			.then(r => ({ ...r, data: (r.data || []).map(u => ({ ...u, role: filter })) }));
	}, [group.id, filter.id]);

	async function search() {
		const k = keyword.trim();
		setSearchError("");
		if (!k) { setFound(null); return; }
		try {
			const r = await api("users", "/v1/users/search?keyword=" + encodeURIComponent(k) + "&limit=10");
			const u = (r.data || []).find(x => x.name.toLowerCase() === k.toLowerCase()) || (r.data || [])[0];
			const m = u && await api("groups", "/v1/users/" + u.id + "/groups/roles");
			const g = m && (m.data || []).find(x => x.group.id === group.id);
			if (!g) { setFound([]); setSearchError(t("Label.NoResults", { searchTerm: k })); return; }
			setFound([{ userId: u.id, username: u.name, displayName: u.displayName, role: g.role }]);
		} catch (e) { setFound([]); setSearchError(t("Label.NoResults", { searchTerm: k })); }
	}

	async function changeRole(member, role) {
		try {
			await api("groups", "/v1/groups/" + group.id + "/users/" + member.userId, "PATCH", { roleId: role.id });
			const upd = rows => rows.map(x => (x.userId === member.userId ? { ...x, role } : x));
			list.setRows(upd);
			if (found) setFound(upd(found));
			flash(t("Message.SuccessfullyUpdatedRole"));
		} catch (e) { flash(errText(e), "warning"); }
	}

	async function exile() {
		const m = modal;
		setModal(null);
		try {
			if (m.deletePosts) await api("groups", "/v1/groups/" + group.id + "/wall/users/" + m.member.userId + "/posts", "DELETE");
			await api("groups", "/v1/groups/" + group.id + "/users/" + m.member.userId, "DELETE");
			list.setRows(rows => rows.filter(x => x.userId !== m.member.userId));
			if (found) setFound(f => f.filter(x => x.userId !== m.member.userId));
		} catch (e) { flash(errText(e, "Message.ExileUserError"), "warning"); }
	}

	const rows = found || list.rows || [];
	const lower = m => m.role && m.role.rank < myRank && m.userId !== ctx.me.id;

	return (
		<>
			<div className="container-header">
				<h2 className="group-title-with-input">{t("Heading.Members")}</h2>
				<div className="input-group search-container">
					<input className="form-control input-field" type="text" placeholder={t("Label.SearchMembers")} maxLength={120} value={keyword}
						onChange={e => { setKeyword(e.target.value); if (!e.target.value) { setFound(null); setSearchError(""); } }}
						onKeyUp={e => { if (e.key === "Enter") search(); }} />
					<div className="input-group-btn">
						<button className="input-addon-btn" type="submit" onClick={search}><span className="icon-search" /></button>
					</div>
					<GroupDropdown label={filter.name}
						items={[{ key: 0, label: all.name, count: group.memberCount, active: filter.id === 0, role: all }].concat(shown.map(r => ({ key: r.id, label: r.name, count: r.memberCount, active: r.id === filter.id, role: r })))}
						onPick={it => { setFound(null); setKeyword(""); setFilter(it.role); }} />
				</div>
			</div>
			{list.busy && !found && <div className="spinner spinner-default" />}
			{!list.busy && rows.length === 0 && !searchError && <div className="section-content-off">{t(list.error ? "Message.BuildGroupRolesListError" : "Label.NoMembersInRole")}</div>}
			{searchError && <div className="section-content-off">{searchError}</div>}
			<ul className="hlist avatar-cards">
				{rows.map(m => (
					<MemberCard key={m.userId} member={m} configurable={configurable}
						canChange={perms.groupMembershipPermissions.changeRank && lower(m)}
						canExile={perms.groupMembershipPermissions.removeMembers && lower(m)}
						onRole={changeRole} onExile={member => setModal({ member, deletePosts: false })} />
				))}
			</ul>
			{!found && rows.length > 0 && <Pager {...list.pager} />}

			{modal && (
				<GroupModal title={t("Heading.ExileUserWarning")} onClose={() => setModal(null)}
					buttons={(
						<>
							<button className="modal-button btn-secondary-md" onClick={exile}>{t("Action.Exile")}</button>
							<button className="modal-button btn-control-md" onClick={() => setModal(null)}>{t("Action.Cancel")}</button>
						</>
					)}
					footer={perms.groupPostsPermissions.deleteFromWall && (
						<div className="checkbox">
							<input id="deleteWallPostsByUserCheckbox" type="checkbox" checked={modal.deletePosts} onChange={e => setModal({ ...modal, deletePosts: e.target.checked })} />
							<label htmlFor="deleteWallPostsByUserCheckbox">{t("Label.DeleteAllPostsByUser")}</label>
						</div>
					)}>
					<span className="text-description">{t("Description.ExileUserWarning")}</span>
				</GroupModal>
			)}
		</>
	);
}

// configureGroupMemberRequests
function Requests({ ctx, flash, onCount }) {
	const api = useApi();
	const { group } = ctx;
	const list = useCursorList(cursor => api("groups", "/v1/groups/" + group.id + "/join-requests?limit=10&sortOrder=Desc" + (cursor ? "&cursor=" + cursor : "")), [group.id]);
	const [busy, setBusy] = useState({});

	async function one(userId, accept) {
		setBusy(b => ({ ...b, [userId]: true }));
		try {
			await api("groups", "/v1/groups/" + group.id + "/join-requests/users/" + userId, accept ? "POST" : "DELETE", accept ? {} : undefined);
			list.setRows(rows => rows.filter(r => r.requester.userId !== userId));
			onCount && onCount();
		} catch (e) { flash(errText(e), "warning"); }
		finally { setBusy(b => ({ ...b, [userId]: false })); }
	}

	async function all(accept) {
		const ids = (list.rows || []).map(r => r.requester.userId);
		if (!ids.length) return;
		try {
			await api("groups", "/v1/groups/" + group.id + "/join-requests", accept ? "POST" : "DELETE", { UserIds: ids });
			list.reload();
			onCount && onCount();
		} catch (e) { flash(t(accept ? "Message.UnableToAcceptAllRequests" : "Message.UnableToDeclineAllRequests"), "warning"); }
	}

	return (
		<>
			<div className="container-header">
				<h2 className="group-title-with-input">{t("Heading.Requests")}</h2>
				<div className="input-group search-container requests-button-container">
					<button onClick={() => all(false)} type="button" className="decline-requests-button btn-control-sm">{t("Action.DeclineAll")}</button>
					<button onClick={() => all(true)} type="button" className="accept-requests-button btn-cta-sm">{t("Action.AcceptAll")}</button>
				</div>
			</div>
			<div className="section">
				{list.busy && <span className="spinner spinner-default" />}
				{!list.busy && list.rows.length === 0 && <div className="section-content-off">{t("Message.NoPendingRequests")}</div>}
				<ul className="hlist avatar-cards">
					{(list.rows || []).map(r => (
						<li key={r.requester.userId} className={"list-item avatar-card" + (busy[r.requester.userId] ? " faded" : "")}>
							<div className="avatar-card-container">
								<div className="avatar-card-content">
									<div className="avatar-card-fullbody">
										<a href={profileUrl(r.requester.userId)} className="avatar-card-link">
											<span className="avatar-card-image thumbnail-2d-container"><Thumb kind="headshot" id={r.requester.userId} size="150x150" alt={r.requester.displayName} /></span>
										</a>
									</div>
									<div className="avatar-card-caption">
										<span>
											<div className="group-requester-name-container">
												<a href={profileUrl(r.requester.userId)} className="text-overflow avatar-name">{r.requester.displayName}</a>
											</div>
											<div className="avatar-card-label text-overflow">{"@" + r.requester.username}</div>
										</span>
									</div>
								</div>
							</div>
							<div className="avatar-card-btns">
								<button onClick={() => one(r.requester.userId, false)} className="btn-control-md">{t("Action.Decline")}</button>
								<button onClick={() => one(r.requester.userId, true)} className="btn-cta-md">{t("Action.Accept")}</button>
							</div>
						</li>
					))}
				</ul>
				{(list.rows || []).length > 0 && <Pager {...list.pager} />}
			</div>
		</>
	);
}

export default function Members({ ctx, flash, onCount }) {
	const [requests, setRequests] = useState(false);
	const canRequests = ctx.perms.groupMembershipPermissions.inviteMembers;
	return (
		<div>
			{canRequests && (
				<div className="rbx-tabs-horizontal">
					<ul id="horizontal-tabs" className="nav nav-tabs" role="tablist">
						<li className={"rbx-tab" + (!requests ? " active" : "")} onClick={() => setRequests(false)}><a className="rbx-tab-heading"><span className="text-lead">{t("Heading.Members")}</span></a></li>
						<li className={"rbx-tab" + (requests ? " active" : "")} onClick={() => setRequests(true)}>
							<a className="rbx-tab-heading"><span className="text-lead">{t("Heading.Requests")}</span>{ctx.pendingCount > 0 && <span className="notification-blue notification menu-pill"> {abbreviate(ctx.pendingCount)}</span>}</a>
						</li>
					</ul>
				</div>
			)}
			<div className="section">
				{requests && canRequests ? <Requests ctx={ctx} flash={flash} onCount={onCount} /> : <MembersList ctx={ctx} flash={flash} />}
			</div>
		</div>
	);
}
