import React, { useEffect, useState } from "react";
import { useLocation } from "react-router-dom";
import { apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import { itemUrl, BASE } from "./legacy";
import "@fontsource/source-sans-pro/400.css";
import "@fontsource/source-sans-pro/600.css";
import "../../styles/pages/develop/legacy.css";
import "../../styles/pages/develop/develop.css";

import { T, SITE_NAME } from "../../i18n";
import { assetTypeLabel } from "../../i18n/assetTypes";
const TYPE_NAME = { 2: "T-Shirt", 3: "Audio", 10: "Model", 11: "Shirt", 12: "Pants", 13: "Decal", 24: "Animation", 38: "Plugin", 40: "Mesh", 9: "Place", 21: "Badge", 34: "Pass" };
const GENRES = ["All", "Town and City", "Medieval", "Sci-Fi", "Fighting", "Horror", "Naval", "Adventure", "Sports", "Comedy", "Western", "Military", "Building", "FPS", "RPG"];

export default function Configure() {
	const location = useLocation();
	const { apiUrl } = useConfigStore();
	const id = Number(new URLSearchParams(location.search).get("id")) || 0;
	const [asset, setAsset] = useState(null);
	const [err, setErr] = useState(null);
	const [tab, setTab] = useState("basic");
	const [form, setForm] = useState(null);
	const [saving, setSaving] = useState(false);
	const [msg, setMsg] = useState(null);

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
		if (!id) { setErr(T("Rophix.Develop:Label.TheAssetIdIsInvalid")); return; }
		apiCall(apiUrl("develop", "/v1/develop/assets/" + id), { method: "GET" })
			.then(a => {
				setAsset(a);
				document.title = "Configure " + (TYPE_NAME[a.assetTypeId] || "Item") + " - " + SITE_NAME;
				setForm({ name: a.name, description: a.description, genres: a.genres, isForSale: a.isForSale, isUnlisted: !!a.isUnlisted, price: a.isForSale && a.priceInRobux ? String(a.priceInRobux) : "" });
			})
			.catch(e => setErr(e && e.message ? e.message : T("Rophix.Develop:Label.TheAssetIdIsInvalid")));
	}, [id]);

	if (err) return <div className="develop-page configure-page"><div className="develop-empty">{err}</div></div>;
	if (!asset || !form) return <div className="develop-page configure-page"><div className="build-loading-container"><span className="spinner spinner-default" /></div></div>;

	const typeName = TYPE_NAME[asset.assetTypeId] || "Item";
	const price = Number(form.price) || 0;
	const earn = Math.floor(price * 0.7);
	const set = (k, v) => setForm(f => ({ ...f, [k]: v }));

	function toggleGenre(g) {
		let list = form.genres.filter(x => x !== "All");
		if (g === "All") list = ["All"];
		else list = list.indexOf(g) !== -1 ? list.filter(x => x !== g) : list.concat(g);
		set("genres", list.length ? list : ["All"]);
	}

	async function save(e) {
		e.preventDefault();
		setSaving(true);
		setMsg(null);
		try {
			const r = await apiCall(apiUrl("develop", "/v1/develop/assets/" + id), {
				method: "PATCH",
				body: JSON.stringify({
					name: form.name, description: form.description, genres: form.genres,
					isForSale: form.isForSale, priceInRobux: asset.canSetPrice && form.isForSale ? price : 0,
					...(asset.canUnlist ? { isUnlisted: form.isUnlisted } : {})
				})
			});
			setAsset(a => ({ ...a, name: r.name, description: r.description, isForSale: r.isForSale, priceInRobux: r.priceInRobux }));
			setMsg({ ok: true, text: T("Rophix.Develop:Label.YourChangesHaveBeenSaved") });
		} catch (e2) {
			setMsg({ ok: false, text: e2 && e2.message ? e2.message : T("Rophix.Develop:Label.AnErrorOccurredPleaseTryAgain") });
		}
		setSaving(false);
	}

	const back = (asset.creatorType === "Group" ? "/develop/groups/" + asset.creatorId : BASE) + "?View=" + asset.assetTypeId;

	return (
		<div className="develop-page configure-page">
			<form onSubmit={save}>
				<div className="configure-header">
					<h2 className="header-text">{T("Feature.Item:Action.Configure")} {assetTypeLabel(typeName)}</h2>
					<a className="configure-back" href={back}>{T("CommonUI.Controls:Action.Back")}</a>
				</div>
				<table id="build-page" className="configure-table">
					<tbody>
						<tr>
							<td className="menu-area divider-right">
								<a href="#" className={"tab-item" + (tab === "basic" ? " tab-item-selected" : "")} onClick={e => { e.preventDefault(); setTab("basic"); }}>{T("Rophix.Develop:Label.BasicSettings")}</a>
								{asset.canSell && <a href="#" className={"tab-item" + (tab === "sales" ? " tab-item-selected" : "")} onClick={e => { e.preventDefault(); setTab("sales"); }}>{T("Feature.Groups:Heading.Sales")}</a>}
								<div className="configure-thumb">
									<a href={itemUrl(id, asset.name, asset.assetTypeId)}><Thumb kind="asset" id={id} size="150x150" alt={asset.name} /></a>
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
											<label>{T("Rophix.Develop:Label.Genre")}</label>
											<div className="configure-genres">
												{GENRES.map(g => (
													<label key={g} className="checkbox-label"><input type="checkbox" checked={form.genres.indexOf(g) !== -1} onChange={() => toggleGenre(g)} />{g}</label>
												))}
											</div>
										</div>
									</div>
								)}
								{tab === "sales" && asset.canSell && (
									<div className="configure-section">
										{asset.isLimited ? (
											<div className="develop-empty">{T("Rophix.Develop:Label.LimitedItemsCanTBeConfigured")}</div>
										) : asset.canSetPrice ? (
											<>
												<div className="configure-row">
													<label className="checkbox-label"><input type="checkbox" checked={form.isForSale} onChange={e => set("isForSale", e.target.checked)} />{T("Rophix.Develop:Label.SellThisItem")}</label>
												</div>
												{form.isForSale && (
													<>
														<div className="configure-row">
															<label htmlFor="configure-price">{T("Rophix.Develop:Label.Price")}</label>
															<span className="icon-robux-16x16" />{" "}
															<input id="configure-price" className="text-box text-box-small" inputMode="numeric" value={form.price}
																onChange={e => set("price", e.target.value.replace(/[^0-9]/g, "").slice(0, 9))} />
															<span className="configure-hint">{T("Rophix.Develop:Label.MinimumRobux", { price: asset.minPrice })}</span>
														</div>
														<div className="configure-row configure-fee">
															<div>{T("Rophix.Develop:Label.MarketplaceFee30")} <span className="icon-robux-16x16" /> {(price - earn).toLocaleString()}</div>
															<div>{T("Rophix.Develop:Label.YouWillEarn")} <span className="icon-robux-16x16" /> {earn.toLocaleString()}</div>
														</div>
													</>
												)}
											</>
										) : (
											<div className="configure-row">
												<label className="checkbox-label"><input type="checkbox" checked={form.isForSale} onChange={e => set("isForSale", e.target.checked)} />{T("Feature.Item:Label.Free")}</label>
												<div className="configure-hint">{T("Rophix.Develop:Label.FreeItemsCanBeTakenBy")}</div>
											</div>
										)}
										{asset.canUnlist && (
											<div className="configure-row">
												<label className="checkbox-label"><input type="checkbox" checked={form.isUnlisted} onChange={e => set("isUnlisted", e.target.checked)} />{T("Rophix.Develop:Label.Unlisted")}</label>
												<div className="configure-hint">{T("Rophix.Develop:Label.HiddenFromLibrarySearchAnyoneWith")}</div>
											</div>
										)}
									</div>
								)}
								<div className="configure-buttons">
									<button type="submit" className="btn-medium btn-primary configure-save" disabled={saving}>{T("Feature.PromotedChannels:Action.Save")}</button>
									<a className="btn-medium btn-negative configure-cancel" href={back}>{T("Feature.PromotedChannels:Message.SocialLinkoffPlatformModalCancelButtonText")}</a>
									{msg && <span className={"configure-msg " + (msg.ok ? "status-confirm" : "status-error")}>{msg.text}</span>}
								</div>
							</td>
						</tr>
					</tbody>
				</table>
			</form>
		</div>
	);
}
