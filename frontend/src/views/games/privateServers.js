import React, { useCallback, useEffect, useRef, useState } from "react";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Modal from "../../components/common/modal";
import Thumb from "../../components/common/thumb";

import { T } from "../../i18n";
const ABOUT = T("Rophix.Games:Description.PrivateServersAbout");
const FOOTER = T("Feature.PrivateServers:Description.RecurringSubscriptionRenewal");

function Robux({ n }) {
	return n > 0
		? <span><span className="icon-robux-16x16" /><span className="text-robux">{Number(n).toLocaleString()}</span></span>
		: <span className="text-robux text-free">{T("Feature.VIPServer:Label.Free")}</span>;
}

export const configureUrl = id => "/private-server/configure?privateServerId=" + id;

export function usePrivateServers(placeId) {
	const { apiUrl } = useConfigStore();
	const { user } = useAuthStore();
	const [data, setData] = useState(null);
	const load = useCallback(() => {
		if (!user) { setData({ data: [], gameAllowsPrivateServers: false, price: 0, guest: true }); return; }
		apiCall(apiUrl("games", "/v1/games/" + placeId + "/private-servers")).then(setData).catch(() => setData({ data: [], gameAllowsPrivateServers: false, price: 0 }));
	}, [placeId, user && user.id]);
	useEffect(() => { load(); }, [load]);
	return [data, load];
}

export function usePrivateServerPurchase(game, price, onCreated) {
	const { apiUrl } = useConfigStore();
	const { user, refresh } = useAuthStore();
	const [modal, setModal] = useState(null);
	const [busy, setBusy] = useState(false);
	const balance = user ? user.robux || 0 : 0;
	const seller = game ? game.creator.name : "";

	function open(playable, flash) {
		if (!user) { window.location.href = "/login?returnUrl=" + encodeURIComponent(window.location.pathname); return; }
		if (!playable) { flash(T("Rophix.Games:Label.YouCanTPlayThisGame"), "warning"); return; }
		setModal({ kind: price > balance ? "funds" : "confirm" });
	}

	async function buy() {
		setBusy(true);
		try {
			const r = await apiCall(apiUrl("games", "/v1/games/vip-servers/" + game.id), { method: "POST", body: JSON.stringify({ name: game.name.slice(0, 50), expectedPrice: price }) });
			setModal({ kind: "done", id: r.vipServerId });
			if (refresh) refresh();
			onCreated();
		} catch (e) {
			setModal({ kind: "error", text: (e && e.message) || T("Feature.VIPServer:Message.InternalErrorPurchaseError") });
		}
		setBusy(false);
	}

	const close = () => setModal(null);
	const free = price === 0;
	const thumb = game && (
		<div className="img-container modal-image-container">
			<Thumb kind="gameicon" id={game.id} size="150x150" alt="" className="modal-thumb" />
		</div>
	);
	const name = game && <span className="font-bold">{game.name}</span>;
	const ui = !modal ? null : modal.kind === "confirm" ? (
		<Modal title={free ? T("Purchasing.PurchaseDialog:Heading.GetItem") : T("Feature.Chat:Heading.BuyItem")} className="modal-window" onClose={close} footer={(
			<>
				<div className="modal-buttons">
					<button type="button" className="btn-primary-md modal-button" disabled={busy} onClick={buy}>{free ? T("Purchasing.PurchaseDialog:Action.GetNow") : T("Purchasing.PurchaseDialog:Action.BuyNow")}</button>
					<button type="button" className="btn-control-md modal-button" onClick={close}>{T("Common.VisitGame:Label.Cancel")}</button>
				</div>
				<div className="text-footer">
					{T("Feature.Groups:Message.TransactionBalance")} <span className="icon-robux-16x16" /><span className="text-robux">{(balance - price).toLocaleString()}</span>.{free ? "" : " " + FOOTER}
				</div>
			</>
		)}>
			<div className="modal-message">
				{free
					? T("Purchasing.PurchaseDialog:Message.PromptGetFree", { assetType: T("Feature.PrivateServers:Label.PrivateServer"), assetName: name, seller: seller, freeText: x => <span className="text-robux">{x}</span> })
					: T("Purchasing.PurchaseDialog:Message.PromptBuy", { assetType: T("Feature.PrivateServers:Label.PrivateServer"), assetName: name, seller: seller, robux: <Robux n={price} /> })}
			</div>
			{thumb}
		</Modal>
	) : modal.kind === "funds" ? (
		<Modal title={T("Purchasing.PurchaseDialog:Heading.InsufficientFunds")} className="modal-window" onClose={close} footer={(
			<div className="modal-buttons">
				<a className="btn-primary-md modal-button" href="/upgrades/robux">{T("CommonUI.Controls:Action.BuyRobux")}</a>
				<button type="button" className="btn-control-md modal-button" onClick={close}>{T("Common.VisitGame:Label.Cancel")}</button>
			</div>
		)}>
			<div className="modal-message">{T("Purchasing.PurchaseDialog:Message.InsufficientFunds", { robux: <Robux n={Math.max(0, price - balance)} /> })}</div>
			<div className="img-container modal-image-container"><span className="money-stack-icon" /></div>
		</Modal>
	) : modal.kind === "done" ? (
		<Modal title={T("Purchasing.PurchaseDialog:Heading.PurchaseComplete")} className="modal-window" onClose={close} footer={(
			<div className="modal-buttons">
				<a className="btn-primary-md modal-button" href={configureUrl(modal.id)}>{T("Feature.ServerList:Action.ConfigureServer")}</a>
				<button type="button" className="btn-control-md modal-button" onClick={close}>{T("CommonUI.Controls:Action.Continue")}</button>
			</div>
		)}>
			<div className="modal-message">
				{T(free ? "Purchasing.PurchaseDialog:Message.SuccessfullyAcquired" : "Purchasing.PurchaseDialog:Message.SuccessfullyBought", { assetType: T("Feature.PrivateServers:Label.PrivateServer"), assetName: name, seller: seller, robux: <Robux n={price} /> })}
			</div>
			{thumb}
		</Modal>
	) : (
		<Modal title={T("Purchasing.PurchaseDialog:Heading.ErrorOccured")} className="modal-window" onClose={close} footer={(
			<div className="modal-buttons">
				<button type="button" className="btn-control-md modal-button" onClick={close}>{T("Feature.PrivateServers:Label.VIPServerGameJoinErrorAcknowledgement")}</button>
			</div>
		)}>
			<div className="modal-message">{modal.text}</div>
		</Modal>
	);
	return [open, ui];
}

