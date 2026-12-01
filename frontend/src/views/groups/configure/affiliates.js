import React, { useState } from "react";
import Thumb from "../../../components/common/thumb";
import { GroupModal } from "../tabs";
import { t, groupUrl, profileUrl, useApi, errText } from "../shared";
import { MoreMenu, Pager, SearchDropdown, useCursorList } from "./common";

const rowsPage = (api, path) => cursor => api("groups", path + (path.includes("?") ? "&" : "?") + "startRowIndex=" + (Number(cursor) || 0) + "&maxRows=12")
	.then(r => ({ data: r.relatedGroups || [], nextPageCursor: r.nextRowIndex < r.totalGroupCount ? String(r.nextRowIndex) : null }));

function GroupCard({ g, children, buttons }) {
	return (
		<li className="list-item avatar-card">
			<div className="avatar-card-container">
				<div className="avatar-card-content">
					<div className="avatar-card-fullbody">
						<a href={groupUrl(g)} className="avatar-card-link"><span className="thumbnail-2d-container"><Thumb kind="group" id={g.id} size="150x150" alt={g.name} /></span></a>
					</div>
					<div className={"avatar-card-caption" + (children ? " avatar-card-caption-with-menu" : "")}>
						<span>
							<a href={groupUrl(g)} className="avatar-name game-name-title" title={g.name}>{g.name}</a>
							<div className="avatar-status-container"><div className="avatar-card-label text-overflow">{t("Label.Members", { memberCount: g.memberCount })}</div></div>
						</span>
					</div>
					{children}
				</div>
			</div>
			{buttons}
		</li>
	);
}

// sendAffiliateRequestModal
function RequestModal({ enemy, onClose, onSend }) {
	const api = useApi();
	const [group, setGroup] = useState(null);
	const [loading, setLoading] = useState(false);
	async function select(g) {
		setLoading(true);
		try { setGroup(await api("groups", "/v1/groups/" + g.id)); } catch (e) { setGroup(null); }
		finally { setLoading(false); }
	}
	const label = t(enemy ? "Label.DeclareEnemy" : "Label.SendAllyRequest");
	return (
		<GroupModal title={label} onClose={onClose} buttons={(
			<>
				<button type="button" className="modal-button btn-primary-md" disabled={loading || !group} onClick={() => onSend(group)}>{label}</button>
				<button type="button" className="modal-button btn-secondary-md" onClick={onClose}>{t("Action.Cancel")}</button>
			</>
		)}>
			<div id="send-affiliate-request">
				<p className="body-text text-description">{t("Description.EnterGroupName")}</p>
				<SearchDropdown targetType="Group" onSelect={select} />
				<div className="group-container avatar-card-container">
					{loading && <span className="spinner spinner-sm" />}
					{group && !loading && (
						<div className="avatar-card-content">
							<div className="avatar-card-fullbody">
								<a href={groupUrl(group)} target="_blank" rel="noreferrer" className="avatar-card-link"><span className="avatar-card-image thumbnail-2d-container"><Thumb kind="group" id={group.id} size="150x150" alt="" /></span></a>
							</div>
							<div className="avatar-card-caption">
								<span>
									<a className="avatar-name game-name-title" href={groupUrl(group)} target="_blank" rel="noreferrer">{group.name}</a>
									<div className="avatar-card-label">
										<span>{t("Label.ByOwner")}</span>{" "}
										{group.owner ? <a href={profileUrl(group.owner.userId)} className="text-link" target="_blank" rel="noreferrer">{group.owner.displayName}</a> : <span>{t("Label.NoOne")}</span>}
									</div>
									<div className="avatar-card-label">{t("Label.Members", { memberCount: group.memberCount })}</div>
								</span>
							</div>
						</div>
					)}
				</div>
			</div>
		</GroupModal>
	);
}

