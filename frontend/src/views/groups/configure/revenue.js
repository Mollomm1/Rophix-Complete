import React, { useEffect, useState } from "react";
import Thumb from "../../../components/common/thumb";
import { GroupModal } from "../tabs";
import { slug as itemSlug } from "../../catalog/constants";
import { t, profileUrl, useApi, errText } from "../shared";
import { GroupDropdown, Pager, SearchDropdown, useCursorList } from "./common";

import { T } from "../../../i18n";

const FRAMES = ["Day", "Week", "Month", "Year"];
const n = x => (Number(x) || 0).toLocaleString();

export function Summary({ ctx }) {
	const api = useApi();
	const [frame, setFrame] = useState("Month");
	const [data, setData] = useState(null);
	const [failed, setFailed] = useState(false);
	useEffect(() => {
		setFailed(false);
		api("economy", "/v1/groups/" + ctx.group.id + "/revenue/summary/" + frame).then(setData).catch(() => setFailed(true));
	}, [frame]);
	const s = data || {};
	return (
		<>
			<div className="container-header">
				<h3 className="group-title-with-input">{t("Label.Summary")}</h3>
				<div className="input-group">
					<GroupDropdown label={t("Label." + frame)} items={FRAMES.map(f => ({ key: f, label: t("Label." + f), active: f === frame }))} onPick={it => setFrame(it.key)} />
				</div>
			</div>
			<div className="section">
				{failed && <div className="section-content-off">{t("Message.UnableToLoadRevenue")}</div>}
				{!failed && (
					<table className={"table section-content" + (data ? "" : " faded")}>
						<tbody className="border-bottom">
							<tr><th>{t("Heading.Categories")}</th><th>{t("Heading.Amount")}</th></tr>
							<tr><td>{t("Label.SaleOfGoods")}</td><td className="icon-robux-container"><span className="icon-robux-16x16" /> <span>{n(s.itemSaleRobux)}</span></td></tr>
							<tr className="pending">
								<td className="pending-sales"><span>{t("Label.PendingSales")}</span> <span className="icon-clock" title={t("Description.PendingSales")} /></td>
								<td className="icon-robux-container"><span className="icon-robux-16x16" /> <span>{n(s.pendingRobux)}</span></td>
							</tr>
							<tr><td>{t("Label.GroupPayouts")}</td><td className="icon-robux-container"><span className="icon-robux-16x16" /> <span>{n(s.groupPayoutRobux)}</span></td></tr>
						</tbody>
						<tfoot>
							<tr><td>{t("Label.Total")}</td><td className="icon-robux-container"><span className="icon-robux-16x16" /> <span>{n((s.itemSaleRobux || 0) + (s.groupPayoutRobux || 0))}</span></td></tr>
						</tfoot>
					</table>
				)}
			</div>
		</>
	);
}

function itemUrl(d) {
	if (!d) return "#";
	return (d.type === "Bundle" ? "/bundles/" : "/catalog/") + d.id + "/" + itemSlug(d.name);
}

