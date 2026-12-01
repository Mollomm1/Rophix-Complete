import React, { useEffect, useRef, useState } from "react";
import { apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";
import { passUrl } from "../games/shared";

import { T } from "../../i18n";
const msg = e => (e && e.message) || T("Rophix.Develop:Label.AnErrorOccurredPleaseTryAgain");

async function upload(url, fields) {
	const fd = new FormData();
	Object.keys(fields).forEach(k => fields[k] != null && fd.append(k, fields[k]));
	const res = await fetch(url, { method: "POST", credentials: "include", body: fd });
	const b = await res.json().catch(() => null);
	if (!res.ok) throw { message: b && b.errors && b.errors[0] ? b.errors[0].message : T("Rophix.Develop:Label.UploadFailed") };
	return b;
}

function PassRow({ p, flash, onChange }) {
	const { apiUrl } = useConfigStore();
	const [price, setPrice] = useState(p.price ? String(p.price) : "");
	const [sale, setSale] = useState(p.isForSale);
	const [name, setName] = useState(p.name);
	const [description, setDescription] = useState(p.description);
	const [busy, setBusy] = useState(false);
	const [ver, setVer] = useState(0);
	const iconRef = useRef(null);

	async function save() {
		setBusy(true);
		try {
			await apiCall(apiUrl("games", "/v1/game-passes/" + p.id), {
				method: "PATCH",
				body: JSON.stringify({ name, description, ...(price ? { price: Number(price) } : {}), isForSale: sale })
			});
			flash(T("Rophix.Develop:Label.YourChangesHaveBeenSaved"));
			onChange();
		} catch (e) { flash(msg(e), "warning"); }
		setBusy(false);
	}

	async function icon() {
		const f = iconRef.current && iconRef.current.files[0];
		if (!f) return;
		try {
			await upload(apiUrl("games", "/v1/game-passes/" + p.id + "/icon"), { "request.files": f });
			iconRef.current.value = "";
			setVer(v => v + 1);
			flash(T("Rophix.Develop:Label.IconUpdated"));
		} catch (e) { flash(msg(e), "warning"); }
	}

	return (
		<div className="configure-monetize-row">
			<div className="configure-monetize-icon">
				<a href={passUrl(p.id, p.name)}><Thumb kind="gamepass" id={p.id} size="150x150" version={ver} alt={p.name} /></a>
				<label className="text-link configure-icon-change">
					{T("Rophix.Develop:Label.ChangeIcon")}
					<input type="file" accept=".png,.jpg,.jpeg,.gif,.bmp" ref={iconRef} onChange={icon} hidden />
				</label>
			</div>
			<div className="configure-monetize-fields">
				<div className="configure-row">
					<label>{T("Feature.AccountSettings:Label.AgedUpDisplayName")}</label>
					<input className="text-box text-box-large" maxLength={50} value={name} onChange={e => setName(e.target.value)} />
				</div>
				<div className="configure-row">
					<label>{T("Rophix.Develop:Label.Description")}</label>
					<textarea className="text-box" rows={2} maxLength={1000} value={description} onChange={e => setDescription(e.target.value)} />
				</div>
				<div className="configure-row">
					<label className="checkbox-label"><input type="checkbox" checked={sale} onChange={e => setSale(e.target.checked)} />{T("Feature.ItemConfiguration:Label.ItemForSale")}</label>
					<span className="icon-robux-16x16" />{" "}
					<input className="text-box text-box-small" inputMode="numeric" placeholder={T("Feature.Item:Label.Price")} value={price}
						onChange={e => setPrice(e.target.value.replace(/[^0-9]/g, "").slice(0, 9))} />
					<span className="configure-hint">{T("Rophix.Develop:Label.SalesEarn", { sales: p.sales, earn: Math.floor((Number(price) || 0) * 0.7) })}</span>
				</div>
				<button type="button" className="btn-medium btn-primary" disabled={busy} onClick={save}>{T("Feature.PromotedChannels:Action.Save")}</button>
			</div>
		</div>
	);
}

export function PassesTab({ universeId, flash }) {
	const { apiUrl } = useConfigStore();
	const [passes, setPasses] = useState(null);
	const [name, setName] = useState("");
	const [description, setDescription] = useState("");
	const [busy, setBusy] = useState(false);
	const fileRef = useRef(null);

	const load = () => apiCall(apiUrl("develop", "/v1/universes/" + universeId + "/game-passes/manage"))
		.then(r => setPasses(r.data || [])).catch(() => setPasses([]));
	useEffect(() => { load(); }, [universeId]);

	async function create() {
		const f = fileRef.current && fileRef.current.files[0];
		if (!name.trim()) { flash(T("Rophix.Develop:Label.NameIsRequired"), "warning"); return; }
		if (!f) { flash(T("Rophix.Develop:Label.PleaseChooseAnImage"), "warning"); return; }
		setBusy(true);
		try {
			await upload(apiUrl("develop", "/v1/universes/" + universeId + "/game-passes"), { name: name.trim(), description, file: f });
			setName(""); setDescription(""); fileRef.current.value = "";
			flash(T("Rophix.Develop:Label.PassCreated"));
			load();
		} catch (e) { flash(msg(e), "warning"); }
		setBusy(false);
	}

	return (
		<div className="configure-section">
			<h3 className="configure-subheader">{T("Rophix.Develop:Label.CreateAPass")}</h3>
			<div className="configure-row">
				<label htmlFor="pass-file">{T("Rophix.Develop:Label.Image")}</label>
				<input id="pass-file" type="file" accept=".png,.jpg,.jpeg,.gif,.bmp" ref={fileRef} />
			</div>
			<div className="configure-row">
				<label htmlFor="pass-name">{T("Feature.AccountSettings:Label.AgedUpDisplayName")}</label>
				<input id="pass-name" className="text-box text-box-large" maxLength={50} value={name} onChange={e => setName(e.target.value)} />
			</div>
			<div className="configure-row">
				<label htmlFor="pass-description">{T("Rophix.Develop:Label.Description")}</label>
				<textarea id="pass-description" className="text-box" rows={2} maxLength={1000} value={description} onChange={e => setDescription(e.target.value)} />
			</div>
			<button type="button" className="btn-medium btn-primary" disabled={busy} onClick={create}>{T("Feature.Groups:Label.CreateGamePass")}</button>
			<h3 className="configure-subheader">{T("Feature.GamePass:Heading.PassesForThisGame")}</h3>
			{passes === null && <span className="spinner spinner-default" />}
			{passes && passes.length === 0 && <div className="develop-empty">{T("Rophix.Develop:Label.ThisGameDoesnTHaveAny")}</div>}
			{passes && passes.map(p => <PassRow key={p.id} p={p} flash={flash} onChange={load} />)}
		</div>
	);
}

function ProductRow({ universeId, d, flash, onChange }) {
	const { apiUrl } = useConfigStore();
	const [name, setName] = useState(d.name);
	const [description, setDescription] = useState(d.description || "");
	const [price, setPrice] = useState(String(d.priceInRobux));
	const [busy, setBusy] = useState(false);
	const [ver, setVer] = useState(0);
	const iconRef = useRef(null);

	async function save() {
		setBusy(true);
		try {
			await apiCall(apiUrl("develop", "/v1/universes/" + universeId + "/developerproducts/" + d.id + "/update"), {
				method: "POST", body: JSON.stringify({ Name: name, Description: description, PriceInRobux: Number(price) || 0 })
			});
			flash(T("Rophix.Develop:Label.YourChangesHaveBeenSaved"));
			onChange();
		} catch (e) { flash(msg(e), "warning"); }
		setBusy(false);
	}

	async function icon() {
		const f = iconRef.current && iconRef.current.files[0];
		if (!f) return;
		try {
			await upload(apiUrl("develop", "/v1/universes/" + universeId + "/developerproducts/" + d.id + "/icon"), { file: f });
			iconRef.current.value = "";
			setVer(v => v + 1);
			flash(T("Rophix.Develop:Label.IconUpdated"));
		} catch (e) { flash(msg(e), "warning"); }
	}

	return (
		<div className="configure-monetize-row">
			<div className="configure-monetize-icon">
				{d.iconImageAssetId ? <Thumb kind="devproduct" id={d.id} size="150x150" version={ver} alt={d.name} /> : <span className="icon-default-generic" />}
				<label className="text-link configure-icon-change">
					{d.iconImageAssetId ? T("Rophix.Develop:Label.ChangeIcon") : T("Rophix.Develop:Label.AddIcon")}
					<input type="file" accept=".png,.jpg,.jpeg,.gif,.bmp" ref={iconRef} onChange={icon} hidden />
				</label>
			</div>
			<div className="configure-monetize-fields">
				<div className="configure-row"><label>{T("Rophix.Develop:Label.ProductID")}</label><span>{d.productId}</span></div>
				<div className="configure-row">
					<label>{T("Feature.AccountSettings:Label.AgedUpDisplayName")}</label>
					<input className="text-box text-box-large" maxLength={50} value={name} onChange={e => setName(e.target.value)} />
				</div>
				<div className="configure-row">
					<label>{T("Rophix.Develop:Label.Description")}</label>
					<textarea className="text-box" rows={2} maxLength={1000} value={description} onChange={e => setDescription(e.target.value)} />
				</div>
				<div className="configure-row">
					<label>{T("Rophix.Develop:Label.Price")}</label>
					<span className="icon-robux-16x16" />{" "}
					<input className="text-box text-box-small" inputMode="numeric" value={price} onChange={e => setPrice(e.target.value.replace(/[^0-9]/g, "").slice(0, 9))} />
				</div>
				<button type="button" className="btn-medium btn-primary" disabled={busy} onClick={save}>{T("Feature.PromotedChannels:Action.Save")}</button>
			</div>
		</div>
	);
}

export function ProductsTab({ universeId, flash }) {
	const { apiUrl } = useConfigStore();
	const [rows, setRows] = useState(null);
	const [name, setName] = useState("");
	const [description, setDescription] = useState("");
	const [price, setPrice] = useState("");
	const [busy, setBusy] = useState(false);

	const load = () => apiCall(apiUrl("develop", "/v1/universes/" + universeId + "/developerproducts?pageNumber=1&pageSize=100"))
		.then(r => setRows(r.developerProducts || [])).catch(() => setRows([]));
	useEffect(() => { load(); }, [universeId]);

	async function create() {
		if (!name.trim()) { flash(T("Rophix.Develop:Label.NameIsRequired"), "warning"); return; }
		setBusy(true);
		try {
			await apiCall(apiUrl("develop", "/v1/universes/" + universeId + "/developerproducts?name=" + encodeURIComponent(name.trim()) +
				"&description=" + encodeURIComponent(description) + "&priceInRobux=" + (Number(price) || 0)), { method: "POST" });
			setName(""); setDescription(""); setPrice("");
			flash(T("Rophix.Develop:Label.DeveloperProductCreated"));
			load();
		} catch (e) { flash(msg(e), "warning"); }
		setBusy(false);
	}

	return (
		<div className="configure-section">
			<h3 className="configure-subheader">{T("Rophix.Develop:Label.CreateADeveloperProduct")}</h3>
			<div className="configure-row">
				<label htmlFor="product-name">{T("Feature.AccountSettings:Label.AgedUpDisplayName")}</label>
				<input id="product-name" className="text-box text-box-large" maxLength={50} value={name} onChange={e => setName(e.target.value)} />
			</div>
			<div className="configure-row">
				<label htmlFor="product-description">{T("Rophix.Develop:Label.Description")}</label>
				<textarea id="product-description" className="text-box" rows={2} maxLength={1000} value={description} onChange={e => setDescription(e.target.value)} />
			</div>
			<div className="configure-row">
				<label htmlFor="product-price">{T("Rophix.Develop:Label.Price")}</label>
				<span className="icon-robux-16x16" />{" "}
				<input id="product-price" className="text-box text-box-small" inputMode="numeric" value={price} onChange={e => setPrice(e.target.value.replace(/[^0-9]/g, "").slice(0, 9))} />
			</div>
			<button type="button" className="btn-medium btn-primary" disabled={busy} onClick={create}>{T("Feature.Chat:Action.Create")}</button>
			<h3 className="configure-subheader">{T("Rophix.Develop:Label.DeveloperProducts")}</h3>
			{rows === null && <span className="spinner spinner-default" />}
			{rows && rows.length === 0 && <div className="develop-empty">{T("Rophix.Develop:Label.ThisGameDoesnTHaveAny2")}</div>}
			{rows && rows.map(d => <ProductRow key={d.id} universeId={universeId} d={d} flash={flash} onChange={load} />)}
		</div>
	);
}
