import React, { useCallback, useEffect, useRef, useState } from "react";
import { Redirect, useParams } from "react-router-dom";
import { useAuthStore } from "../../stores/AuthStore";
import Thumb from "../../components/common/thumb";
import Ad from "../../components/common/ad";
import SystemFeedback, { useSystemFeedback } from "../../components/common/systemFeedback";
import GroupsList from "./list";
import About from "./about";
import { Store, Affiliates, GroupModal } from "./tabs";
import { t, abbreviate, linkify, fullDate, profileUrl, groupUrl, useApi, errText } from "./shared";
import "../../styles/pages/groups/details.css";
import "../../styles/pages/groups/social.css";

import { T, SITE_NAME } from "../../i18n";
const TABS = ["about", "store", "affiliates"];
const tabFromHash = () => {
	const m = (window.location.hash || "").match(/^#!?\/?(\w+)/);
	return m && TABS.indexOf(m[1]) !== -1 ? m[1] : "about";
};

export default function GroupDetails() {
	const { id } = useParams();
	const groupId = Number(id);
	const { user } = useAuthStore();
	const api = useApi();
	const [alert, flash] = useSystemFeedback();

	const [group, setGroup] = useState(null);
	const [loadError, setLoadError] = useState(false);
	const [membership, setMembership] = useState(null);
	const [roles, setRoles] = useState(null);
	const [metadata, setMetadata] = useState({ groupLimit: 100, groupStatusMaxLength: 255, groupPostMaxLength: 500 });
	const [myGroups, setMyGroups] = useState(null);
	const [listFailed, setListFailed] = useState(false);
	const [funds, setFunds] = useState(null);
	const [tab, setTab] = useState(tabFromHash);
	const [menuOpen, setMenuOpen] = useState(false);
	const [showShoutForm, setShowShoutForm] = useState(false);
	const [shout, setShout] = useState("");
	const [shoutError, setShoutError] = useState("");
	const [shoutSending, setShoutSending] = useState(false);
	const [modal, setModal] = useState(null);
	const [busy, setBusy] = useState(false);
	const menuRef = useRef(null);

	const loadMembership = useCallback(() => api("groups", "/v1/groups/" + groupId + "/membership").then(setMembership), [groupId]);
	const loadMine = useCallback(() => {
		if (!user) return Promise.resolve();
		return api("groups", "/v1/users/" + user.id + "/groups/roles")
			.then(r => setMyGroups((r.data || []).map(g => ({ ...g, isOwner: !!(g.group.owner && g.group.owner.userId === user.id) }))))
			.catch(() => { setListFailed(true); setMyGroups([]); });
	}, [user && user.id]);
	const loadGroup = useCallback(() => api("groups", "/v1/groups/" + groupId).then(g => { setGroup(g); document.title = g.name + " - " + SITE_NAME; }), [groupId]);

	useEffect(() => {
		setGroup(null); setMembership(null); setRoles(null); setFunds(null); setLoadError(false);
		setShowShoutForm(false);
		loadGroup().catch(() => setLoadError(true));
		loadMembership().catch(() => setLoadError(true));
		api("groups", "/v1/groups/" + groupId + "/roles").then(r => setRoles(r.roles || [])).catch(() => setRoles([]));
		api("groups", "/v1/groups/metadata").then(setMetadata).catch(() => {});
		api("economy", "/v1/groups/" + groupId + "/currency").then(r => setFunds(typeof r.robux === "number" ? r.robux : null)).catch(() => setFunds(null));
	}, [groupId, user && user.id]);
	useEffect(() => { loadMine(); }, [loadMine]);

	useEffect(() => {
		const on = () => setTab(tabFromHash());
		window.addEventListener("hashchange", on);
		return () => window.removeEventListener("hashchange", on);
	}, []);

	useEffect(() => {
		if (!menuOpen) return;
		const close = e => { if (menuRef.current && !menuRef.current.contains(e.target)) setMenuOpen(false); };
		document.addEventListener("mousedown", close);
		return () => document.removeEventListener("mousedown", close);
	}, [menuOpen]);

	if (!groupId) return <Redirect to="/search/groups" />;

	const ready = !!membership && (!!group || loadError);
	const me = user ? { id: user.id } : null;
	const role = membership ? membership.userRole.role : null;
	const inGroup = !!user && !!role && role.rank > 0;
	const posts = membership ? membership.permissions.groupPostsPermissions : {};
	const hasOwner = !!(group && group.owner);
	const isOwner = hasOwner && user && group.owner.userId === user.id;
	const canViewStatus = posts.viewStatus;
	const canPostToStatus = inGroup && posts.postToStatus;
	const isLocked = group && group.isLocked;
	const atMax = (metadata.currentGroupCount || (myGroups || []).length) >= metadata.groupLimit;
	const joinStatus = !user || inGroup ? null : membership && membership.isPendingJoin ? "joinPending" : atMax ? "maxGroups" : "allowed";

	function go(next) {
		window.location.hash = "!/" + next;
		setTab(next);
	}

	async function act(fn, ok, failKey) {
		setBusy(true);
		try {
			await fn();
			if (ok) flash(ok);
			return true;
		} catch (e) {
			flash(errText(e, failKey), "warning");
			return false;
		} finally { setBusy(false); }
	}

	const refreshAll = () => Promise.all([loadGroup(), loadMembership(), loadMine(),
		api("groups", "/v1/groups/" + groupId + "/roles").then(r => setRoles(r.roles || []))]).catch(() => {});

	async function joinGroup() {
		const pending = group && !group.publicEntryAllowed;
		if (await act(() => api("groups", "/v1/groups/" + groupId + "/users", "POST", {}),
			t(pending ? "Message.JoinGroupPendingSuccess" : "Message.JoinGroupSuccess"), "Message.JoinGroupError")) refreshAll();
	}

	async function cancelRequest() {
		if (await act(() => api("groups", "/v1/groups/" + groupId + "/join-requests/users/" + user.id, "DELETE"), null, "Message.DefaultError")) loadMembership();
	}

	async function leaveGroup() {
		setModal(null);
		if (await act(() => api("groups", "/v1/groups/" + groupId + "/users/" + user.id, "DELETE"), null, "Message.LeaveGroupError")) refreshAll();
	}

	async function claimOwnership() {
		setMenuOpen(false);
		if (await act(() => api("groups", "/v1/groups/" + groupId + "/claim-ownership", "POST", {}), t("Message.ClaimOwnershipSuccess"), "Message.ClaimOwnershipError")) refreshAll();
	}

	async function makePrimary() {
		setModal(null);
		if (await act(() => api("groups", "/v1/user/groups/primary", "POST", { groupId }), null, "Message.MakePrimaryError")) { loadMembership(); loadMine(); }
	}

	async function removePrimary() {
		setModal(null);
		if (await act(() => api("groups", "/v1/user/groups/primary", "DELETE"), null, "Message.RemovePrimaryError")) { loadMembership(); loadMine(); }
	}

	async function sendShout() {
		if (shoutSending) return;
		setShoutSending(true);
		setShoutError("");
		try {
			const s = await api("groups", "/v1/groups/" + groupId + "/status", "PATCH", { message: shout });
			setGroup(g => ({ ...g, shout: s && s.body ? s : null }));
			setShowShoutForm(false);
		} catch (e) { setShoutError(errText(e, "Message.SendGroupShoutError")); }
		finally { setShoutSending(false); }
	}

	function openShout() {
		if (!canPostToStatus) return;
		setMenuOpen(false);
		setShout(group.shout ? group.shout.body : "");
		setShoutError("");
		setShowShoutForm(true);
	}

	function exile(target, done) {
		setModal({ kind: "exile", target, deletePosts: false, done });
	}

	async function doExile() {
		const m = modal;
		setModal(null);
		const ok = await act(async () => {
			if (m.deletePosts) await api("groups", "/v1/groups/" + groupId + "/wall/users/" + m.target.userId + "/posts", "DELETE");
			await api("groups", "/v1/groups/" + groupId + "/users/" + m.target.userId, "DELETE");
		}, null, "Message.ExileUserError");
		if (ok) { m.done && m.done(); refreshAll(); }
	}

	const ctx = { group, membership, roles, metadata, funds, me };
	const shoutText = group && group.shout ? group.shout.body : "";

	return (
		<>
			<div id="group-container" className="group-page">
				<div className="group-details-container">
					<div className={"group-details-container-desktop-and-tablet"}>
						<SystemFeedback alert={alert} />
						{user && ready && (
							<GroupsList groups={myGroups} currentId={groupId} maxGroups={metadata.groupLimit} loading={myGroups === null} failed={listFailed} />
						)}
						{!ready && <div className="spinner spinner-default" />}
						{ready && (
							<div className={"group-details " + (user ? "group-details-with-list" : "group-details-no-list")}>
								{isLocked && (
									<div className="section-content">
										<p>{t("Label.GroupLocked")}</p>
										{inGroup && <button type="submit" id="leave-locked-group" className="btn-secondary-md group-button" onClick={() => setModal({ kind: "leave" })}>{t("Action.LeaveGroup")}</button>}
									</div>
								)}
								{!isLocked && (
									<div>
										<div className="section-content">
											<div className="hidden" id="page-top" />
											<div className="group-header">
												<div className="group-image">
													<span className="thumbnail-2d-container"><Thumb kind="group" id={groupId} size="150x150" alt={group ? group.name : ""} /></span>
												</div>
												{loadError && <div className="group-caption section-content-off"><span>{t("Message.LoadGroupError")}</span></div>}
												{!loadError && group && (
													<div className="group-caption">
														<div className="group-title">
															<h1 className="group-name text-overflow">{group.name}</h1>
															<div className="group-owner text font-caption-body">
																<span>{t("Label.ByOwner")}</span>{" "}
																{hasOwner
																	? <a href={profileUrl(group.owner.userId)} className="text-link">{group.owner.displayName}</a>
																	: <span className="group-owner-name">{t("Label.NoOne")}</span>}
															</div>
														</div>
														<div className="group-info">
															<ul className="group-stats">
																<li className="group-members">
																	<span className="font-header-2" title={String(group.memberCount)}>{abbreviate(group.memberCount)}</span>
																	<div className="text-label font-caption-header">{t("Heading.Members")}</div>
																</li>
																{inGroup && (
																	<li className="group-rank text-overflow">
																		<span className="text-overflow font-header-2" title={role.name}>{role.name}</span>
																		<div className="text-label font-caption-header">{t("Heading.Rank")}</div>
																	</li>
																)}
															</ul>
															{user && !inGroup && (
																<div className="group-membership">
																	{joinStatus === "allowed" && <button type="submit" id="group-join-button" className="btn-secondary-md group-button" disabled={busy} onClick={joinGroup}>{t("Action.JoinGroup")}</button>}
																	{joinStatus === "maxGroups" && <span className="small text group-membership-text">{t("Description.PremiumMaxGroups")}</span>}
																	{joinStatus === "joinPending" && <button type="button" className="btn-secondary-md group-button" disabled={busy} onClick={cancelRequest}>{t("Action.CancelRequest")}</button>}
																</div>
															)}
														</div>
													</div>
												)}
												{inGroup && (
													<div className="group-menu" ref={menuRef}>
														<a tabIndex="0" className="rbx-menu-item" onClick={() => setMenuOpen(!menuOpen)}><span className="icon-more" /></a>
														{menuOpen && (
															<div className="popover bottom fade in" role="tooltip" style={{ display: "block", top: 24, right: -9, left: "auto" }}>
																<div className="arrow" style={{ left: "auto", right: 16 }} />
																<div className="popover-content">
																	<ul className="dropdown-menu" role="menu">
																		{inGroup && membership.canConfigure && <li id="configure-group"><a href={"/groups/configure?id=" + groupId}>{t("Action.ConfigureGroup")}</a></li>}
																		{inGroup && membership.permissions && membership.permissions.groupEconomyPermissions && membership.permissions.groupEconomyPermissions.advertiseGroup && <li id="advertise-group"><a href={"/user-ads/create?targetId=" + groupId + "&targetType=Group"}>{t("Action.AdvertiseGroup")}</a></li>}
																		{canPostToStatus && <li id="group-shout" onClick={openShout}><a>{t("Action.GroupShout")}</a></li>}
																		{inGroup && !hasOwner && <li id="claim-ownership" onClick={claimOwnership}><a>{t("Action.ClaimOwnership")}</a></li>}
																		{inGroup && membership.isPrimary && <li id="remove-primary" onClick={() => { setMenuOpen(false); setModal({ kind: "removePrimary" }); }}><a>{t("Action.RemovePrimary")}</a></li>}
																		{inGroup && !membership.isPrimary && <li id="make-primary" onClick={() => { setMenuOpen(false); setModal({ kind: "makePrimary" }); }}><a>{t("Action.MakePrimary")}</a></li>}
																		{inGroup && <li id="leave-group" onClick={() => { setMenuOpen(false); setModal({ kind: "leave" }); }}><a>{t("Action.LeaveGroup")}</a></li>}
																	</ul>
																</div>
															</div>
														)}
													</div>
												)}
												{group && (canViewStatus || canPostToStatus) && (
													<div className="group-shout">
														<div className="shout-container">
															{canViewStatus && !showShoutForm && shoutText && (
																<div className="group-shout" onClick={openShout}>
																	<div id="group-shout-text" className={"group-shout-body text" + (canPostToStatus ? " can-edit" : "")}>"{linkify(shoutText)}"</div>
																	<div className="group-shout-name font-caption-body">
																		<a href={profileUrl(group.shout.poster.userId)}>{group.shout.poster.displayName}</a>
																		<span className="text-date-hint shout-date"> {fullDate(group.shout.updated)}</span>
																	</div>
																</div>
															)}
															{canPostToStatus && showShoutForm && (
																<div className="form-horizontal group-form" role="form">
																	<div className={"form-group form-has-feedback" + (shoutError ? " form-has-error" : "")}>
																		<textarea className="form-control input-field" id="group-shout-form" rows="2" autoFocus value={shout}
																			maxLength={metadata.groupStatusMaxLength} placeholder={t("Label.ShoutPlaceholder")} disabled={shoutSending}
																			onChange={e => setShout(e.target.value)}
																			onKeyDown={e => {
																				if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); sendShout(); }
																				if (e.key === "Escape") setShowShoutForm(false);
																			}} />
																		<p className="form-control-label">{shoutError || (shout.length + "/" + metadata.groupStatusMaxLength)}</p>
																	</div>
																	<button className="btn-secondary-md group-form-button" id="send-group-shout-btn" disabled={shoutSending} onClick={sendShout}>{t("Action.GroupShout")}</button>
																</div>
															)}
														</div>
													</div>
												)}
											</div>
										</div>
										<div className="rbx-tabs-horizontal">
											<ul id="horizontal-tabs" className="nav nav-tabs" role="tablist">
												{TABS.map(k => (
													<li key={k} id={k} className={"rbx-tab group-tab" + (tab === k ? " active" : "")} onClick={() => go(k)}>
														<a className="rbx-tab-heading"><span className="text-lead">{t("Heading." + k[0].toUpperCase() + k.slice(1))}</span></a>
													</li>
												))}
											</ul>
										</div>
										{group && tab === "about" && <About ctx={ctx} onFlash={flash} onExile={exile} />}
										{group && tab === "store" && <Store ctx={ctx} />}
										{group && tab === "affiliates" && <Affiliates ctx={ctx} />}
									</div>
								)}
							</div>
						)}
					</div>
				</div>
			</div>
			<div id="Skyscraper-Abp-Right" className="abp abp-container right-abp group-page-abp">
				<Ad slot={2} title="Roblox_Default_Right_160x600" name="Roblox_Default_Right_160x600" adSlot="Roblox_Default_Right_160x600" />
			</div>

			{modal && modal.kind === "leave" && (
				<GroupModal title={t("Heading.LeaveGroup")} onClose={() => setModal(null)} buttons={(
					<>
						<button id="leave-group-button" type="submit" className="modal-button btn-secondary-md" onClick={leaveGroup}>{t("Action.Yes")}</button>
						<button type="button" className="modal-button btn-secondary-md" onClick={() => setModal(null)}>{t("Action.No")}</button>
					</>
				)}>
					<p className="body-text text-description">{t("Description.LeaveGroupWarning")}</p>
					{isOwner && (
						<div className="border-warning group-modal-warning">
							<span className="icon-warning-orange" />
							<span id="leave-group-as-owner-warning" className="small text-warning form-warning-text">{t("Description.LeaveGroupAsOwnerWarning")}</span>
						</div>
					)}
				</GroupModal>
			)}
			{modal && (modal.kind === "makePrimary" || modal.kind === "removePrimary") && (
				<GroupModal title={t(modal.kind === "makePrimary" ? "Heading.MakePrimaryGroup" : "Heading.RemovePrimaryGroup")} onClose={() => setModal(null)} buttons={(
					<>
						<button type="submit" className="modal-button btn-secondary-md" onClick={modal.kind === "makePrimary" ? makePrimary : removePrimary}>{t("Action.Yes")}</button>
						<button type="button" className="modal-button btn-secondary-md" onClick={() => setModal(null)}>{t("Action.No")}</button>
					</>
				)}>
					<p className="body-text text-description">{t(modal.kind === "makePrimary" ? "Description.MakePrimaryGroupWarning" : "Description.RemovePrimaryGroupWarning")}</p>
				</GroupModal>
			)}
			{modal && modal.kind === "exile" && (
				<GroupModal title={t("Heading.ExileUserWarning")} onClose={() => setModal(null)}
					buttons={(
						<>
							<button className="modal-button btn-secondary-md" onClick={doExile}>{t("Action.Exile")}</button>
							<button className="modal-button btn-control-md" onClick={() => setModal(null)}>{t("Action.Cancel")}</button>
						</>
					)}
					footer={posts.deleteFromWall && (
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

export function MyGroups() {
	const { user } = useAuthStore();
	const api = useApi();
	const [to, setTo] = useState(null);
	useEffect(() => {
		if (!user) return;
		api("groups", "/v1/users/" + user.id + "/groups/roles")
			.then(r => {
				const list = r.data || [];
				const g = list.find(x => x.isPrimaryGroup) || list[0];
				setTo(g ? groupUrl(g.group) : "/search/groups");
			})
			.catch(() => setTo("/search/groups"));
	}, [user && user.id]);
	if (!user) return <Redirect to="/login?ReturnUrl=%2Fmy%2Fgroups" />;
	return to ? <Redirect to={to} /> : null;
}