export function Sales({ ctx }) {
	const api = useApi();
	const [names, setNames] = useState({});
	const list = useCursorList(cursor => api("economy", "/v2/groups/" + ctx.group.id + "/transactions?transactionType=Sale&limit=10" + (cursor ? "&cursor=" + cursor : "")), [ctx.group.id]);
	useEffect(() => {
		(list.rows || []).filter(r => r.agent && names[r.agent.id] == null).forEach(r => {
			setNames(m => ({ ...m, [r.agent.id]: "" }));
			api("users", "/v1/users/" + r.agent.id).then(u => setNames(m => ({ ...m, [r.agent.id]: u.name }))).catch(() => {});
		});
	}, [list.rows]);
	const rows = list.rows || [];
	const day = s => new Date(s).toLocaleDateString("en-US", { month: "short", day: "2-digit", year: "numeric" });
	const time = s => new Date(s).toLocaleTimeString("en-US", { hour: "numeric", minute: "numeric" });
	return (
		<>
			<div className="container-header"><h3 className="group-title-with-input">{t("Heading.Sales")}</h3></div>
			<div className="section">
				{list.busy && <div><span className="spinner spinner-default" /></div>}
				{!list.busy && rows.length === 0 && <div className="section-content-off">{list.error ? t("Message.LoadTransactionsError") : t("Message.NoTransactions")}</div>}
				{rows.length > 0 && (
					<table className="table table-striped transactions">
						<tbody>
							<tr>
								<th className="date">{t("Heading.Date")}</th>
								<th className="user">{t("Heading.Purchaser")}</th>
								<th className="item">{t("Heading.Item")}</th>
								<th className="amount">{t("Heading.Amount")}</th>
							</tr>
							{rows.map(tx => (
								<tr key={tx.id} className={tx.isPending ? "pending" : undefined}>
									<td className="date"><div>{day(tx.created)}</div><div>{time(tx.created)}</div></td>
									<td className="user">
										{tx.agent && (
											<div className="avatar-card">
												<div className="avatar avatar-headshot avatar-headshot-xs">
													<a className="avatar-card-link" href={profileUrl(tx.agent.id)}><span className="avatar-card-image thumbnail-2d-container"><Thumb kind="headshot" id={tx.agent.id} size="48x48" alt="" /></span></a>
												</div>
												<div className="avatar-card-caption"><a className="avatar-card-name text-name text-overflow" href={profileUrl(tx.agent.id)}>{names[tx.agent.id]}</a></div>
											</div>
										)}
									</td>
									<td className="item">
										{tx.details && (
											<div className="item-format">
												<span className="item-card-image thumbnail-2d-container"><Thumb kind={tx.details.type === "Bundle" ? "bundle" : "asset"} id={tx.details.id} size="48x48" alt="" /></span>
												<div className="item-description"><a className="item-name text-link text-overflow" href={itemUrl(tx.details)}>{tx.details.name}</a></div>
											</div>
										)}
									</td>
									<td className="amount icon-robux-container"><span className="icon-robux-16x16" /> <span>{n(tx.currency.amount)}</span></td>
								</tr>
							))}
						</tbody>
					</table>
				)}
				{rows.length > 0 && <Pager {...list.pager} className="table-pager" />}
			</div>
		</>
	);
}

function AddRecipient({ groupId, onClose, onAdd }) {
	const api = useApi();
	const [pick, setPick] = useState(null);
	const [loading, setLoading] = useState(false);
	const [error, setError] = useState("");
	async function select(u) {
		setLoading(true);
		setError("");
		try {
			const r = await api("groups", "/v1/users/" + u.id + "/groups/roles");
			const g = (r.data || []).find(x => x.group.id === groupId);
			if (!g) { setPick(null); setError(T("Rophix.Groups:Label.TheRecipientsMustBeMembersOf")); }
			else setPick({ userId: u.id, username: u.name, displayName: u.displayName, role: g.role.name });
		} catch (e) { setError(t("Message.DefaultError")); }
		finally { setLoading(false); }
	}
	return (
		<GroupModal title={t("Label.AddPayoutRecipient")} onClose={onClose} buttons={(
			<>
				<button type="button" className="modal-button btn-primary-md" disabled={loading || !pick} onClick={() => onAdd(pick)}>{t("Action.OK")}</button>
				<button type="button" className="modal-button btn-secondary-md" onClick={onClose}>{t("Action.Cancel")}</button>
			</>
		)}>
			<div id="add-payout-recipient">
				<p className="body-text text-description">{t("Label.EnterPayoutRecipient")}</p>
				<SearchDropdown targetType="User" onSelect={select} error={error} />
				<div className="avatar-card">
					{loading && <span className="spinner spinner-sm" />}
					{pick && !loading && (
						<div className="avatar-card-container">
							<div className="avatar avatar-headshot avatar-headshot-sm">
								<a className="avatar-card-link" href={profileUrl(pick.userId)} target="_blank" rel="noreferrer"><span className="avatar-card-image thumbnail-2d-container"><Thumb kind="headshot" id={pick.userId} size="48x48" alt="" /></span></a>
							</div>
							<div className="avatar-card-caption">
								<div className="avatar-name text-overflow">{pick.displayName}</div>
								<div className="avatar-card-label text-secondary text-overflow">{pick.role}</div>
							</div>
						</div>
					)}
				</div>
			</div>
		</GroupModal>
	);
}

function RecipientRow({ user, children, onRemove }) {
	return (
		<tr>
			<td className="user">
				<div className="avatar-card">
					<div className="avatar avatar-headshot avatar-headshot-xs">
						<a className="avatar-card-link" href={profileUrl(user.userId)}><span className="avatar-card-image thumbnail-2d-container"><Thumb kind="headshot" id={user.userId} size="48x48" alt="" /></span></a>
					</div>
					<div className="avatar-card-caption">
						<a className="avatar-card-name text-lead text-overflow" href={profileUrl(user.userId)}>{user.displayName}</a>
						<div className="avatar-card-label text-secondary text-overflow">{user.role}</div>
					</div>
				</div>
			</td>
			<td className="amount">{children}</td>
			<td className="delete"><span onClick={onRemove} className="delete-btn icon-trash-bin" /></td>
		</tr>
	);
}