function CreateBanner({ price, onCreate, serversTab }) {
	return (
		<div className="create-server-banner section-content remove-panel">
			<div className="create-server-banner-text text">
				<span className="play-with-others-text">
					{T("Rophix.Games:Label.PlayThisGameWithFriendsAnd")}
					{!serversTab && <><br />{T("Rophix.Games:Label.SeeAllYourPrivateServersIn")} <a className="text-link" href={window.location.pathname + "#game-instances"}>{T("Feature.GameDetails:Label.Servers")}</a> {T("Rophix.Games:Label.Tab")}</>}
				</span>
			</div>
			<div className="rbx-private-server-create">
				<span className="private-server-price">{T("Rophix.Develop:Label.Price")} <Robux n={price} /></span>
				<button type="button" className="btn-more rbx-private-server-create-button btn-secondary-md btn-min-width" onClick={onCreate}>{T("Feature.PrivateServers:Action.CreatePrivateServer")}</button>
			</div>
		</div>
	);
}

export function PrivateServersBanner({ enabled, price, onCreate }) {
	if (!enabled) {
		return (
			<div id="rbx-private-servers" className="section">
				<div className="container-header"><h3>{T("Feature.PrivateServers:Heading.PrivateServers")}</h3></div>
				<div className="rbx-private-server-item-container">
					<p className="section-content-off">{T("Rophix.Games:Label.ThisGameDoesNotSupportPrivate")}</p>
				</div>
			</div>
		);
	}
	return (
		<div id="rbx-private-servers" className="stack">
			<div className="container-header">
				<h3>{T("Feature.PrivateServers:Heading.PrivateServers")}</h3>
				<span className="tooltip-container" title={ABOUT}><span className="icon-moreinfo" /></span>
			</div>
			<CreateBanner price={price} onCreate={onCreate} />
			<div className="section tab-server-only" />
		</div>
	);
}

const MAX_ROWS = 10;
const SLOW_FPS = 15; // data-slow-game-fps-threshold
const playerCount = (n, max) => T("Feature.ServerList:Label.CurrentPlayerCount", { currentPlayers: n, maximumAllowedPlayers: max });

