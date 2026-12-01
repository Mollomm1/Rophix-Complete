import React, { useEffect, useState } from "react";
import { apiCall, useAuthStore } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Modal from "../../components/common/modal";
import Thumb from "../../components/common/thumb";
import { useSystemFeedback } from "../../components/common/systemFeedback";
import { gameUrl } from "./shared";
import "../../styles/pages/games/privateServer.css";

import { T, SITE_NAME } from "../../i18n";
const longDate = s => {
	const d = new Date(s);
	return isNaN(d) ? "" : d.toLocaleDateString("en-US", { month: "short", day: "numeric", year: "numeric" });
};

function Toggle({ id, on, disabled, onClick }) {
	return (
		<span id={id} role="switch" aria-checked={on} className={"btn-toggle" + (on ? " on" : "") + (disabled ? " disabled" : "")} onClick={disabled ? undefined : onClick}>
			<span className="toggle-flip" /><span className="toggle-on" /><span className="toggle-off" />
		</span>
	);
}

function Robux({ n }) {
	return <><span className="icon-robux-16x16" /><span className="text-robux">{Number(n).toLocaleString()}</span></>;
}

export default function ConfigurePrivateServer() {
	const { apiUrl } = useConfigStore();
	const { refresh } = useAuthStore();
	const id = Number(new URLSearchParams(window.location.search).get("privateServerId")) || 0;
	const [s, setS] = useState(null);
	const [err, setErr] = useState(null);
	const [busy, setBusy] = useState(false);
	const [modal, setModal] = useState(null);
	const [alert, flash] = useSystemFeedback();
	const api = (path, method, body) => apiCall(apiUrl("games", path), { method: method || "GET", body: body === undefined ? undefined : JSON.stringify(body) });

	const load = () => api("/v1/vip-servers/" + id).then(r => { setS(r); document.title = "Configure Private Server - " + SITE_NAME; })
		.catch(e => setErr((e && e.message) || T("Feature.VIPServer:Message.ServerNotExistError")));
	useEffect(() => { if (id) load(); else setErr(T("Feature.VIPServer:Message.ServerNotExistError")); }, [id]);

	if (err) return <div id="private-server-configure"><div className="section-content-off">{err}</div></div>;
	if (!s) return <div id="private-server-configure"><span className="spinner spinner-default" /></div>;

	const game = gameUrl(s.game.rootPlace.id, s.game.name);
	const link = window.location.origin + game + "?privateServerLinkCode=" + s.joinCode; // this site, whatever its domain
	const paid = s.subscription.price > 0;
	const cancelled = s.cancelReason !== 0;
	const close = () => setModal(null);

	async function patch(path, body, ok, bad) {
		setBusy(true);
		try {
			const r = await api(path, "PATCH", body);
			flash(ok);
			if (path.endsWith("/permissions")) setS(x => ({ ...x, permissions: r }));
			else if (path.endsWith("/subscription")) { await load(); if (refresh) refresh(); }
			else setS(r);
			setBusy(false);
			return true;
		} catch (e) {
			flash((e && e.message) || bad, "warning");
			setBusy(false);
			return false;
		}
	}

	async function addPlayers() {
		const names = (modal.value || "").split(/[\s,]+/).filter(Boolean);
		if (!names.length) { setModal(m => ({ ...m, error: T("Rophix.Games:Label.PleaseSelectAtLeastOnePlayer") })); return; }
		const r = await apiCall(apiUrl("users", "/v1/usernames/users"), { method: "POST", body: JSON.stringify({ usernames: names, excludeBannedUsers: true }) }).catch(() => null);
		const ids = ((r && r.data) || []).map(u => u.id);
		if (!ids.length) { setModal(m => ({ ...m, error: T("Feature.VIPServer:Message.InvalidUserError") })); return; }
		if (await patch("/v1/vip-servers/" + id + "/permissions", { usersToAdd: ids }, T("Rophix.Games:Label.SuccessfullyAddedPlayersToServerMembers"), T("Rophix.Games:Label.UnableToAddPlayersToServer"))) close();
	}

	function copy() {
		if (cancelled) return;
		const done = () => flash(T("Rophix.Games:Label.LinkCopied"));
		if (navigator.clipboard) navigator.clipboard.writeText(link).then(done).catch(() => {});
		else { const el = document.getElementById("copy-game-link"); el.select(); document.execCommand("copy"); done(); }
	}

	const subText = !paid
		? T("Rophix.Games:Label.ThisPrivateServerIsFreeIt")
		: cancelled || s.subscription.expired ? T("Feature.VIPServer:Label.PrivateServerExpirationDate", { date: longDate(s.subscription.expirationDate) }) + "."
			: s.subscription.active ? <>{T("Feature.VIPServer:Label.PrivateServerSubscriptionMonthlyPaymentDue", { value: <Robux n={s.subscription.price} /> })}. {T("Feature.VIPServer:Label.SubscriptionChargeDate", { date: longDate(s.subscription.expirationDate) })}.</>
				: T("Feature.VIPServer:Label.PrivateServerWillExpireDate", { dateToExpire: longDate(s.subscription.expirationDate) }) + ".";

	return (
		<div id="private-server-configure">
			<div className="alert-system-feedback">
				<div className={"alert" + (alert ? " on " + (alert.type === "warning" ? "alert-warning" : "alert-success") : "")}>{alert ? alert.text : ""}</div>
			</div>
			<div className="private-server-container">
				<div className="container-header see-all-container-header">
					<h1>{T("Feature.PrivateServers:Heading.ConfigurePrivateServer")}</h1>
					<a className="btn-secondary-xs btn-more see-all-link-icon" href={game + "#game-instances"}>{T("Feature.VIPServer:Action.BackToPrivateServers")}</a>
				</div>
				<div className="section-content">
					<div className="form-group">
						<span className="text-label">{T("Feature.PrivateServers:Label.GameName")}</span>
						<span className="text-label private-server-value"><a className="text-name" href={game}>{s.game.name}</a></span>
					</div>
					<div className="form-group">
						<span className="text-label">{T("Feature.VIPServer:Label.Server")}</span>
						<span className="text-label private-server-value">
							{s.name}
							{!cancelled && <span className="icon-edit private-server-name-edit" title={T("Feature.VIPServer:Heading.ChangePrivateServerName")} onClick={() => setModal({ kind: "name", value: s.name })} />}
						</span>
					</div>
					<div className="form-group">
						<span className="text-label">{T("Feature.VIPServer:Label.PrivateServerStatus")}</span>
						<Toggle id="private-server-status" on={s.active} disabled={busy || cancelled}
							onClick={() => patch("/v1/vip-servers/" + id, { active: !s.active }, T("Feature.VIPServer:Label.ChangeServerStatusSuccess"), T("Feature.VIPServer:Label.ChangeServerStatusError"))} />
					</div>
					<div className="form-group">
						<span className="text-label">{T("Feature.VIPServer:Label.SubscriptionStatus")}</span>
						<Toggle id="private-server-subscription" on={paid && s.subscription.active && !cancelled} disabled={busy || !paid || (!s.subscription.active && !s.subscription.canRenew)}
							onClick={() => setModal({ kind: s.subscription.active && !cancelled ? "cancel" : "renew" })} />
					</div>
					<div className="private-server-subscription-text">{subText}</div>
				</div>
				<div className="section-content">
					<div className="form-group">
						<span className="text-label">{T("Feature.VIPServer:Label.FriendsAllowed")}</span>
						<Toggle id="private-server-friends" on={s.permissions.friendsAllowed} disabled={busy || !s.active || cancelled}
							onClick={() => patch("/v1/vip-servers/" + id + "/permissions", { friendsAllowed: !s.permissions.friendsAllowed }, T("Feature.VIPServer:Label.ChangeFriendsAllowedSuccess"), T("Feature.VIPServer:Label.ChangeFriendsAllowedError"))} />
					</div>
					<div className="form-group private-server-button-row">
						<span className="text-label">{T("Feature.VIPServer:Label.ServerMembers")}</span>
						<button type="button" className="btn-control-xs private-server-add-players" disabled={!s.active || cancelled} onClick={() => setModal({ kind: "add", value: "" })}>{T("Rophix.Games:Label.AddPlayers")}</button>
					</div>
					<ul className="private-server-members">
						{s.permissions.users.map(u => (
							<li key={u.id} className="private-server-member">
								<a href={"/users/" + u.id + "/profile"} className="avatar avatar-headshot-sm">
									<Thumb kind="headshot" id={u.id} size="48x48" alt={T("Rophix.Games:Label.HeadshotOf", { username: u.name })} />
								</a>
								<a className="text-name text-overflow" href={"/users/" + u.id + "/profile"}>{u.displayName}</a>
								<button type="button" className="btn-control-xs" disabled={busy || !s.active || cancelled} onClick={() => setModal({ kind: "remove", user: u })}>{T("Feature.VIPServer:Action.Remove")}</button>
							</li>
						))}
					</ul>
					<div className="form-group private-server-button-row">
						<span className="text-label">{T("Feature.VIPServer:Label.PrivateServerLink")}</span>
						<button type="button" className="btn-control-xs private-server-regenerate" disabled={busy || cancelled}
							onClick={() => patch("/v1/vip-servers/" + id, { newJoinCode: true }, T("Feature.VIPServer:Label.UpdateJoinGameLinkSuccess"), T("Feature.VIPServer:Label.UpdateJoinGameLinkError"))}>{T("Feature.VIPServer:Action.RegenerateJoinLink")}</button>
					</div>
					<div className="input-group">
						<div className="input-group-btn">
							<button type="button" className="input-addon-btn private-server-copy" onClick={copy}><span className="icon-copy" /></button>
						</div>
						<input id="copy-game-link" className="input-field form-control" type="text" readOnly placeholder={T("Feature.VIPServer:Label.JoinGameLink")} value={cancelled ? "" : link} onFocus={e => e.target.select()} />
					</div>
				</div>
			</div>

			<div className="private-server-modal-holder">
				{modal && modal.kind === "name" && (
					<Modal title={T("Feature.VIPServer:Heading.ChangePrivateServerName")} className="modal-window" onClose={close} footer={(
						<div className="modal-buttons">
							<button type="button" className="btn-primary-md modal-button" disabled={busy || !modal.value.trim() || modal.value.trim().length > 50}
								onClick={async () => { if (await patch("/v1/vip-servers/" + id, { name: modal.value.trim() }, T("Feature.VIPServer:Label.ChangeNameSuccess"), T("Feature.VIPServer:Label.ChangeNameError"))) close(); }}>{T("Feature.VIPServer:Action.ChangeName")}</button>
							<button type="button" className="btn-control-md modal-button" onClick={close}>{T("Common.VisitGame:Label.Cancel")}</button>
						</div>
					)}>
						<input className="form-control input-field" maxLength={50} placeholder={T("Feature.VIPServer:Label.ChangePrivateServerNamePlaceholder")} value={modal.value} autoFocus
							onChange={e => { const v = e.target.value; setModal(m => ({ ...m, value: v })); }} />
					</Modal>
				)}
				{modal && modal.kind === "add" && (
					<Modal title={T("Rophix.Games:Label.AddPlayers")} className="modal-window" onClose={close} footer={(
						<div className="modal-buttons">
							<button type="button" className="btn-primary-md modal-button" disabled={busy} onClick={addPlayers}>{T("Feature.VIPServer:Action.Add")}</button>
							<button type="button" className="btn-control-md modal-button" onClick={close}>{T("Common.VisitGame:Label.Cancel")}</button>
						</div>
					)}>
						<input className="form-control input-field" placeholder={T("Rophix.Games:Label.SearchForPlayers")} value={modal.value} autoFocus
							onChange={e => { const v = e.target.value; setModal(m => ({ ...m, value: v, error: null })); }} onKeyDown={e => { if (e.key === "Enter") addPlayers(); }} />
						{modal.error && <p className="text-error form-control-label">{modal.error}</p>}
					</Modal>
				)}
				{modal && modal.kind === "remove" && (
					<Modal title={T("Rophix.Games:Label.RemovePlayer")} className="modal-window" onClose={close} footer={(
						<div className="modal-buttons">
							<button type="button" className="btn-primary-md modal-button" disabled={busy}
								onClick={async () => { if (await patch("/v1/vip-servers/" + id + "/permissions", { usersToRemove: [modal.user.id] }, T("Rophix.Games:Label.SuccessfullyRemovedPlayerFromServerMembers"), T("Rophix.Games:Label.UnableToRemovePlayerFromServer"))) close(); }}>{T("Feature.VIPServer:Action.Remove")}</button>
							<button type="button" className="btn-control-md modal-button" onClick={close}>{T("Common.VisitGame:Label.Cancel")}</button>
						</div>
					)}>
						<div className="modal-message">{T("Feature.VIPServer:Label.RemovePlayerPrivateServerBodyMessage", { name: modal.user.displayName })}</div>
					</Modal>
				)}
				{modal && modal.kind === "cancel" && (
					<Modal title={T("Feature.VIPServer:Action.CancelPayments")} className="modal-window" onClose={close} footer={(
						<div className="modal-buttons">
							<button type="button" className="btn-primary-md modal-button" disabled={busy}
								onClick={async () => { if (await patch("/v1/vip-servers/" + id + "/subscription", { active: false }, T("Feature.VIPServer:Label.ChangeSubscriptionStatusSuccess"), T("Feature.VIPServer:Label.ChangeSubscriptionStatusError"))) close(); }}>{T("Feature.VIPServer:Action.CancelPayments")}</button>
							<button type="button" className="btn-control-md modal-button" onClick={close}>{T("Feature.VIPServer:Action.GoBack")}</button>
						</div>
					)}>
						<div className="modal-message">
							{T("Rophix.Games:Description.CancelSubscription", { name: <span className="font-bold">{s.game.name}</span>, date: longDate(s.subscription.expirationDate) })}
						</div>
					</Modal>
				)}
				{modal && modal.kind === "renew" && (
					<Modal title={T("Feature.PrivateServers:Label.RenewPrivateServer")} className="modal-window" onClose={close} footer={(
						<div className="modal-buttons">
							<button type="button" className="btn-primary-md modal-button" disabled={busy}
								onClick={async () => { if (await patch("/v1/vip-servers/" + id + "/subscription", { active: true, price: s.subscription.price }, T("Feature.VIPServer:Label.ChangeSubscriptionStatusSuccess"), T("Feature.VIPServer:Label.ChangeSubscriptionStatusError"))) close(); }}>{T("Feature.ServerList:Label.ServerListRenew")}</button>
							<button type="button" className="btn-control-md modal-button" onClick={close}>{T("Common.VisitGame:Label.Cancel")}</button>
						</div>
					)}>
						<div className="modal-message">
							{T("Rophix.Games:Description.RenewSubscription", { name: <span className="font-bold">{s.game.name}</span> })}
							<br /><br />
							{T("Feature.PrivateServers:Label.StartRenewingPrivateServerPrice", { price: <Robux n={s.subscription.price} /> })}
						</div>
					</Modal>
				)}
			</div>
		</div>
	);
}
