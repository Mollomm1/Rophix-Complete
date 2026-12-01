import React, { useEffect, useState } from "react";
import { api } from "../api";
import { t, num, bytes, dateTime } from "../i18n";
import { PageHead, Box, Form, Row, Input, TextArea, Select, Check, Radio, Status, Modal, Thumb, Notice, useLoad, useCan, useAction, useConfirm } from "../components/ui";
import { ASSET_TYPES, typeName } from "../types";

// gifts (Roblox.Catalog GiftOpener): at the open time the gift item gets a new version (same id, so every copy anyone
// owns or wears changes) from a roblox item imported for it or a file uploaded for it, maybe under a new name.
// Times are typed in local time and sent as utc.
const utc = d => (d && !/[zZ]|[+-]\d\d:\d\d$/.test(d) ? d + "Z" : d);
const pad = n => String(n).padStart(2, "0");
function toLocalInput(d) {
	const x = d ? new Date(utc(d)) : new Date(Date.now() + 3600 * 1000);
	return x.getFullYear() + "-" + pad(x.getMonth() + 1) + "-" + pad(x.getDate()) + "T" + pad(x.getHours()) + ":" + pad(x.getMinutes());
}
const fromLocalInput = v => (v ? new Date(v).toISOString() : "");

const STATUS = { Scheduled: ["blue", "Scheduled"], Opening: ["warn", "Opening"], Opened: ["good", "Opened"] };
const EMPTY = { gift: "", importGift: false, giftForSale: true, keepPrice: true, giftPrice: "0", kind: "Roblox", robloxItem: "", assetTypeId: "", name: "", description: "", useRobloxInfo: true, opensAt: "" };

function ItemCell({ item }) {
	return (
		<div className="nowrap">
			<Thumb kind="Asset" id={item.id} px={30} />{" "}
			<a href={"#assets/" + item.id}>{item.name || t("Asset {id}", { id: item.id })}</a>{" "}
			<span className="mono small muted">{item.id}</span>
			{!item.stored && <div className="small muted">{t("Importing...")}</div>}
		</div>
	);
}