function ServerMenu({ items }) {
	const [open, setOpen] = useState(false);
	const ref = useRef(null);
	useEffect(() => {
		if (!open) return undefined;
		const hide = e => { if (ref.current && !ref.current.contains(e.target)) setOpen(false); };
		document.addEventListener("click", hide);
		return () => document.removeEventListener("click", hide);
	}, [open]);
	return (
		<span ref={ref} style={{ position: "relative", display: "inline-block" }}>
			<a className="rbx-menu-item" onClick={() => setOpen(!open)}><span className="icon-more" /></a>
			{open && (
				<div className="popover bottom" style={{ display: "block", right: 0, left: "auto", top: 24 }}>
					<div className="popover-content">
						<ul className="dropdown-menu" role="menu">
							{items.map(([label, cls, act]) => (
								<li key={label}><a href="#" className={cls} onClick={e => { e.preventDefault(); setOpen(false); act(); }}>{label}</a></li>
							))}
						</ul>
					</div>
				</div>
			)}
		</span>
	);
}

function Players({ list, className }) {
	return (
		<div className={"section-right " + className}>
			{list.map(p => (
				<span key={p.id} className="avatar avatar-headshot-sm player-avatar">
					<a className="avatar-card-link" href={"/users/" + p.id + "/profile"} title={p.name}>
						<Thumb kind="headshot" id={p.id} size="48x48" alt="" className="avatar-card-image" />
					</a>
				</span>
			))}
		</div>
	);
}

const playersOf = s => s.players && s.players.length ? s.players : (s.playerIds || []).map(id => ({ id, name: "" }));
const isSlow = s => s.fps > 0 && s.fps < SLOW_FPS;

function GameServerItem({ base, s, friends, canShutdown, onShutdown, onJoin }) {
	const fr = friends ? (s.players || []).filter(p => (s.friendIds || []).indexOf(p.id) >= 0) : [];
	return (
		<li className={"stack-row " + base + "-item"} data-gameid={s.id}>
			<div className="section-header">
				<div className={"link-menu " + base + "-menu"}>
					{canShutdown && <ServerMenu items={[[T("Feature.ServerList:Label.ShutDownServer"), base + "-shutdown", () => onShutdown(s.id)]]} />}
				</div>
			</div>
			<div className={"section-left " + base + "-details"}>
				<div className={"text-info rbx-game-status " + base + "-status"}>
					{playerCount(s.playing, s.maxPlayers)}
					{fr.length > 0 && <div title={fr.map(p => p.name).join(", ")}>{T("Rophix.Games:Label.FriendCount", { count: fr.length })}</div>}
				</div>
				<div className={base + "-alert" + (isSlow(s) ? "" : " hidden")}><span className="icon-remove" />{T("Rophix.Games:Label.SlowGame")}</div>
				<a className={"btn-full-width btn-control-xs " + base + "-join"} href="#" onClick={e => { e.preventDefault(); onJoin({ gameId: s.id }); }}>{T("Feature.ServerList:Label.ServerListJoin")}</a>
			</div>
			<Players list={playersOf(s)} className={base + "-players"} />
		</li>
	);
}

function GameServerSection({ id, title, base, footer, rows, more, onMore, ...item }) {
	const empty = rows && rows.length === 0;
	return (
		<div id={id} className="stack">
			<div className="container-header"><h3>{title}</h3></div>
			<ul id={base + "-item-container"} className={"section " + base + "-item-container stack-list" + (empty ? " section-content-off" : "")}>
				{rows === null && <span className="spinner spinner-default" />}
				{rows && rows.map(s => <GameServerItem key={s.id} base={base} s={s} {...item} />)}
				{empty && <p className="no-servers-message">{T("Feature.ServerList:Label.NoServersFound")}</p>}
			</ul>
			<div className={footer}>
				{onMore && <button type="button" className={"btn-control-sm btn-full-width rbx-running-games-load-more" + (more ? "" : " hidden")} onClick={onMore}>{T("Feature.ServerList:Action.LoadMore")}</button>}
			</div>
		</div>
	);
}

const STATUS = { Active: 1, Inactive: 2, Canceled: 3 };

