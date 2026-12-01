import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useAuthStore, apiCall } from "../../../stores/AuthStore";
import { useConfigStore } from "../../../stores/ConfigStore";
import Ad from "../../../components/common/ad";
import AvatarBack from "./components/avatarBack";
import EditorTabs from "./components/editorTabs";
import ItemsList from "./components/itemsList";
import BodyColors from "./components/bodyColors";
import Scaling from "./components/scaling";
import OutfitNameModal from "./components/outfitNameModal";
import EmotesModal from "./components/emotesModal";
import Modal from "../../../components/common/modal";
import { t, tl, tabs, assetTypeIds, singleSlotTypes, accessoryTypes, maxAccessories } from "./constants";
import "../../../styles/pages/avatar/index.css";

import { T } from "../../../i18n";
const PAGE = 50;

export default function Avatar() {
	const { user } = useAuthStore();
	const { apiUrl } = useConfigStore();

	const [avatar, setAvatar] = useState(null);
	const [rules, setRules] = useState(null);
	const [pageError, setPageError] = useState(false);
	const [version, setVersion] = useState(0);
	const [busy, setBusy] = useState(false);
	const [alert, setAlert] = useState(null);
	const [redrawLocked, setRedrawLocked] = useState(false);

	const [selectedTab, setSelectedTab] = useState(tabs[0]);
	const [selectedMenu, setSelectedMenu] = useState(tabs[0].subCategoryMenu[0]);

	const [items, setItems] = useState([]);
	const [listLoading, setListLoading] = useState(false);
	const [listError, setListError] = useState("");
	const cursor = useRef(null);
	const listKey = useRef(0);

	const [outfitModal, setOutfitModal] = useState(null);
	const [emotesModal, setEmotesModal] = useState(null); // { assetId } preselected emote
	const [deleteOutfit, setDeleteOutfit] = useState(null);
	const [outfitMenuId, setOutfitMenuId] = useState(null);

	const api = useCallback((service, path, method, body) => apiCall(apiUrl(service, path), {
		method: method || "GET",
		body: body === undefined ? undefined : JSON.stringify(body)
	}), [apiUrl]);

	const flash = useCallback((type, text) => {
		setAlert({ type, text });
		if (type !== "loading") setTimeout(() => setAlert(a => (a && a.text === text ? null : a)), 3000);
	}, []);

	const reloadAvatar = useCallback(async () => {
		const a = await api("avatar", "/v1/avatar");
		setAvatar(a);
		return a;
	}, [api]);

	useEffect(() => {
		if (!user) return;
		Promise.all([reloadAvatar(), api("avatar", "/v1/avatar-rules").then(setRules)])
			.catch(() => setPageError(true));
	}, [user && user.id]);

	const worn = useMemo(() => new Set(((avatar && avatar.assets) || []).map(a => a.id)), [avatar]);
	const scaleEnabled = !!avatar && avatar.playerAvatarType === "R15";

	// --- item lists

	const loadPage = useCallback(async (first) => {
		if (!user || !selectedTab) return;
		const key = first ? ++listKey.current : listKey.current;
		if (!first && !cursor.current) return;
		setListLoading(true);
		setListError("");
		if (first) { setItems([]); cursor.current = null; }
		try {
			let rows = [];
			let next = null;
			const menu = selectedMenu;
			const outfits = selectedTab.tabType === "Outfits" || (selectedTab.name === "Recent" && menu && menu.name === "Outfits");
			if (selectedTab.tabType === "Outfits" && menu && menu.name === "PresetCostumes") {
				const r = await api("catalog", "/v1/users/" + user.id + "/bundles?limit=100");
				rows = (r.data || []).map(b => ({ id: b.id, name: b.name, type: "Bundle", bundleType: b.bundleType }));
			} else if (outfits) {
				const r = await api("avatar", "/v1/users/" + user.id + "/outfits?page=1&itemsPerPage=100&isEditable=true");
				rows = (r.data || []).map(o => ({ id: o.id, name: o.name, type: "Outfit", isEditable: o.isEditable }));
			} else if (selectedTab.name === "Recent") {
				const r = await api("avatar", "/v1/recent-items/" + (menu ? menu.name : "All") + "/list");
				rows = (r.data || []).map(x => ({ id: x.id, name: x.name, type: "Asset", assetTypeId: x.assetType && x.assetType.id }));
			} else if (menu && menu.assetType) {
				const typeId = assetTypeIds[menu.assetType];
				const q = "?limit=" + PAGE + "&sortOrder=Desc" + (cursor.current && !first ? "&cursor=" + encodeURIComponent(cursor.current) : "");
				const r = await api("inventory", "/v2/users/" + user.id + "/inventory/" + typeId + q);
				rows = (r.data || []).map(x => ({ id: x.assetId, name: x.name, type: "Asset", assetTypeId: typeId }));
				next = r.nextPageCursor || null;
			}
			if (key !== listKey.current) return; // menu changed mid load
			cursor.current = next;
			setItems(prev => (first ? rows : prev.concat(rows)));
		} catch (e) {
			if (key !== listKey.current) return;
			setListError(selectedTab.tabType === "Outfits" ? t("Message.ErrorLoadOutfits")
				: selectedTab.name === "Recent" ? t("Message.FailedLoadRecent") : t("Message.FailedLoadAssets"));
		} finally {
			if (key === listKey.current) setListLoading(false);
		}
	}, [api, user && user.id, selectedTab, selectedMenu]);

	useEffect(() => { loadPage(true); }, [loadPage]);

	const nextPage = useCallback(() => { if (!listLoading && cursor.current) loadPage(false); }, [loadPage, listLoading]);

	function onSelect(tab, menu) {
		setOutfitMenuId(null);
		setSelectedTab(tab);
		setSelectedMenu(menu);
	}

	// --- wearing

	function bumpThumb() { setVersion(Date.now()); }

	async function setWearing(ids) {
		setBusy(true);
		try {
			const r = await api("avatar", "/v1/avatar/set-wearing-assets", "POST", { assetIds: ids });
			if (r && r.success === false) flash("warning", t("Message.ErrorUpdateWorn"));
			await reloadAvatar();
			bumpThumb();
		} catch (e) {
			flash("warning", t("Message.ErrorUpdateWorn"));
		} finally { setBusy(false); }
	}

	async function onItemClick(item) {
		if (busy) return;
		if (item.type === "Outfit") { await wearOutfit(item); return; }
		if (item.type === "Bundle") { await wearBundle(item); return; }
		if (item.assetTypeId === 61) { setEmotesModal({ assetId: item.id }); return; }
		const current = (avatar && avatar.assets) || [];
		const typeId = item.assetTypeId || (current.find(a => a.id === item.id) || { assetType: {} }).assetType.id;
		if (worn.has(item.id)) {
			await setWearing(current.filter(a => a.id !== item.id).map(a => a.id));
			return;
		}
		if (typeId === 32) { await wearPackage(item); return; }
		let keep = current;
		if (singleSlotTypes.has(typeId)) keep = keep.filter(a => a.assetType.id !== typeId); // swap the slot
		if (accessoryTypes.has(typeId)) {
			const accs = keep.filter(a => accessoryTypes.has(a.assetType.id));
			if (accs.length >= maxAccessories) keep = keep.filter(a => a.id !== accs[0].id); // oldest accessory drops
		}
		await setWearing(keep.map(a => a.id).concat([item.id]));
	}

	async function wearBundle(item) {
		try {
			const d = await api("catalog", "/v1/bundles/" + item.id + "/details");
			const parts = (d.items || []).filter(i => i.type === "Asset" && i.owned);
			if (!parts.length) { flash("warning", t("Message.ErrorWearOutfit")); return; }
			const types = new Set(parts.map(i => i.assetType));
			if (d.bundleType !== "AnimationPack") [17, 18, 27, 28, 29, 30, 31].forEach(x => types.add(x)); // body bundles swap the whole body
			const keep = ((avatar && avatar.assets) || []).filter(a => !(singleSlotTypes.has(a.assetType.id) && types.has(a.assetType.id))).map(a => a.id);
			await setWearing(keep.concat(parts.filter(i => i.assetType !== 61).map(i => i.id)));
			flash("success", t("Message.SuccessWoreCostume"));
		} catch (e) { flash("warning", t("Message.ErrorWearOutfit")); }
	}

	async function wearPackage(item) {
		try {
			const r = await api("inventory", "/v1/packages/" + item.id + "/assets");
			const ids = (r && r.assetIds) || [];
			if (!ids.length) { flash("warning", T("Rophix.Avatar:Label.FailedToWearPackage")); return; }
			const bodyTypes = new Set([17, 18, 27, 28, 29, 30, 31]);
			const keep = ((avatar && avatar.assets) || []).filter(a => !bodyTypes.has(a.assetType.id)).map(a => a.id);
			await setWearing(keep.concat(ids));
		} catch (e) { flash("warning", T("Rophix.Avatar:Label.FailedToWearPackage")); }
	}

	const hatSlots = useMemo(() => {
		const accs = ((avatar && avatar.assets) || []).filter(a => accessoryTypes.has(a.assetType.id));
		const slots = accs.map(a => ({ id: a.id, empty: false }));
		while (slots.length < 3) slots.push({ empty: true });
		return slots;
	}, [avatar]);

	async function onHatSlotClick(slot) {
		await setWearing(((avatar && avatar.assets) || []).filter(a => a.id !== slot.id).map(a => a.id));
	}

	// --- body

	async function onTypeChange(type) {
		if (!avatar || avatar.playerAvatarType === type) return;
		const prev = avatar.playerAvatarType;
		setAvatar({ ...avatar, playerAvatarType: type });
		setBusy(true);
		try {
			await api("avatar", "/v1/avatar/set-player-avatar-type", "POST", { playerAvatarType: type });
			bumpThumb();
		} catch (e) {
			setAvatar(a => ({ ...a, playerAvatarType: prev }));
			flash("warning", t("Message.FailedUpdateType"));
		} finally { setBusy(false); }
	}

	async function onColorsChange(next) {
		const prev = avatar.bodyColors;
		setAvatar({ ...avatar, bodyColors: next });
		try {
			await api("avatar", "/v1/avatar/set-body-colors", "POST", next);
			bumpThumb();
		} catch (e) {
			setAvatar(a => ({ ...a, bodyColors: prev }));
			flash("warning", t("Message.FailedUpdateBodyColor"));
		}
	}

	async function onScalesCommit(next) {
		const prev = avatar.scales;
		setAvatar({ ...avatar, scales: next });
		try {
			await api("avatar", "/v1/avatar/set-scales", "POST", next);
			bumpThumb();
		} catch (e) {
			setAvatar(a => ({ ...a, scales: prev }));
			flash("warning", t("Message.FailedUpdateScales"));
		}
	}

	async function redraw() {
		if (redrawLocked) return;
		try {
			await api("avatar", "/v1/avatar/redraw-thumbnail", "POST");
			bumpThumb();
		} catch (e) {
			const code = e && e.body && e.body.errors && e.body.errors[0] && e.body.errors[0].code;
			if (code === 1 || (e && e.status === 429)) {
				flash("warning", t("Message.RedrawFloodchecked"));
				setRedrawLocked(true);
				setTimeout(() => setRedrawLocked(false), 30000);
			} else {
				flash("warning", t("Message.RedrawThumbnailFailed"));
			}
		}
	}

	// --- outfits

	function outfitBody(name) {
		return {
			name,
			bodyColors: avatar.bodyColors,
			assetIds: avatar.assets.map(a => a.id),
			scale: avatar.scales,
			playerAvatarType: avatar.playerAvatarType
		};
	}

	async function wearOutfit(item) {
		setBusy(true);
		try {
			await api("avatar", "/v1/outfits/" + item.id + "/wear", "POST");
			await reloadAvatar();
			bumpThumb();
			flash("success", t("Message.SuccessWoreOutfit"));
		} catch (e) {
			flash("warning", t("Message.ErrorWearOutfit"));
		} finally { setBusy(false); }
	}

	async function createOutfit(name) {
		try {
			await api("avatar", "/v1/outfits/create", "POST", outfitBody(name));
			setOutfitModal(null);
			flash("success", t("Message.SuccessCreateOutfit"));
			loadPage(true);
			return null;
		} catch (e) {
			return e && e.message && /limit/i.test(e.message) ? t("Message.ReachedMaxOutfits") : t("Message.ErrorCreateOutfit");
		}
	}

	async function renameOutfit(item, name) {
		try {
			await api("avatar", "/v1/outfits/" + item.id, "PATCH", { name });
			setOutfitModal(null);
			flash("success", t("Message.SuccessRenameOutfit"));
			loadPage(true);
			return null;
		} catch (e) { return t("Message.ErrorRenameOutfit"); }
	}

	async function updateOutfit(item) {
		setOutfitMenuId(null);
		try {
			await api("avatar", "/v1/outfits/" + item.id, "PATCH", outfitBody(item.name));
			flash("success", t("Message.SuccessUpdatedOutfit"));
		} catch (e) { flash("warning", t("Message.ErrorUpdateOutfit")); }
	}

	async function confirmDelete() {
		const item = deleteOutfit;
		setDeleteOutfit(null);
		try {
			await api("avatar", "/v1/outfits/" + item.id + "/delete", "POST");
			flash("success", t("Message.SuccessDeleteOutfit"));
			loadPage(true);
		} catch (e) { flash("warning", t("Message.FailedDeleteOutfit")); }
	}

	const outfitMenu = [
		{ name: "rename", label: t("Action.Rename"), run: item => { setOutfitMenuId(null); setOutfitModal({ mode: "rename", item }); } },
		{ name: "update", label: t("Action.Update"), run: updateOutfit },
		{ name: "delete", label: t("Action.Delete"), run: item => { setOutfitMenuId(null); setDeleteOutfit(item); } }
	];

	// --- render

	const isAssets = selectedTab.tabType === "Assets";
	const showColors = selectedTab.name === "Body" && selectedMenu && selectedMenu.name === "BodyColors";
	const showScale = selectedTab.name === "Body" && selectedMenu && selectedMenu.name === "Scale";
	const showOutfits = selectedTab.tabType === "Outfits";
	const showList = !showColors && !showScale;
	const menuLabel = tl(selectedMenu ? (selectedMenu.fullLabel || selectedMenu.label) : selectedTab.label);
	const emptyMessage = listError || (showOutfits || (selectedMenu && selectedMenu.name === "Outfits") ? t("Message.EmptyListOfOutfits")
		: selectedTab.name === "Recent" ? t("Message.EmptyRecentItems")
			: t("Message.EmptyListForItem", { itemType: menuLabel }));
	const loaded = !!avatar && !!rules;

	return (
		<div className="content avatar-page">
			<div id="Leaderboard-Abp" className="abp leaderboard-abp">
				<Ad
					slot={1}
					title="Roblox_MyCharacter_Top_728x90"
					name="Roblox_MyCharacter_Top_728x90"
					adSlot="Roblox_MyCharacter_Top_728x90"
				/>
			</div>

			<div id="avatar-container" className="row page-content">
				{pageError ? (
					<div className="section-content-off">{t("Message.PageUnavailable")}</div>
				) : (
					<div>
						<div className="alert-system-feedback">
							<div className={"alert alert-warning" + (alert && alert.type === "warning" ? " on" : "")}>
								<span className="alert-context">{alert && alert.type === "warning" ? alert.text : t("Message.Warning")}</span>
								<span id="close" className="icon-close-white" onClick={() => setAlert(null)} />
							</div>
						</div>
						<div className="alert-system-feedback">
							<div className={"alert alert-loading" + (busy ? " on" : "")}>{t("Message.Loading")}</div>
						</div>
						<div className="alert-system-feedback">
							<div className={"alert alert-success" + (alert && alert.type === "success" ? " on" : "")}>
								{alert && alert.type === "success" ? alert.text : t("Message.Success")}
							</div>
						</div>

						<div className="avatar-editor-header">
							<h1>{t("Heading.AvatarPageTitle")}</h1>
							<div className="catalog-header">
								<div>{t("Label.ExploreAvatarShop")}</div>
								<a href="/catalog" className="btn-primary-md">{t("Action.GetMore")}</a>
							</div>
						</div>

						{/* flex row, items panel shrinks instead of wrapping under the avatar */}
						<div className="avatar-editor-body">
						<div className="left-wrapper-placeholder">
							<div className="left-wrapper">
								<div className="section-content remove-panel">
									<AvatarBack
										userId={user && user.id}
										version={version}
										avatarType={avatar && avatar.playerAvatarType}
										onTypeChange={onTypeChange}
										typeBusy={busy}
										hatSlots={hatSlots}
										showHatSlots={!!selectedMenu && selectedMenu.name === "Hats"}
										onHatSlotClick={onHatSlotClick}
										loaded={loaded}
									/>
								</div>
								<div className="redraw-avatar">
									<span>{redrawLocked ? t("Label.RedrawUnavailable") : t("Label.AskIfLoadingCorrectly")}</span>
									{" "}
									<a className={"text-link" + (redrawLocked ? " disabled" : "")} onClick={redraw}>{t("Action.Redraw")}</a>
								</div>
							</div>
						</div>

						{!loaded && (
							<div className="col-xs-8 right-panel">
								<div className="loading-animated"><span className="spinner spinner-default" /></div>
							</div>
						)}

						<div className={"col-xs-8 right-panel" + (loaded ? "" : " invisible")}>
							<div className="right-wrapper-placeholder">
								<div className="right-wrapper">
									<EditorTabs tabs={tabs} selectedTab={selectedTab} selectedMenu={selectedMenu} onSelect={onSelect} />
								</div>
							</div>

							<div className="tab-content rbx-tab-content">
								<div id="tab-content-top" />
								<ul className="breadcrumb-container">
									<li>{tl(selectedTab.label)}</li>
									{selectedMenu && <li><span className="icon-right-16x16" /></li>}
									{selectedMenu && <li><span>{tl(selectedMenu.label)}</span></li>}
								</ul>

								<div className="tab-content">
									{showList && (
										<div className="tab-pane active" id={isAssets ? "clothing" : showOutfits ? "costumes" : "recent"}>
											{selectedMenu && selectedMenu.name === "Emote" && (
												<div>
													<button type="button" className="equip-emotes-button btn-secondary-xs btn-float-right" onClick={() => setEmotesModal({ assetId: null })}>
														{t("Heading.EquipEmotes")}
													</button>
												</div>
											)}
											{showOutfits && !(selectedMenu && selectedMenu.name === "PresetCostumes") && (
												<div>
													<button type="button" className="btn-secondary-xs btn-float-right" onClick={() => setOutfitModal({ mode: "create" })}>
														{t("Heading.CreateNewOutfit")}
													</button>
												</div>
											)}
											<ItemsList
												items={items}
												loading={listLoading}
												emptyMessage={emptyMessage}
												worn={worn}
												busy={busy}
												onItemClick={onItemClick}
												outfitMenu={outfitMenu}
												openMenuId={outfitMenuId}
												onOutfitMenuToggle={item => setOutfitMenuId(outfitMenuId === item.id ? null : item.id)}
												onNextPage={isAssets ? nextPage : null}
											/>
										</div>
									)}

									{showColors && avatar && rules && (
										<div className="tab-pane active" id="bodyColors">
											<BodyColors palette={rules.basicBodyColorsPalette || []} advancedPalette={rules.bodyColorsPalette || []} colors={avatar.bodyColors} onChange={onColorsChange} />
										</div>
									)}

									{showScale && avatar && (
										<div className="tab-pane scaling-tab active" id="scale">
											<div className="section-content">
												<Scaling rules={rules && rules.scales} scales={avatar.scales} enabled={scaleEnabled} loaded={loaded} onCommit={onScalesCommit} />
											</div>
										</div>
									)}
								</div>
							</div>
						</div>
					</div>
					</div>
				)}
			</div>

			{emotesModal && <EmotesModal api={api} userId={user.id} initialAssetId={emotesModal.assetId} flash={flash} onClose={() => setEmotesModal(null)} />}
			{outfitModal && outfitModal.mode === "create" && (
				<OutfitNameModal
					title={t("Heading.CreateNewOutfit")}
					description={t("Description.CreateNewOutfit")}
					button={t("Action.Create")}
					onSubmit={createOutfit}
					onClose={() => setOutfitModal(null)}
				/>
			)}
			{outfitModal && outfitModal.mode === "rename" && (
				<OutfitNameModal
					title={t("Heading.RenameOutfit")}
					description={t("Description.RenameOutfit")}
					button={t("Action.Rename")}
					initial={outfitModal.item.name}
					onSubmit={name => renameOutfit(outfitModal.item, name)}
					onClose={() => setOutfitModal(null)}
				/>
			)}
			{deleteOutfit && (
				<Modal
					title={t("Heading.DeleteOutfit")}
					onClose={() => setDeleteOutfit(null)}
					footer={(
						<div>
							<button type="button" className="btn-alert-md" onClick={confirmDelete}>{t("Action.Delete")}</button>
							<button type="button" className="btn-control-md" onClick={() => setDeleteOutfit(null)}>{t("Action.Cancel")}</button>
						</div>
					)}
				>
					<p>{deleteOutfit.name}</p>
				</Modal>
			)}
		</div>
	);
}