export default function Gifts() {
	const can = useCan();
	const edit = can("catalog.edit");
	const [f, setF] = useState({ ...EMPTY, opensAt: toLocalInput(null) });
	const [file, setFile] = useState(null);
	const [fileKey, setFileKey] = useState(0);
	const [state, , reload] = useLoad(() => api("/gifts"), []);
	const gifts = state && state.data;
	const [run, busy] = useAction();
	const [ask, dialog] = useConfirm();
	const [editing, setEditing] = useState(null);
	const set = (k, v) => setF(x => ({ ...x, [k]: v }));
	useEffect(() => {
		// imports land and Opening rows finish within seconds
		if (!gifts || !gifts.some(g => g.status !== "Opened" && (g.status === "Opening" || !g.gift.stored || !g.source.stored))) return;
		const id = setInterval(reload, 4000);
		return () => clearInterval(id);
	}, [gifts]);

	const ready = f.gift.trim() && f.opensAt && (f.kind === "Upload" ? !!file : f.robloxItem.trim());
	const create = () => run(async () => {
		const form = new FormData();
		form.append("gift", f.gift);
		form.append("importGift", f.importGift);
		form.append("giftForSale", f.giftForSale);
		if (!f.keepPrice) form.append("giftPrice", Math.max(0, parseInt(f.giftPrice, 10) || 0));
		form.append("sourceKind", f.kind);
		if (f.kind === "Upload") {
			form.append("file", file);
			if (f.assetTypeId) form.append("assetTypeId", f.assetTypeId);
		}
		else form.append("robloxItem", f.robloxItem);
		form.append("name", f.name);
		form.append("description", f.description);
		form.append("useRobloxInfo", f.kind === "Roblox" && f.useRobloxInfo);
		form.append("opensAt", fromLocalInput(f.opensAt));
		const r = await api("/gifts", { method: "POST", form });
		setF({ ...EMPTY, opensAt: toLocalInput(null) });
		setFile(null);
		setFileKey(k => k + 1);
		reload();
		return r;
	}, r => r.importJobs && r.importJobs.length
		? t("Gift saved. It opens {when}. Importing from Roblox: {n}.", { when: dateTime(r.gift.opensAt), n: num(r.importJobs.length) })
		: t("Gift saved. It opens {when}.", { when: dateTime(r.gift.opensAt) }));

	const openNow = async g => {
		if (!await ask({
			title: t("Open gift now"),
			body: t("{gift} gets its new version right away, for everyone who owns or wears it, and goes off sale. This can't be undone.", { gift: g.gift.name || g.gift.id }),
			confirmText: t("Open now"), danger: true
		})) return;
		run(async () => { await api("/gifts/" + g.id + "/open", { method: "POST" }); reload(); }, t("Opening the gift."));
	};

	const remove = async g => {
		if (!await ask({
			title: t("Remove gift"),
			body: t("{gift} keeps its current version and the new one stops being hidden.", { gift: g.gift.name || g.gift.id }),
			confirmText: t("Remove"), danger: true
		})) return;
		run(async () => { await api("/gifts/" + g.id, { method: "DELETE" }); reload(); }, t("Gift removed."));
	};

	const saveEdit = () => run(async () => {
		await api("/gifts/" + editing.id, {
			method: "PATCH",
			body: { opensAt: fromLocalInput(editing.opensAt), name: editing.name, description: editing.description, useRobloxInfo: editing.useRobloxInfo }
		});
		setEditing(null);
		reload();
	}, t("Gift saved."));

	return (
		<>
			<PageHead crumbs={[{ label: t("Catalog") }, { label: t("Gifts") }]} title={t("Gifts")}
				sub={t("At the open time the gift item gets a new version: everyone who owns or wears it has the new look at once.")} />
			{edit && (
				<Box title={t("New gift")}>
					<Form onSubmit={() => ready && create()} foot={<button className="btn btn-primary" type="submit" disabled={busy || !ready}>{t("Save gift")}</button>}>
						<Input label={t("Gift item")} value={f.gift} onChange={v => set("gift", v)} placeholder={t("Asset id or link")}
							hint={t("Any item on the site (uploaded or imported), or a Roblox item to import.")} />
						{can("assets.import") && (
							<Row label={t("If it isn't on the site")}>
								<div className="checks">
									<Check checked={f.importGift} onChange={v => set("importGift", v)}>{t("Import it from Roblox")}</Check>
									{f.importGift && <Check checked={f.giftForSale} onChange={v => set("giftForSale", v)}>{t("For sale")}</Check>}
									{f.importGift && f.giftForSale && <Check checked={f.keepPrice} onChange={v => set("keepPrice", v)}>{t("Keep the Roblox price")}</Check>}
								</div>
							</Row>
						)}
						{f.importGift && f.giftForSale && !f.keepPrice && <Input label={t("Price (R$)")} type="number" min="0" size="sm" value={f.giftPrice} onChange={v => set("giftPrice", v)} />}
						<Row label={t("New version from")}>
							<div className="checks">
								<Radio name="gift-kind" value="Roblox" current={f.kind} onChange={v => set("kind", v)}>{t("Roblox item (imported)")}</Radio>
								<Radio name="gift-kind" value="Upload" current={f.kind} onChange={v => set("kind", v)}>{t("Upload a file")}</Radio>
							</div>
						</Row>
						{f.kind === "Roblox" ? (
							<Input label={t("Roblox item")} value={f.robloxItem} onChange={v => set("robloxItem", v)} placeholder="https://www.roblox.com/catalog/..."
								hint={t("Its content and kind of item become the gift's next version (a gear can open into a hat). Imported if it isn't on the site yet, and hidden until the gift opens.")} />
						) : (<>
							<Row label={t("File")} hint={t("rbxm or rbxmx.")}>
								<input key={fileKey} type="file" className="input-file" accept=".rbxm,.rbxmx" onChange={e => setFile(e.target.files[0] || null)} />
								{file && <span className="muted small"> {bytes(file.size)}</span>}
							</Row>
							<Select label={t("Opens as")} value={f.assetTypeId} onChange={v => set("assetTypeId", v)}
								options={[{ value: "", label: t("Same kind as the gift") }].concat(ASSET_TYPES.filter(x => x.shop).map(x => ({ value: String(x.id), label: t(x.name) })))}
								hint={t("Pick another kind to change it when it opens, like a gear that opens into a hat.")} />
						</>)}
						<Input label={t("Name once opened")} value={f.name} onChange={v => set("name", v)} placeholder={t("Keep the current name")} />
						<TextArea label={t("Description once opened")} rows={3} value={f.description} onChange={v => set("description", v)} placeholder={t("Keep the current description")} />
						{f.kind === "Roblox" && (
							<Row label="">
								<Check checked={f.useRobloxInfo} onChange={v => set("useRobloxInfo", v)}>{t("Use the Roblox item's name and description when these are empty")}</Check>
							</Row>
						)}
						<Input label={t("Opens at")} type="datetime-local" value={f.opensAt} onChange={v => set("opensAt", v)}
							hint={t("Your local time. The gift goes off sale when it opens.")} />
					</Form>
				</Box>
			)}
			<Box title={t("Gifts")} flush>
				{!gifts ? <div className="pad muted">{t("Loading...")}</div> : gifts.length === 0 ? <div className="pad muted">{t("No gifts yet.")}</div> : (
					<table className="grid">
						<thead><tr><th>{t("State")}</th><th>{t("Gift item")}</th><th>{t("New version")}</th><th>{t("Name once opened")}</th><th>{t("Opens at")}</th><th className="num">{t("Avatars")}</th><th /></tr></thead>
						<tbody>{gifts.map(g => {
							const [kind, label] = STATUS[g.status] || ["grey", g.status];
							return (
								<tr key={g.id}>
									<td>
										<Status kind={g.lastError ? "bad" : kind} title={g.lastError || ""}>{t(label)}</Status>
										{g.lastError && <div className="small text-bad">{t("Retrying: {error}", { error: g.lastError })}</div>}
										{g.status === "Opened" && g.publishedVersion ? <div className="small muted">{t("Version {n}", { n: g.publishedVersion })}</div> : null}
									</td>
									<td><ItemCell item={g.gift} /></td>
									<td>
										<ItemCell item={g.source} />
										<div className="small muted">{g.sourceKind === "Upload" ? t("Uploaded file") : t("Roblox item")}</div>
										{g.gift.assetTypeId && g.source.assetTypeId && g.gift.assetTypeId !== g.source.assetTypeId && g.status !== "Opened" &&
											<div className="small">{t("{from} becomes {to}", { from: typeName(g.gift.assetTypeId), to: typeName(g.source.assetTypeId) })}</div>}
									</td>
									<td className="small">{g.newName || (g.useSourceInfo ? <span className="muted">{t("Roblox item's name")}</span> : <span className="muted">{t("Unchanged")}</span>)}</td>
									<td className="small nowrap">{dateTime(g.status === "Opened" ? g.openedAt : g.opensAt)}</td>
									<td className="num mono">{g.status === "Opened" ? num(g.avatarsUpdated) : ""}</td>
									<td className="actions">
										{edit && g.status === "Scheduled" && <>
											<button type="button" className="btn btn-sm" disabled={busy}
												onClick={() => setEditing({ id: g.id, opensAt: toLocalInput(g.opensAt), name: g.newName || "", description: g.newDescription || "", useRobloxInfo: g.useSourceInfo, roblox: g.sourceKind === "Roblox" })}>{t("Edit")}</button>
											<button type="button" className="btn btn-sm btn-primary" disabled={busy} onClick={() => openNow(g)}>{t("Open now")}</button>
											<button type="button" className="btn btn-sm" disabled={busy} onClick={() => remove(g)}>{t("Remove")}</button>
										</>}
										{edit && g.status === "Opening" && g.lastError && <button type="button" className="btn btn-sm" disabled={busy} onClick={() => run(async () => { await api("/gifts/" + g.id + "/open", { method: "POST" }); reload(); }, t("Opening the gift."))}>{t("Retry now")}</button>}
									</td>
								</tr>
							);
						})}</tbody>
					</table>
				)}
			</Box>
			{gifts && gifts.some(g => g.status !== "Opened" && !g.source.stored) && <Notice kind="warn">{t("A gift whose new version is still importing waits for it when its time comes.")}</Notice>}
			{editing && (
				<Modal title={t("Edit gift")} onClose={() => setEditing(null)}
					foot={<>
						<button type="button" className="btn btn-primary" disabled={busy || !editing.opensAt} onClick={saveEdit}>{t("Save")}</button>
						<button type="button" className="btn" onClick={() => setEditing(null)}>{t("Cancel")}</button>
					</>}>
					<Input label={t("Opens at")} type="datetime-local" value={editing.opensAt} onChange={v => setEditing(x => ({ ...x, opensAt: v }))}
						hint={t("Your local time. A time in the past opens it right away.")} />
					<Input label={t("Name once opened")} value={editing.name} onChange={v => setEditing(x => ({ ...x, name: v }))} placeholder={t("Keep the current name")} />
					<TextArea label={t("Description once opened")} rows={3} value={editing.description} onChange={v => setEditing(x => ({ ...x, description: v }))} placeholder={t("Keep the current description")} />
					{editing.roblox && <Row label=""><Check checked={editing.useRobloxInfo} onChange={v => setEditing(x => ({ ...x, useRobloxInfo: v }))}>{t("Use the Roblox item's name and description when these are empty")}</Check></Row>}
				</Modal>
			)}
			{dialog}
		</>
	);
}