function Recurring({ ctx, flash }) {
	const api = useApi();
	const [users, setUsers] = useState(null);
	const [failed, setFailed] = useState(false);
	const [adding, setAdding] = useState(false);
	const [saving, setSaving] = useState(false);
	useEffect(() => {
		api("groups", "/v1/groups/" + ctx.group.id + "/payouts")
			.then(async r => {
				const rows = [];
				for (const p of r.data || []) {
					const m = await api("groups", "/v1/users/" + p.user.userId + "/groups/roles").catch(() => ({ data: [] }));
					const g = (m.data || []).find(x => x.group.id === ctx.group.id);
					rows.push({ userId: p.user.userId, username: p.user.username, displayName: p.user.displayName, role: g ? g.role.name : "", amount: p.percentage });
				}
				setUsers(rows);
			})
			.catch(() => { setFailed(true); setUsers([]); });
	}, []);
	const paying = (users || []).reduce((s, u) => s + (Number(u.amount) || 0), 0);
	const over = paying > 100;

	async function save() {
		setSaving(true);
		try {
			await api("groups", "/v1/groups/" + ctx.group.id + "/payouts/recurring", "POST", {
				PayoutType: "Percentage", Recipients: users.map(u => ({ recipientId: u.userId, recipientType: "User", amount: Number(u.amount) || 0 }))
			});
			flash(t("Message.PercentagePaidOut", { percentage: paying }));
		} catch (e) { flash(errText(e), "warning"); }
		finally { setSaving(false); }
	}

	return (
		<>
			<div className="container-header"><h3>{t("Heading.RecurringPayout")}</h3></div>
			<div className="section">
				{users === null && <div className="spinner spinner-default" />}
				{failed && <div className="section-content-off">{t("Message.LoadPayoutsError")}</div>}
				{users && !failed && (
					<div className="recurring-payout">
						<button className="btn-secondary-md add-payout-recipient-button" onClick={() => setAdding(true)}>{t("Label.AddPayoutRecipient")}</button>
						<table className="table table-striped payouts">
							<tbody>
								<tr><td className="user" /><td className="amount" /><td className="delete" /></tr>
								{users.map((u, i) => (
									<RecipientRow key={u.userId} user={u} onRemove={() => setUsers(l => l.filter((_, j) => j !== i))}>
										<div className="form-group payout-input">
											<input value={u.amount} onChange={e => { const v = e.target.value; setUsers(l => l.map((x, j) => (j === i ? { ...x, amount: v } : x))); }}
												className="form-control input-field input-number" type="number" min="0" max="100" />
											<span className="percent">%</span>
										</div>
									</RecipientRow>
								))}
								<tr>
									<td colSpan="2">
										<div className="payout-calc">
											<div><span>{t("Label.PayingOut")}</span> <span>{paying}</span>%</div>
											<div><span>{t("Label.RevenueToGroupFund")}</span> <span>{Math.max(0, 100 - paying)}</span>%</div>
											{over && <div className="text-error">{t("Message.NotEnoughFundsDistribute")}</div>}
										</div>
									</td>
									<td />
								</tr>
							</tbody>
						</table>
						<div className="input-group-btn">
							<button type="button" className="save-button btn-secondary-md" disabled={over || saving} onClick={save}>{t("Action.Save")}</button>
						</div>
					</div>
				)}
			</div>
			{adding && <AddRecipient groupId={ctx.group.id} onClose={() => setAdding(false)}
				onAdd={u => { setAdding(false); if (!users.some(x => x.userId === u.userId)) setUsers(l => l.concat([{ ...u, amount: 0 }])); }} />}
		</>
	);
}