function AffiliateList({ ctx, flash, enemy }) {
	const api = useApi();
	const type = enemy ? "Enemies" : "Allies";
	const list = useCursorList(rowsPage(api, "/v1/groups/" + ctx.group.id + "/relationships/" + type), [ctx.group.id, type]);
	const [modal, setModal] = useState(false);
	const [confirm, setConfirm] = useState(null);

	async function send(g) {
		setModal(false);
		try {
			await api("groups", "/v1/groups/" + ctx.group.id + "/relationships/" + type + "/" + g.id, "POST", {});
			if (enemy) list.reload();
			flash(t("Label.Success"));
		} catch (e) { flash(errText(e), "warning"); }
	}

	async function remove(g) {
		setConfirm(null);
		try {
			await api("groups", "/v1/groups/" + ctx.group.id + "/relationships/" + type + "/" + g.id, "DELETE");
			list.setRows(rows => rows.filter(x => x.id !== g.id));
		} catch (e) { flash(t("Message.UnableToRemoveAffiliate"), "warning"); }
	}

	const rows = list.rows || [];
	return (
		<>
			<div className="container-header">
				<h2 className="group-title-with-input">{t(enemy ? "Heading.Enemies" : "Heading.Allies")}</h2>
				<div className="input-group">
					<button onClick={() => setModal(true)} type="button" className="btn-primary-sm">{t(enemy ? "Label.DeclareEnemy" : "Label.SendAllyRequest")}</button>
				</div>
			</div>
			<div className="group-affiliates">
				{list.busy && <div className="spinner spinner-default" />}
				{!list.busy && rows.length === 0 && <div className="section-content-off">{list.error ? t("Message.GetGroupRelationshipsError") : t(enemy ? "Label.NoEnemies" : "Label.NoAllies")}</div>}
				<ul className="hlist avatar-cards">
					{rows.map(g => (
						<GroupCard key={g.id} g={g}>
							<MoreMenu>
								<li id="remove-affiliate"><button onClick={() => setConfirm(g)}>{t(enemy ? "Label.DeleteEnemy" : "Label.DeleteAlly")}</button></li>
							</MoreMenu>
						</GroupCard>
					))}
				</ul>
				{rows.length > 0 && <Pager {...list.pager} />}
			</div>
			{modal && <RequestModal enemy={enemy} onClose={() => setModal(false)} onSend={send} />}
			{confirm && (
				<GroupModal title={t(enemy ? "Heading.RemoveEnemy" : "Heading.RemoveAlly")} onClose={() => setConfirm(null)} buttons={(
					<>
						<button className="modal-button btn-primary-md" onClick={() => remove(confirm)}>{t("Action.Yes")}</button>
						<button className="modal-button btn-control-md" onClick={() => setConfirm(null)}>{t("Action.No")}</button>
					</>
				)}>
					<p className="body-text text-description">{t(enemy ? "Description.RemoveEnemy" : "Description.RemoveAlly")}</p>
				</GroupModal>
			)}
		</>
	);
}

function AllyRequests({ ctx, flash }) {
	const api = useApi();
	const list = useCursorList(rowsPage(api, "/v1/groups/" + ctx.group.id + "/relationships/Allies/requests"), [ctx.group.id]);
	async function one(g, accept) {
		try {
			await api("groups", "/v1/groups/" + ctx.group.id + "/relationships/Allies/requests/" + g.id, accept ? "POST" : "DELETE", accept ? {} : undefined);
			list.setRows(rows => rows.filter(x => x.id !== g.id));
		} catch (e) { flash(errText(e), "warning"); }
	}
	async function all(accept) {
		for (const g of list.rows || []) await one(g, accept);
	}
	const rows = list.rows || [];
	return (
		<>
			<div className="container-header">
				<h2 className="group-title-with-input">{t("Heading.Requests")}</h2>
				<div className="input-group requests-button-container">
					<button onClick={() => all(false)} type="button" className="decline-requests-button btn-control-sm">{t("Action.DeclineAll")}</button>
					<button onClick={() => all(true)} type="button" className="accept-requests-button btn-cta-sm">{t("Action.AcceptAll")}</button>
				</div>
			</div>
			<div className="group-affiliates">
				{list.busy && <div className="spinner spinner-default" />}
				{!list.busy && rows.length === 0 && <div className="section-content-off">{t(list.error ? "Message.UnableToLoadAllyRequests" : "Message.NoAllyRequests")}</div>}
				<ul className="hlist avatar-cards">
					{rows.map(g => (
						<GroupCard key={g.id} g={g} buttons={(
							<div className="avatar-card-btns">
								<a onClick={() => one(g, false)} className="btn-control-sm decline-request-button">{t("Action.Decline")}</a>
								<a onClick={() => one(g, true)} className="btn-cta-sm accept-request-button">{t("Action.Accept")}</a>
							</div>
						)} />
					))}
				</ul>
				{rows.length > 0 && <Pager {...list.pager} />}
			</div>
		</>
	);
}

export function Allies({ ctx, flash }) {
	const [requests, setRequests] = useState(false);
	return (
		<div className="rbx-tabs-horizontal">
			<ul id="horizontal-tabs" className="nav nav-tabs" role="tablist">
				<li className={"rbx-tab" + (!requests ? " active" : "")} onClick={() => setRequests(false)}><a className="rbx-tab-heading"><span className="text-lead">{t("Heading.Allies")}</span></a></li>
				<li className={"rbx-tab" + (requests ? " active" : "")} onClick={() => setRequests(true)}><a className="rbx-tab-heading"><span className="text-lead">{t("Heading.Requests")}</span></a></li>
			</ul>
			<div className="section">{requests ? <AllyRequests ctx={ctx} flash={flash} /> : <AffiliateList ctx={ctx} flash={flash} />}</div>
		</div>
	);
}

export function Enemies({ ctx, flash }) {
	if (!ctx.settings.areEnemiesAllowed) {
		return (
			<div>
				<div className="container-header"><h2 className="group-title-with-input">{t("Heading.Enemies")}</h2></div>
				<div className="group-affiliates"><div className="section-content-off">{t("Label.EnemyDeclarationsNotEnabled")}</div></div>
			</div>
		);
	}
	return <div className="section"><AffiliateList ctx={ctx} flash={flash} enemy /></div>;
}
