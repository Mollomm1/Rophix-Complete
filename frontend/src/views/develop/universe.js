import React, { useEffect, useState } from "react";
import { useLocation } from "react-router-dom";
import { apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import SystemFeedback, { useSystemFeedback } from "../../components/common/systemFeedback";
import { BASE } from "./legacy";
import { PlacesTab } from "./places";
import { IconTab, ThumbnailsTab } from "./media";
import { gameUrl, GEAR_CATEGORIES } from "../games/shared";
import { PassesTab, ProductsTab } from "./monetize";
import GameUpdatesTab from "./gameUpdates";
import "@fontsource/source-sans-pro/400.css";
import "@fontsource/source-sans-pro/600.css";
import "../../styles/pages/develop/legacy.css";
import "../../styles/pages/develop/develop.css";

import { T, SITE_NAME } from "../../i18n";
const GENRES = [["All", "All"], ["Adventure", "Adventure"], ["Building", "Building"], ["Comedy", "Comedy"], ["Fighting", "Fighting"], ["FPS", "FPS"], ["Horror", "Horror"], ["Medieval", "Medieval"], ["Military", "Military"], ["Naval", "Naval"], ["RPG", "RPG"], ["SciFi", "Sci-Fi"], ["Sports", "Sports"], ["TownAndCity", "Town and City"], ["Western", "Western"]];
const AVATARS = [["MorphToR6", "R6"], ["MorphToR15", "R15"], ["PlayerChoice", T("Rophix.Develop:Label.PlayerChoice")]];
const MENU = [["basic", T("Rophix.Develop:Label.BasicSettings")], ["icon", T("Rophix.Develop:Label.Icon")], ["thumbnails", T("Rophix.Develop:Label.Thumbnails")], ["access", T("Rophix.Develop:Label.Access")], ["avatar", T("Common.AssetTypes:Label.Avatar")], ["places", T("Common.AssetTypes:Label.Places")], ["passes", T("Common.AssetTypes:Label.GamePasses")], ["products", T("Rophix.Develop:Label.DeveloperProducts")], ["updates", T("Rophix.Develop:Label.GameUpdates")], ["other", T("Rophix.Develop:Label.OtherSettings")]];
const OWN_BUTTONS = ["icon", "thumbnails", "places", "passes", "products", "updates"]; // these tabs save per row

export default function ConfigureUniverse() {
	const location = useLocation();
	const { apiUrl } = useConfigStore();
	const id = Number(new URLSearchParams(location.search).get("id")) || 0;
	const [cfg, setCfg] = useState(null);
	const [form, setForm] = useState(null);
	const [err, setErr] = useState(null);
	const [tab, setTab] = useState(() => {
		const h = window.location.hash.slice(1);
		return MENU.some(([k]) => k === h) ? h : "basic";
	});
	const [saving, setSaving] = useState(false);
	const [alert, flash] = useSystemFeedback();
	const [owner, setOwner] = useState(null);
	const [vip, setVip] = useState(null);
	const loadVip = () => apiCall(apiUrl("develop", "/v1/universes/" + id + "/configuration/vip-servers")).then(setVip).catch(() => {});

	useEffect(() => {
		const main = document.getElementById("container-main");
		if (main) main.classList.add("develop-mode");
		document.body.classList.add("develop-white");
		return () => {
			if (main) main.classList.remove("develop-mode");
			document.body.classList.remove("develop-white");
		};
	}, []);

	useEffect(() => {
		if (!id) { setErr(T("Rophix.Develop:Label.TheUniverseIdIsInvalid")); return; }
		Promise.all([
			apiCall(apiUrl("develop", "/v1/universes/" + id + "/configuration")),
			apiCall(apiUrl("develop", "/v1/universes/" + id))
		]).then(([c, u]) => {
			setCfg(c);
			setOwner(u);
			document.title = "Configure " + c.name + " - " + SITE_NAME;
			loadVip();
			setForm({
				name: c.name, description: c.description || "", genre: c.genre, maxPlayers: String(c.maxPlayers), avatar: c.universeAvatarType,
				privacy: c.privacyType, copy: !!c.isCopyingAllowed, gear: !!c.allowGear,
				gearCats: c.allowedGearCategories || [], gearAll: !(c.allowedGearCategories && c.allowedGearCategories.length),
				paid: !!c.isForSale, price: c.price ? String(c.price) : "", vip: !!c.allowPrivateServers, vipPrice: c.privateServerPrice != null ? String(c.privateServerPrice) : ""
			});
		}).catch(e => setErr(e && e.message ? e.message : T("Rophix.Develop:Label.TheUniverseIdIsInvalid")));
	}, [id]);

	if (err) return <div className="develop-page configure-page"><div className="develop-empty">{err}</div></div>;
	if (!cfg || !form) return <div className="develop-page configure-page"><div className="build-loading-container"><span className="spinner spinner-default" /></div></div>;

	const set = (k, v) => setForm(f => ({ ...f, [k]: v }));
	const back = (owner && owner.creatorType === "Group" ? "/develop/groups/" + owner.creatorTargetId : BASE) + "?View=universes";

	async function save(e) {
		e.preventDefault();
		setSaving(true);
		try {
			const isPublic = form.privacy === "Public";
			const r = await apiCall(apiUrl("develop", "/v2/universes/" + id + "/configuration"), {
				method: "PATCH",
				body: JSON.stringify({
					name: form.name, description: form.description, genre: form.genre, universeAvatarType: form.avatar,
					maxPlayers: Number(form.maxPlayers) || cfg.maxPlayers, isCopyingAllowed: form.copy,
					allowGear: form.gear && (form.gearAll || form.gearCats.length > 0), allowedGearCategories: form.gearAll ? [] : form.gearCats,
					privacyType: form.privacy,
					isForSale: isPublic && form.paid, ...(isPublic && form.paid ? { price: Number(form.price) || 0 } : {}),
					allowPrivateServers: isPublic && form.vip, ...(isPublic && form.vip ? { privateServerPrice: Number(form.vipPrice) || 0 } : {})
				})
			});
			setCfg(r);
			if (!isPublic) setForm(f => ({ ...f, paid: false, vip: false }));
			loadVip();
			flash(T("Rophix.Develop:Label.YourChangesHaveBeenSaved"));
		} catch (e2) {
			flash(e2 && e2.message ? e2.message : T("Rophix.Develop:Label.AnErrorOccurredPleaseTryAgain"), "warning");
		}
		setSaving(false);
	}

	return (
		<div className="develop-page configure-page">
			<SystemFeedback alert={alert} />
			<form onSubmit={save}>
				<div className="configure-header">
					<h2 className="header-text">{T("Rophix.Develop:Heading.ConfigureGame", { name: cfg.name })}</h2>
					<a className="configure-back" href={back}>{T("CommonUI.Controls:Action.Back")}</a>
				</div>
				<table id="build-page" className="configure-table">
					<tbody>
						<tr>
							<td className="menu-area divider-right">
								{MENU.map(([k, label]) => (
									<a key={k} href="#" className={"tab-item" + (tab === k ? " tab-item-selected" : "")} onClick={e => { e.preventDefault(); setTab(k); }}>{label}</a>
								))}
								<div className="configure-thumb">
									<a href={gameUrl(cfg.rootPlaceId, cfg.name)}><Thumb kind="gameicon" id={id} size="150x150" alt={cfg.name} /></a>
								</div>
							</td>
							<td className="content-area">
								{tab === "basic" && (
									<div className="configure-section">
										<div className="configure-row">
											<label htmlFor="configure-name">{T("Feature.AccountSettings:Label.AgedUpDisplayName")}</label>
											<input id="configure-name" className="text-box text-box-large" maxLength={50} value={form.name} onChange={e => set("name", e.target.value)} />
										</div>
										<div className="configure-row">
											<label htmlFor="configure-description">{T("Rophix.Develop:Label.Description")}</label>
											<textarea id="configure-description" className="text-box" rows={7} maxLength={1000} value={form.description} onChange={e => set("description", e.target.value)} />
										</div>
										<div className="configure-row">
											<label htmlFor="configure-genre">{T("Rophix.Develop:Label.Genre")}</label>
											<select id="configure-genre" className="text-box" value={form.genre} onChange={e => set("genre", e.target.value)}>
												{GENRES.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
											</select>
										</div>
										<div className="configure-row">
											<label htmlFor="configure-max">{T("Rophix.Develop:Label.MaxPlayers")}</label>
											<select id="configure-max" className="text-box" value={form.maxPlayers} onChange={e => set("maxPlayers", e.target.value)}>
												{Array.from({ length: 100 }, (_, i) => String(i + 1)).map(n => <option key={n} value={n}>{n}</option>)}
											</select>
										</div>
									</div>
								)}
								{tab === "access" && (() => {
									const isPublic = form.privacy === "Public";
									const group = owner && owner.creatorType === "Group";
									const earn = v => Math.floor((Number(v) || 0) * 0.7).toLocaleString();
									return (
										<div className="configure-section">
											<div className="configure-row">
												<label className="checkbox-label"><input type="radio" name="access" checked={form.privacy === "Public"} onChange={() => set("privacy", "Public")} />{T("Feature.Groups:Label.PublicGroup")}</label>
												<div className="configure-hint">{T("Rophix.Develop:Label.AnyoneCanFindAndPlayThis")}</div>
											</div>
											<div className="configure-row">
												<label className="checkbox-label"><input type="radio" name="access" checked={form.privacy === "FriendsOnly"} onChange={() => set("privacy", "FriendsOnly")} />{group ? T("Rophix.Develop:Label.GroupMembersOnly") : T("Rophix.Develop:Label.FriendsOnly")}</label>
												<div className="configure-hint">{group ? T("Rophix.Develop:Label.OnlyMembersOfTheGroupCan") : T("Rophix.Develop:Label.OnlyYourFriendsCanPlay")}</div>
											</div>
											<div className="configure-row">
												<label className="checkbox-label"><input type="radio" name="access" checked={form.privacy === "Private"} onChange={() => set("privacy", "Private")} />{T("Feature.Groups:Label.PrivateGroup")}</label>
												<div className="configure-hint">{T("Rophix.Develop:Label.OnlyYouCanSeeThisGame")}</div>
											</div>

											<h3 className="configure-subheader">{T("Feature.Home:Label.PaidAccess")}</h3>
											{!isPublic && <div className="configure-hint">{T("Rophix.Develop:Label.TheGameMustBeSetTo")}</div>}
											<div className="configure-row">
												<label className="checkbox-label"><input type="checkbox" disabled={!isPublic || form.vip} checked={isPublic && form.paid} onChange={e => set("paid", e.target.checked)} />{T("Feature.Home:Label.PaidAccess")}</label>
												<div className="configure-hint">{T("Rophix.Develop:Label.PlayersBuyAccessOnceBeforeThey")}</div>
											</div>
											{isPublic && form.paid && (
												<div className="configure-row">
													<label htmlFor="configure-price">{T("Rophix.Develop:Label.Price")}</label>
													<span className="icon-robux-16x16" />{" "}
													<input id="configure-price" className="text-box text-box-small" inputMode="numeric" value={form.price}
														onChange={e => set("price", e.target.value.replace(/[^0-9]/g, "").slice(0, 4))} />
													<span className="configure-hint">{T("Rophix.Develop:Label.PaidAccessEarn", { earn: earn(form.price) })}</span>
												</div>
											)}

											<h3 className="configure-subheader">{T("Feature.PrivateServers:Heading.PrivateServers")}</h3>
											{isPublic && (form.paid || form.vip) && <div className="configure-hint">{T("Rophix.Develop:Label.GamesWithPaidAccessCanT")}</div>}
											<div className="configure-row">
												<label className="checkbox-label"><input type="checkbox" disabled={!isPublic || form.paid} checked={isPublic && form.vip} onChange={e => set("vip", e.target.checked)} />{T("Rophix.Develop:Label.AllowPrivateServers")}</label>
												<div className="configure-hint">{T("Rophix.Develop:Label.PlayersRentTheirOwnServerFor")}</div>
											</div>
											{isPublic && form.vip && (
												<div className="configure-row">
													<label htmlFor="configure-vip-price">{T("Rophix.Develop:Label.Price")}</label>
													<span className="icon-robux-16x16" />{" "}
													<input id="configure-vip-price" className="text-box text-box-small" inputMode="numeric" value={form.vipPrice} placeholder="0"
														onChange={e => set("vipPrice", e.target.value.replace(/[^0-9]/g, "").slice(0, 7))} />
													<span className="configure-hint">{Number(form.vipPrice) > 0 ? T("Rophix.Develop:Label.PrivateServerEarn", { robux: earn(form.vipPrice) }) : T("Feature.Catalog:Label.BreadCrumb.Free")}</span>
												</div>
											)}
											{vip && (
												<div className="configure-row configure-hint">
													{T("Rophix.Develop:Label.PrivateServerStats", { servers: vip.activeServersCount, subscriptions: vip.activeSubscriptionsCount })}
												</div>
											)}
										</div>
									);
								})()}
								{tab === "avatar" && (
									<div className="configure-section">
										<div className="configure-row">
											<label>{T("Rophix.Develop:Label.AvatarType")}</label>
											{AVATARS.map(([v, l]) => (
												<label key={v} className="checkbox-label"><input type="radio" name="avatar" checked={form.avatar === v} onChange={() => set("avatar", v)} />{l}</label>
											))}
										</div>
									</div>
								)}
								{tab === "icon" && <IconTab universeId={id} flash={flash} />}
								{tab === "thumbnails" && <ThumbnailsTab universeId={id} flash={flash} />}
								{tab === "places" && <PlacesTab universeId={id} flash={flash} />}
								{tab === "passes" && <PassesTab universeId={id} flash={flash} />}
								{tab === "products" && <ProductsTab universeId={id} flash={flash} />}
								{tab === "other" && (
									<div className="configure-section">
										<div className="configure-row">
											<label className="checkbox-label"><input type="checkbox" checked={form.copy} onChange={e => set("copy", e.target.checked)} />{T("Feature.GameDetails:Label.AllowCopyingCheckbox")}</label>
										</div>
										<div className="configure-row">
											<label className="checkbox-label"><input type="checkbox" checked={form.gear} onChange={e => set("gear", e.target.checked)} />{T("Rophix.Develop:Label.AllowGear")}</label>
											{form.gear && (
												<ul className="configure-gear">
													<li>
														<label className="checkbox-label">
															<input type="checkbox" checked={form.gearAll} onChange={e => set("gearAll", e.target.checked)} />
															<span className="icon-allgears" />{T("Feature.Catalog:LabelGearAll")}
														</label>
													</li>
													{GEAR_CATEGORIES.map(([k, label, icon]) => (
														<li key={k} className={form.gearAll ? "disabled" : ""}>
															<label className="checkbox-label">
																<input type="checkbox" disabled={form.gearAll} checked={form.gearAll || form.gearCats.indexOf(k) !== -1}
																	onChange={e => set("gearCats", e.target.checked ? form.gearCats.concat(k) : form.gearCats.filter(x => x !== k))} />
																<span className={"icon-" + icon} />{label}
															</label>
														</li>
													))}
												</ul>
											)}
										</div>
									</div>
								)}
								{tab === "updates" && <GameUpdatesTab universeId={id} universeName={cfg.name} />}
								{OWN_BUTTONS.indexOf(tab) === -1 && (
									<div className="configure-buttons">
										<button type="submit" className="btn-medium btn-primary configure-save" disabled={saving}>{T("Feature.PromotedChannels:Action.Save")}</button>
										<a className="btn-medium btn-negative configure-cancel" href={back}>{T("Feature.PromotedChannels:Message.SocialLinkoffPlatformModalCancelButtonText")}</a>
									</div>
								)}
							</td>
						</tr>
					</tbody>
				</table>
			</form>
		</div>
	);
}
