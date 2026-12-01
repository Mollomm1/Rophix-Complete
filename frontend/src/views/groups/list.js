import React, { useEffect, useRef, useState } from "react";
import Thumb from "../../components/common/thumb";
import { t, groupUrl } from "./shared";

function Item({ group }) {
	return (
		<a target="_self" className="group-name-link" href={groupUrl(group)} title={group.name}>
			<div className="menu-option-content group-card">
				<span className="group-card-thumbnail"><span className="thumbnail-2d-container"><Thumb kind="group" id={group.id} size="150x150" alt={group.name} /></span></span>
				<span className="font-caption-header group-card-name text-overflow">{group.name}</span>
			</div>
		</a>
	);
}

export default function GroupsList({ groups, currentId, maxGroups, loading, failed }) {
	const [open, setOpen] = useState(false);
	const ref = useRef(null);
	useEffect(() => {
		if (!open) return;
		const close = e => { if (ref.current && !ref.current.contains(e.target)) setOpen(false); };
		document.addEventListener("mousedown", close);
		return () => document.removeEventListener("mousedown", close);
	}, [open]);

	const list = groups || [];
	const primary = list.find(g => g.isPrimaryGroup);
	const rest = list.filter(g => g !== primary);
	const owned = rest.filter(g => g.isOwner);
	const other = rest.filter(g => !g.isOwner);
	const canCreate = list.length < maxGroups;
	const current = list.find(g => g.group.id === currentId);
	const li = g => (
		<li key={g.group.id} className={"menu-option list-item" + (g.group.id === currentId ? " active" : "")}>
			<Item group={g.group} />
		</li>
	);
	const create = (
		<>
			<a href={canCreate ? "/groups/create" : undefined} className="btn-secondary-md create-group-button" disabled={!canCreate}>{t("Action.CreateGroup")}</a>
			{!canCreate && <span className="small text create-group-text">{t("Label.MaxGroupsTooltip", { maxGroups })}</span>}
		</>
	);

	return (
		<div className="groups-list">
			<div className="menu-vertical-container">
				{loading && <div className="menu-vertical loading"><span className="spinner spinner-default" /></div>}
				{failed && <ul className="group-cards menu-vertical"><li className="list-item list-item-error text">{t("Message.LoadGroupListError")}</li></ul>}
				{!failed && primary && (
					<ul className="group-cards menu-vertical">
						<li className={"menu-option list-item primary-group" + (primary.group.id === currentId ? " active" : "")}><Item group={primary.group} /></li>
					</ul>
				)}
				{!failed && rest.length > 0 && (
					<ul id="groups-list" className="group-cards menu-vertical rbx-scrollbar">
						{owned.concat(other).map((g, i) => (
							<React.Fragment key={g.group.id}>
								{i > 0 && <div className="rbx-divider" />}
								{li(g)}
							</React.Fragment>
						))}
					</ul>
				)}
				{!loading && create}
			</div>
			<div className="menu-dropdown-container input-group-btn">
				<div ref={ref} className={"input-group-btn" + (open ? " open" : "")}>
					<button type="button" className="input-dropdown-btn group-cards" onClick={() => setOpen(!open)}>
						<span className="rbx-selection-label list-item">{current && <Item group={current.group} />}</span>
						<span className="icon-down-16x16" />
					</button>
					<ul className="dropdown-menu group-cards" role="menu">
						{list.map(g => (
							<li key={g.group.id} className={"list-item" + (g.group.id === currentId ? " active" : "")}><Item group={g.group} /></li>
						))}
					</ul>
				</div>
				{create}
			</div>
		</div>
	);
}
