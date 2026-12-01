import React, { useState } from "react";

import { tl } from "../../constants";
function hasMenu(tab) {
	return (tab.subCategoryMenu && tab.subCategoryMenu.length > 0) || (tab.categoryRows && tab.categoryRows.length > 0);
}

export default function EditorTabs({ tabs, selectedTab, selectedMenu, onSelect }) {
	const [open, setOpen] = useState(null);

	function onTabClick(tab) {
		if (!hasMenu(tab)) { setOpen(null); onSelect(tab, null); return; }
		setOpen(open === tab ? null : tab);
	}

	function onMenuClick(tab, menu) {
		setOpen(null);
		onSelect(tab, menu);
	}

	function menuItem(tab, menu) {
		return (
			<li
				key={menu.name + ":" + (menu.assetType || "")}
				className={"text" + (selectedMenu === menu ? " active" : "")}
				onClick={() => onMenuClick(tab, menu)}
			>
				{tl(menu.label)}
			</li>
		);
	}

	return (
		<div className="tab-wrapper" onMouseLeave={() => setOpen(null)}>
			<div className="rbx-tabs-horizontal">
				<ul id="horizontal-tabs" className="nav nav-tabs" role="tablist">
					{tabs.map(tab => (
						<li
							key={tab.name}
							className={"rbx-tab" + ((tab === selectedTab && !open) || tab === open ? " active" : "")}
						>
							<a
								className="rbx-tab-heading"
								id={tab.label.toLowerCase() + "-dropdown"}
								onMouseOver={() => hasMenu(tab) && setOpen(tab)}
								onClick={() => onTabClick(tab)}
							>
								<span className="text-lead">
									{tl(tab.label)}
									{hasMenu(tab) && <span className="icon-down" />}
								</span>
							</a>
						</li>
					))}
				</ul>
			</div>

			{open && hasMenu(open) && (
				<div className="tab-horizontal-submenu section-content">
					{open.menuType === "Nested"
						? open.categoryRows.map(row => (
							<div key={row.name + row.title} className="submenu-row">
								<div className="text-overflow text-label">{tl(row.title)}</div>
								<ul>{row.subCategoryMenu.map(menu => menuItem(open, menu))}</ul>
							</div>
						))
						: <div><ul>{open.subCategoryMenu.map(menu => menuItem(open, menu))}</ul></div>}
				</div>
			)}
		</div>
	);
}
