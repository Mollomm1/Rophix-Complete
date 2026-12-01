import React, { useState } from "react";
import { api } from "../api";
import { t, num, robux, dateTime } from "../i18n";
import { PageHead, Box, Thumb, Status, Loading, Empty, ErrorBox, Pager, Filters, useLoad, Tabs } from "../components/ui";
import { TxTable } from "./users";

export default function Economy({ tab, q }) {
	const go = k => { window.location.hash = "economy/" + k; };
	return (
		<>
			<PageHead crumbs={[{ label: t("Economy") }, { label: tab === "trades" ? t("Trades") : tab === "resale" ? t("Resale") : t("Transactions") }]} title={t("Economy")} />
			<Tabs active={tab} onChange={go} tabs={[{ key: "transactions", label: t("Transactions") }, { key: "trades", label: t("Trades") }, { key: "resale", label: t("Resale") }]} />
			{tab === "transactions" && <Transactions q={q} />}
			{tab === "trades" && <Trades q={q} />}
			{tab === "resale" && <Resale />}
		</>
	);
}

function nav(tab, q, k, v) {
	const n = new URLSearchParams(q.toString());
	if (v) n.set(k, v); else n.delete(k);
	window.location.hash = "economy/" + tab + (n.toString() ? "?" + n.toString() : "");
}

function Transactions({ q }) {
	const type = q.get("type") || "";
	const user = q.get("user") || "";
	const [page, setPage] = useState(1);
	const [d, err, reload] = useLoad(() => api("/economy/transactions?page=" + page + "&type=" + encodeURIComponent(type) + (user ? "&userId=" + user : "")), [page, type, user]);
	return (
		<>
			<Filters value={user} placeholder={t("User id")} onSearch={v => nav("transactions", q, "user", v.replace(/\D/g, ""))}>
				<select className="input input-auto" value={type} onChange={e => nav("transactions", q, "type", e.target.value)} aria-label={t("Type")}>
					<option value="">{t("All types")}</option>
					{d && d.types.map(x => <option key={x} value={x}>{x}</option>)}
				</select>
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : <><TxTable d={d} showUser />{d && <Pager page={page} total={d.total} size={50} onPage={setPage} />}</>}
		</>
	);
}

function Trades({ q }) {
	const status = q.get("status") || "";
	const user = q.get("user") || "";
	const [page, setPage] = useState(1);
	const [d, err, reload] = useLoad(() => api("/economy/trades?page=" + page + "&status=" + encodeURIComponent(status) + (user ? "&userId=" + user : "")), [page, status, user]);
	return (
		<>
			<Filters value={user} placeholder={t("User id")} onSearch={v => nav("trades", q, "user", v.replace(/\D/g, ""))}>
				<select className="input input-auto" value={status} onChange={e => nav("trades", q, "status", e.target.value)} aria-label={t("Status")}>
					<option value="">{t("All statuses")}</option>
					{d && d.statuses.map(x => <option key={x} value={x}>{x}</option>)}
				</select>
			</Filters>
			{err ? <ErrorBox error={err} onRetry={reload} /> : !d ? <Loading /> : d.data.length === 0 ? <Empty>{t("No trades.")}</Empty> : (
				<>
					<table className="grid">
						<thead><tr><th className="num">{t("Id")}</th><th>{t("Date")}</th><th>{t("Sender")}</th><th>{t("Sender gives")}</th><th>{t("Receiver")}</th><th>{t("Receiver gives")}</th><th>{t("Status")}</th></tr></thead>
						<tbody>
							{d.data.map(({ trade: x, senderName, receiverName, items }) => {
								const side = owner => (
									<>
										{items.filter(i => i.ownerId === owner).map(i => <a key={i.userAssetId} href={"#assets/" + i.assetId} title={String(i.assetId)}><Thumb kind="Asset" id={i.assetId} px={24} /></a>)}
										{(owner === x.senderId ? x.senderRobux : x.receiverRobux) > 0 && <span className="mono small"> {robux(owner === x.senderId ? x.senderRobux : x.receiverRobux)}</span>}
									</>
								);
								return (
									<tr key={x.id}>
										<td className="num mono">{x.id}</td>
										<td className="small nowrap">{dateTime(x.created)}</td>
										<td><a href={"#users/" + x.senderId}>{senderName || x.senderId}</a></td>
										<td>{side(x.senderId)}</td>
										<td><a href={"#users/" + x.receiverId}>{receiverName || x.receiverId}</a></td>
										<td>{side(x.receiverId)}</td>
										<td><Status kind={x.status === "Completed" ? "good" : x.status === "Open" ? "blue" : "grey"}>{x.status}</Status></td>
									</tr>
								);
							})}
						</tbody>
					</table>
					<Pager page={page} total={d.total} size={50} onPage={setPage} />
				</>
			)}
		</>
	);
}

function Resale() {
	const [page, setPage] = useState(1);
	const [d, err, reload] = useLoad(() => api("/economy/resale?page=" + page), [page]);
	if (err) return <ErrorBox error={err} onRetry={reload} />;
	if (!d) return <Loading />;
	const u = id => <a href={"#users/" + id}>{d.users[String(id)] || id}</a>;
	return (
		<>
			<Box title={t("Resale purchases")} flush>
				{d.sales.length === 0 ? <div className="pad muted">{t("None yet.")}</div> : (
					<table className="grid">
						<thead><tr><th>{t("Date")}</th><th className="cell-thumb" /><th>{t("Item")}</th><th>{t("Seller")}</th><th>{t("Buyer")}</th><th className="num">{t("Price")}</th></tr></thead>
						<tbody>{d.sales.map(s => (
							<tr key={s.id}><td className="small nowrap">{dateTime(s.created)}</td><td className="cell-thumb"><Thumb kind="Asset" id={s.assetId} px={24} /></td>
								<td><a href={"#catalog/" + s.assetId}>{s.assetId}</a></td><td>{u(s.sellerId)}</td><td>{u(s.buyerId)}</td><td className="num mono">{num(s.price)}</td></tr>))}
						</tbody>
					</table>
				)}
				<Pager page={page} total={d.total} size={50} onPage={setPage} />
			</Box>
			<Box title={t("Open resale listings")} flush>
				{d.listings.length === 0 ? <div className="pad muted">{t("None.")}</div> : (
					<table className="grid">
						<thead><tr><th className="cell-thumb" /><th>{t("Item")}</th><th>{t("Seller")}</th><th className="num">{t("Serial")}</th><th className="num">{t("Price")}</th></tr></thead>
						<tbody>{d.listings.map(l => (
							<tr key={l.userAssetId}><td className="cell-thumb"><Thumb kind="Asset" id={l.assetId} px={24} /></td><td><a href={"#catalog/" + l.assetId}>{l.assetId}</a></td>
								<td>{u(l.sellerId)}</td><td className="num mono">{l.serialNumber || ""}</td><td className="num mono">{num(l.price)}</td></tr>))}
						</tbody>
					</table>
				)}
			</Box>
		</>
	);
}