function PrivateServerItem({ s, onJoin, onShutdown, onRenew }) {
	const status = s.cancelReason !== 0 ? STATUS.Canceled : s.active ? STATUS.Active : STATUS.Inactive;
	const insufficient = s.isOwner && s.cancelReason === 2;
	const inactive = s.isOwner && status === STATUS.Inactive;
	const profile = "/users/" + s.owner.id + "/profile";
	return (
		<li className={"stack-row rbx-private-server-item" + (insufficient ? " rbx-private-server-cancelled-insufficient-funds text-info" : "") + (inactive ? " rbx-private-server-inactive" : "")}
			data-server-id={s.vipServerId} data-does-belong-to-user={s.isOwner ? "true" : "false"}>
			<div className="stack-header">
				<span className="font-bold">{s.name}</span>
				<div className="link-menu rbx-private-server-menu">
					{s.isOwner && <ServerMenu items={[
						[T("Feature.ServerList:Action.ConfigureServer"), "rbx-private-server-configure", () => { window.location.href = configureUrl(s.vipServerId); }],
						[T("Feature.ServerList:Label.ShutDownServer"), "rbx-private-server-shutdown", () => onShutdown(s)],
					]} />}
				</div>
			</div>
			<div className="section-left rbx-private-server-details">
				<div className="rbx-private-owner">
					<a className="avatar avatar-card-fullbody owner-avatar" href={profile} title={s.owner.name}>
						<Thumb kind="avatar" id={s.owner.id} size="100x100" alt="" className="avatar-card-image" />
					</a>
					<a href={profile} className="text-name">{s.owner.name}</a>
				</div>
				<div className="text-info rbx-game-status rbx-private-server-status">{playerCount(s.playing || 0, s.maxPlayers)}</div>
				<div className={"rbx-private-server-alert" + (isSlow(s) ? "" : " hidden")}><span className="icon-remove" />{T("Rophix.Games:Label.SlowGame")}</div>
				<div className={"rbx-private-server-subscription-alert text-alert" + (s.isOwner && s.price > 0 && !s.subscriptionActive ? "" : " hidden")}>
					<span className="icon-remove" /><span className="rbx-private-server-subscription-alert-text">{T("Feature.ServerList:Label.PaymentCancelled")}</span>
				</div>
				<div className={"rbx-private-server-insufficient-funds" + (insufficient ? "" : " hidden")}>
					<span className="icon-remove" />{T("Feature.ServerList:Label.InsufficientFunds")}
				</div>
				<div className={"rbx-private-server-inactive" + (inactive ? "" : " hidden")}><span className="icon-remove" />{T("Feature.ServerList:Label.Inactive")}</div>
				<a className={"btn-full-width btn-control-xs rbx-private-server-renew" + (s.canRenew ? "" : " hidden")} href="#" onClick={e => { e.preventDefault(); onRenew(s); }}>{T("Feature.ServerList:Label.ServerListRenew")}</a>
				{status === STATUS.Active && s.accessCode && (
					<a className="btn-full-width btn-control-xs rbx-private-server-join" href="#" onClick={e => { e.preventDefault(); onJoin({ accessCode: s.accessCode }); }}>{T("Feature.ServerList:Label.ServerListJoin")}</a>
				)}
			</div>
			<Players list={playersOf(s)} className="rbx-private-server-players" />
		</li>
	);
}