function OneTime({ ctx, flash, funds, reloadFunds }) {
	const api = useApi();
	const [type, setType] = useState("Amount");
	const [users, setUsers] = useState([]);
	const [adding, setAdding] = useState(false);
	const [pending, setPending] = useState(false);
	const calc = u => (type === "Amount" ? Number(u.amount) || 0 : Math.floor(funds * 0.01 * (Number(u.amount) || 0)));
	const paying = users.reduce((s, u) => s + calc(u), 0);
	const remaining = funds - paying;
	const fundsError = remaining < 0 ? t("Message.NotEnoughFundsDistribute") : "";

	async function send() {
		setPending(true);
		try {
			await api("groups", "/v1/groups/" + ctx.group.id + "/payouts", "POST", {
				PayoutType: type === "Amount" ? "FixedAmount" : "Percentage",
				Recipients: users.map(u => ({ recipientId: u.userId, recipientType: "User", amount: Number(u.amount) || 0 }))
			});
			flash(t("Message.AmountPaidOut", { amount: paying.toLocaleString() }));
			setUsers([]);
			reloadFunds();
		} catch (e) { flash(errText(e), "warning"); }
		finally { setPending(false); }
	}

	return (
		<>
			<div className="container-header"><h3>{t("Heading.OneTimePayout")}</h3></div>
			<div className="section">
				{funds === 0 && <div className="section-content-off">{t("Message.NoFundsDistribute")}</div>}
				{funds > 0 && (
					<div className="one-time-payout">
						<div className="distribute-header">
							<span className="distribute-by-text">{t("Label.DistributeBy")}</span>
							<div className="input-group">
								<GroupDropdown className="dropdown" disabled={pending} label={type === "Amount" ? t("Heading.Amount") : t("Label.Percentage")}
									items={[{ key: "Amount", label: t("Heading.Amount") }, { key: "Percentage", label: t("Label.Percentage") }]}
									onPick={it => { setType(it.key); setUsers(l => l.map(u => ({ ...u, amount: 0 }))); }} />
							</div>
						</div>
						<button className="btn-secondary-md add-payout-recipient-button" disabled={pending} onClick={() => setAdding(true)}>{t("Label.AddPayoutRecipient")}</button>
						<table className="table table-striped payouts">
							<tbody>
								<tr><td className="user" /><td className="amount" /><td className="delete" /></tr>
								{users.map((u, i) => (
									<RecipientRow key={u.userId} user={u} onRemove={() => setUsers(l => l.filter((_, j) => j !== i))}>
										<div className={"form-group payout-input" + (type === "Percentage" ? " display-calc" : "")}>
											<span className="amount">
												{type === "Amount" && <span className="robux icon-robux-16x16" />}
												<input value={u.amount} disabled={pending} onChange={e => { const v = e.target.value; setUsers(l => l.map((x, j) => (j === i ? { ...x, amount: v } : x))); }}
													className="form-control input-field input-number" type="number" min="0" max={type === "Amount" ? funds : 100} />
												{type === "Percentage" && <span className="percent">%</span>}
											</span>
											{type === "Percentage" && <span className="calc icon-robux-container"><span className="icon-robux-16x16" /> <span>{calc(u).toLocaleString()}</span></span>}
										</div>
									</RecipientRow>
								))}
								<tr>
									<td colSpan="2">
										<div className="payout-calc">
											<div className="icon-robux-container"><span>{t("Label.PayingOut")}</span> <span className="icon-robux-16x16" /> <span>{paying.toLocaleString()}</span></div>
											<div className="icon-robux-container"><span>{t("Label.RemainingFunds")}</span> <span className="icon-robux-16x16" /> <span>{Math.max(0, remaining).toLocaleString()}</span></div>
											{fundsError && <div className="text-error">{fundsError}</div>}
										</div>
									</td>
									<td />
								</tr>
							</tbody>
						</table>
						<div className="input-group-btn">
							<button type="button" className="save-button btn-primary-md" disabled={pending || !!fundsError || paying <= 0} onClick={send}>{t("Action.Distribute")}</button>
						</div>
					</div>
				)}
			</div>
			{adding && <AddRecipient groupId={ctx.group.id} onClose={() => setAdding(false)}
				onAdd={u => { setAdding(false); if (!users.some(x => x.userId === u.userId)) setUsers(l => l.concat([{ ...u, amount: 0 }])); }} />}
		</>
	);
}

export function Payouts({ ctx, flash, funds, reloadFunds }) {
	const [oneTime, setOneTime] = useState(false);
	return (
		<configure-group-payouts>
			<div className="rbx-tabs-horizontal">
				<ul id="horizontal-tabs" className="nav nav-tabs" role="tablist">
					<li className={"rbx-tab" + (!oneTime ? " active" : "")} onClick={() => setOneTime(false)}><a className="rbx-tab-heading"><span className="text-lead">{t("Heading.RecurringPayout")}</span></a></li>
					<li className={"rbx-tab" + (oneTime ? " active" : "")} onClick={() => setOneTime(true)}><a className="rbx-tab-heading"><span className="text-lead">{t("Heading.OneTimePayout")}</span></a></li>
				</ul>
				{oneTime ? <OneTime ctx={ctx} flash={flash} funds={funds || 0} reloadFunds={reloadFunds} /> : <Recurring ctx={ctx} flash={flash} />}
			</div>
		</configure-group-payouts>
	);
}