export function ServersTab({ game, placeId, active, servers, reloadServers, onJoin, onCreate, canManage, flash, refreshKey }) {
	const { apiUrl } = useConfigStore();
	const { refresh: refreshUser } = useAuthStore();
	const [friendRows, setFriendRows] = useState(null);
	const [rows, setRows] = useState(null);
	const [cursor, setCursor] = useState(null);
	const [loaded, setLoaded] = useState(false);
	const [renew, setRenew] = useState(null);
	const [busy, setBusy] = useState(false);
	const list = (type, c) => apiCall(apiUrl("games", "/v1/games/" + placeId + "/servers/" + type + "?sortOrder=Desc&limit=" + MAX_ROWS + (c ? "&cursor=" + c : "")));

	const loadFriends = () => list("Friend").then(r => setFriendRows((r && r.data) || [])).catch(() => setFriendRows([]));
	const loadAll = () => list("Public").then(r => { setRows((r && r.data) || []); setCursor(r && r.nextPageCursor); })
		.catch(() => { setRows([]); setCursor(null); });
	const refreshAll = () => { loadFriends(); loadAll(); reloadServers(); };
	useEffect(() => { if (active && !loaded) { setLoaded(true); loadFriends(); loadAll(); } }, [active]);
	useEffect(() => { if (refreshKey && loaded) { loadFriends(); loadAll(); } }, [refreshKey]);

	function loadMore() {
		list("Public", cursor).then(r => {
			setRows(old => (old || []).concat((r && r.data) || []));
			setCursor(r && r.nextPageCursor);
		}).catch(() => setCursor(null));
	}

	function shutdown(id) {
		setRows(old => old && old.filter(s => s.id !== id));
		setFriendRows(old => old && old.filter(s => s.id !== id));
		apiCall(apiUrl("games", "/v1/games/servers/" + id + "/shutdown"), { method: "POST" }).catch(() => {});
	}
	function shutdownPrivate(s) {
		apiCall(apiUrl("games", "/v1/vip-servers/" + s.vipServerId + "/shutdown"), { method: "POST" }).then(reloadServers, reloadServers);
	}

	async function doRenew() {
		setBusy(true);
		try {
			await apiCall(apiUrl("games", "/v1/vip-servers/" + renew.vipServerId + "/subscription"), { method: "PATCH", body: JSON.stringify({ active: true, price: renew.price }) });
			if (refreshUser) refreshUser();
			window.location.href = configureUrl(renew.vipServerId);
		} catch (e) {
			setRenew(null);
			setBusy(false);
			flash((e && e.message) || T("Feature.VIPServer:Label.ChangeSubscriptionStatusError"), "warning");
		}
	}

	const friendIds = (friendRows || []).map(s => s.id);
	const others = rows && rows.filter(s => friendIds.indexOf(s.id) < 0);
	const priv = (servers && servers.data) || [];
	const showPrivate = servers && (servers.gameAllowsPrivateServers || priv.length > 0);
	const item = { onJoin, canShutdown: canManage, onShutdown: shutdown };
	return (
		<>
			{showPrivate && (
				<div id="rbx-private-servers" className="stack">
					<div className="container-header">
						<h3>{T("Feature.PrivateServers:Heading.PrivateServers")}</h3>
						<span className="tooltip-container" title={ABOUT}><span className="icon-moreinfo" /></span>
						<span className="btn-fixed-width btn-control-xs btn-more rbx-refresh refresh-link-icon" onClick={refreshAll}>{T("Feature.PrivateServers:Action.Refresh")}</span>
					</div>
					{servers.gameAllowsPrivateServers && <CreateBanner price={servers.price} onCreate={onCreate} serversTab />}
					<div className="section tab-server-only">
						<ul className="rbx-private-server-item-container stack-list">
							{priv.map(s => <PrivateServerItem key={s.vipServerId} s={s} onJoin={onJoin} onShutdown={shutdownPrivate} onRenew={setRenew} />)}
							{priv.length === 0 && <p className="section-content-off">{T("Feature.ServerList:Label.NoPrivateServers")}</p>}
						</ul>
						<div className="rbx-private-servers-footer" />
					</div>
				</div>
			)}
			<GameServerSection id="rbx-friends-running-games" title={T("Feature.ServerList:Heading.ServersMyFriendsAreIn")} base="rbx-friends-game-server" footer="rbx-friends-running-games-footer" rows={friendRows} friends {...item} />
			<GameServerSection id="rbx-running-games" title={T("Feature.ServerList:Heading.OtherServers")} base="rbx-game-server" footer="rbx-running-games-footer" rows={others} more={!!cursor} onMore={loadMore} {...item} />
			{renew && (
				<Modal title={T("Feature.PrivateServers:Label.RenewPrivateServer")} className="modal-window" onClose={() => setRenew(null)} footer={(
					<div className="modal-buttons">
						<button type="button" className="btn-primary-md modal-button" disabled={busy} onClick={doRenew}>{T("Feature.ServerList:Label.ServerListRenew")}</button>
						<button type="button" className="btn-control-md modal-button" onClick={() => setRenew(null)}>{T("Common.VisitGame:Label.Cancel")}</button>
					</div>
				)}>
					<div className="modal-message">
						{T("Feature.PrivateServers:Label.ConfirmEnableFuturePayments", { placeName: game.name, creatorName: game.creator.name })}
						<br /><br />
						{T("Feature.PrivateServers:Label.StartRenewingPrivateServerPrice", { price: <Robux n={renew.price} /> })}
					</div>
				</Modal>
			)}
		</>
	);
}
