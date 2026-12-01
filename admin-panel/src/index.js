import React, { useEffect, useState } from "react";
import { createRoot } from "react-dom/client";
import { api } from "./api";
import { t, pickLocale, loadLocale, setClock } from "./i18n";
import { FlashProvider, MeCtx, useMe } from "./components/ui";
import { applyTheme, defaultTheme } from "./theme";
import MfaGate from "./components/mfa";
import Watermark from "./components/watermark";
import Dashboard from "./views/dashboard";
import Stats from "./views/stats";
import Users, { UserDetail, Punishments, DiscordAccounts, DiscordDetail } from "./views/users";
import Review, { Ads } from "./views/review";
import Catalog, { ItemEdit, Bundles, BundleDetail, BundleNew } from "./views/catalog";
import Assets, { AssetDetail, Upload } from "./views/assets";
import Import from "./views/import";
import Scraper from "./views/scraper";
import { News, TextFilter } from "./views/content";
import Games, { GameDetail, Servers } from "./views/games";
import Groups, { GroupDetail } from "./views/groups";
import ServerLogs, { ServerLog } from "./views/serverlogs";
import Economy from "./views/economy";
import GiftCards from "./views/giftcards";
import Gifts from "./views/gifts";
import StarCodes, { Subscriptions } from "./views/starcodes";
import Reports from "./views/reports";
import { PromoCodes, ToyCodes } from "./views/codes";
import { Flags, FlagFile, SiteFlags, Deploy } from "./views/client";
import { Services, Logs, Rendering } from "./views/system";
import { Admins, Roles, Audit } from "./views/access";
import Settings from "./views/settings";
import WatermarkDecode from "./views/watermark";
import "./styles/base.css";
import "./styles/winaero.css";
import "./styles/roblox.css";
import "./styles/metro.css";

// any = one of these permissions shows the link
const NAV = [
	{ group: "General", links: [
		{ key: "dashboard", label: "Dashboard", any: ["dashboard.view"] },
		{ key: "stats", label: "Statistics", any: ["stats.view"] },
	] },
	{ group: "Users", links: [
		{ key: "users", label: "User search", any: ["users.view"] },
		{ key: "punishments", label: "Moderation log", any: ["users.view"] },
		{ key: "discord", label: "Discord accounts", any: ["users.view"] },
	] },
	{ group: "Moderation", links: [
		{ key: "reports", label: "Abuse reports", any: ["moderation.reports"] },
		{ key: "review", label: "Asset review", any: ["moderation.assets"] },
		{ key: "ads", label: "User ads", any: ["ads.moderate"] },
		{ key: "textfilter", label: "Chat filter", any: ["textfilter.edit"] },
	] },
	{ group: "Catalog", links: [
		{ key: "catalog", label: "Listings", any: ["catalog.view"] },
		{ key: "bundles", label: "Bundles", any: ["catalog.view"] },
		{ key: "gifts", label: "Gifts", any: ["catalog.view", "catalog.edit"] },
	] },
	{ group: "Content", links: [
		{ key: "assets", label: "Assets", any: ["assets.view"] },
		{ key: "assets/upload", label: "Upload", any: ["assets.upload"] },
		{ key: "import", label: "Roblox import", any: ["assets.import", "users.import", "games.import"] },
		{ key: "scraper", label: "Roblox scraper", any: ["catalog.scrape"] },
		{ key: "news", label: "News", any: ["news.post"] },
	] },
	{ group: "Games", links: [
		{ key: "games", label: "Games", any: ["games.view"] },
		{ key: "servers", label: "Game servers", any: ["servers.view"] },
		{ key: "serverlogs", label: "Server logs", any: ["system.logs"] },
	] },
	{ group: "Groups", links: [
		{ key: "groups", label: "Groups", any: ["groups.view"] },
	] },
	{ group: "Economy", links: [
		{ key: "economy/transactions", label: "Transactions", any: ["economy.view"] },
		{ key: "economy/trades", label: "Trades", any: ["economy.view"] },
		{ key: "economy/resale", label: "Resale", any: ["economy.view"] },
	] },
	{ group: "Payments", links: [
		{ key: "giftcards", label: "Gift cards", any: ["giftcards.view"] },
		{ key: "starcodes", label: "Star codes", any: ["starcodes.view"] },
		{ key: "promocodes", label: "Promo codes", any: ["promocodes.view"] },
		{ key: "toycodes", label: "Toy codes", any: ["toycodes.view"] },
		{ key: "subscriptions", label: "Premium", any: ["economy.view"] },
	] },
	{ group: "Client", links: [
		{ key: "siteflags", label: "Site flags", any: ["flags.view", "siteflags.edit"] },
		{ key: "flags", label: "Client flags", any: ["flags.view"] },
		{ key: "deploy", label: "Deployments", any: ["deploy.view"] },
	] },
	{ group: "System", links: [
		{ key: "system", label: "Services", any: ["system.view"] },
		{ key: "logs", label: "Logs", any: ["system.logs"] },
		{ key: "rendering", label: "Rendering", any: ["system.view", "thumbnails.manage"] },
	] },
	{ group: "Access", links: [
		{ key: "admins", label: "Admins", any: ["admins.manage"] },
		{ key: "roles", label: "Roles", any: ["admins.manage"] },
		{ key: "audit", label: "Audit log", any: ["audit.view"] },
		{ key: "watermark", label: "Watermark", any: ["audit.view"] },
		{ key: "settings", label: "Settings", any: [] },
	] },
];

const NAV_GROUP = {
	General: "General", Users: "Users", Moderation: "Moderation", Catalog: "Catalog", Content: "Content", Games: "Games",
	Groups: "Groups", Economy: "Economy", Payments: "Payments", Client: "Client", System: "System", Access: "Access"
};

function readRoute() {
	const raw = (window.location.hash || "").replace(/^#!?\/?/, "");
	const [p, qs] = raw.split("?");
	return { parts: p.split("/").filter(Boolean).map(decodeURIComponent), q: new URLSearchParams(qs || ""), raw: p };
}

function useRoute() {
	const [r, setR] = useState(readRoute);
	useEffect(() => {
		const on = () => { setR(readRoute()); const c = document.querySelector(".content"); if (c) c.scrollTop = 0; window.scrollTo(0, 0); };
		window.addEventListener("hashchange", on);
		return () => window.removeEventListener("hashchange", on);
	}, []);
	return r;
}

function Lookup() {
	const [kind, setKind] = useState("user");
	const [v, setV] = useState("");
	const kinds = [
		{ k: "user", label: t("Users"), go: s => (/^\d+$/.test(s) ? "users/" + s : "users?q=" + encodeURIComponent(s)) },
		{ k: "discord", label: t("Discord"), go: s => (/^\d{15,20}$/.test(s) ? "discord/" + s : "discord?q=" + encodeURIComponent(s.replace(/^@/, ""))) },
		{ k: "item", label: t("Catalog"), go: s => (/^\d+$/.test(s) ? "catalog/" + s : "catalog?q=" + encodeURIComponent(s)) },
		{ k: "asset", label: t("Assets"), go: s => (/^\d+$/.test(s) ? "assets/" + s : "assets?q=" + encodeURIComponent(s)) },
		{ k: "game", label: t("Games"), go: s => "games?q=" + encodeURIComponent(s) },
		{ k: "group", label: t("Groups"), go: s => (/^\d+$/.test(s) ? "groups/" + s : "groups?q=" + encodeURIComponent(s)) },
	];
	function go(e) {
		e.preventDefault();
		const s = v.trim();
		if (!s) return;
		window.location.hash = kinds.find(x => x.k === kind).go(s);
		setV("");
	}
	return (
		<form className="lookup" role="search" onSubmit={go}>
			<select className="lookup-kind" value={kind} onChange={e => setKind(e.target.value)} aria-label={t("Search in")}>
				{kinds.map(x => <option key={x.k} value={x.k}>{x.label}</option>)}
			</select>
			<input className="lookup-input" value={v} onChange={e => setV(e.target.value)} placeholder={t("Id or name")} aria-label={t("Id or name")} />
			<button type="submit" className="lookup-go" aria-label={t("Search")} title={t("Search")} />
		</form>
	);
}

function loadCollapsed() {
	try { return JSON.parse(localStorage.getItem("admin-nav-collapsed") || "[]"); } catch (e) { return []; }
}

function SideNav({ activeKey, nav }) {
	const [closed, setClosed] = useState(loadCollapsed);
	function toggle(g) {
		setClosed(c => {
			const n = c.includes(g) ? c.filter(x => x !== g) : c.concat([g]);
			try { localStorage.setItem("admin-nav-collapsed", JSON.stringify(n)); } catch (e) { /* private mode */ }
			return n;
		});
	}
	return (
		<nav className="sidenav" aria-label={t("Sections")}>
			{nav.map(g => {
				const open = !closed.includes(g.group);
				return (
					<div key={g.group} className={"nav-group" + (open ? " open" : "")}>
						<button type="button" className="nav-title" aria-expanded={open} onClick={() => toggle(g.group)}>{t(NAV_GROUP[g.group])}</button>
						{open && (
							<ul>
								{g.links.map(l => (
									<li key={l.key}><a href={"#" + l.key} className={l.key === activeKey ? "active" : ""} aria-current={l.key === activeKey ? "page" : undefined}>{t(l.label)}</a></li>
								))}
							</ul>
						)}
					</div>
				);
			})}
		</nav>
	);
}

function View({ route, home }) {
	const [a, b, c] = route.parts;
	const q = route.q;
	const key = route.raw + "?" + q.toString();
	switch (a) {
		case "dashboard": return <Dashboard />;
		case "stats": return <Stats />;
		case "users": return b ? <UserDetail key={b} id={b} tab={c} /> : <Users key={key} q={q} />;
		case "punishments": return <Punishments key={key} q={q} />;
		case "discord": return b ? <DiscordDetail key={b} id={b} /> : <DiscordAccounts key={key} q={q} />;
		case "reports": return <Reports key={key} q={q} />;
		case "review": return <Review key={key} q={q} />;
		case "ads": return <Ads />;
		case "textfilter": return <TextFilter />;
		case "catalog": return b ? <ItemEdit key={b} id={b} /> : <Catalog key={key} q={q} />;
		case "bundles":
			if (b === "new") return <BundleNew />;
			return b ? <BundleDetail key={b} id={b} /> : <Bundles key={key} q={q} />;
		case "assets":
			if (b === "upload") return <Upload />;
			return b ? <AssetDetail key={b} id={b} /> : <Assets key={key} q={q} />;
		case "gifts": return <Gifts />;
		case "import": return <Import />;
		case "scraper": return <Scraper />;
		case "news": return <News />;
		case "games": return b ? <GameDetail key={b} id={b} tab={c} /> : <Games key={key} q={q} />;
		case "servers": return <Servers />;
		case "serverlogs": return b ? <ServerLog key={b} name={b} /> : <ServerLogs key={key} q={q} />;
		case "groups": return b ? <GroupDetail key={b} id={b} tab={c} /> : <Groups key={key} q={q} />;
		case "economy": return <Economy key={key} tab={b || "transactions"} q={q} />;
		case "giftcards": return <GiftCards key={key} q={q} />;
		case "starcodes": return <StarCodes key={key} q={q} />;
		case "promocodes": return <PromoCodes key={key} q={q} />;
		case "toycodes": return <ToyCodes key={key} q={q} batchId={b} />;
		case "subscriptions": return <Subscriptions key={key} q={q} />;
		case "flags": return b ? <FlagFile key={b} file={b} /> : <Flags />;
		case "siteflags": return <SiteFlags />;
		case "deploy": return <Deploy />;
		case "system": return <Services />;
		case "logs": return <Logs key={b || ""} name={b} />;
		case "rendering": return <Rendering />;
		case "admins": return <Admins />;
		case "roles": return <Roles />;
		case "audit": return <Audit key={key} q={q} />;
		case "settings": return <Settings />;
		case "watermark": return <WatermarkDecode />;
		default:
			window.location.replace("#" + home);
			return null;
	}
}

function Shell({ setMe }) {
	const me = useMe();
	const route = useRoute();
	const nav = NAV.map(g => ({ ...g, links: g.links.filter(l => !l.any.length || l.any.some(p => me.permissions.includes(p))) })).filter(g => g.links.length);
	const all = nav.flatMap(g => g.links);
	const home = all.length ? all[0].key : "settings";
	const two = route.parts.slice(0, 2).join("/");
	const activeKey = all.some(l => l.key === two) ? two : route.parts[0] || home;
	const [navOpen, setNavOpen] = useState(false);
	useEffect(() => setNavOpen(false), [route.raw]);

	return (
		<div className={"app" + (navOpen ? " nav-open" : "")}>
			<header className="topbar">
				<button type="button" className="nav-toggle" aria-label={t("Sections")} aria-expanded={navOpen} onClick={() => setNavOpen(v => !v)} />
				<Lookup />
				<div className="topbar-right">
					<a className="topbar-user" href={"#users/" + me.id}>{me.name}</a>
					{me.role && <span className="topbar-role">{t(me.role)}</span>}
					<a className="topbar-link topbar-site" href="https://www.rophix.lol/home" target="_blank" rel="noreferrer">{t("Website")}</a>
					<a className="topbar-link topbar-settings" href="#settings">{t("Settings")}</a>
					<button type="button" className="topbar-link link-btn" onClick={() => api("/mfa/logout", { method: "POST" }).finally(() => window.location.reload())}>{t("Lock")}</button>
				</div>
			</header>
			<div className="frame">
				<SideNav activeKey={activeKey} nav={nav} />
				<main className="content" id="content">
					<View route={route} home={home} />
				</main>
			</div>
		</div>
	);
}

function Denied({ err }) {
	if (err.mfa) return <MfaGate mode={err.mfa} />;
	return (
		<div className="denied">
			<div className="dlg dlg-static" role="alertdialog" aria-label={t("Access denied")}>
				<div className="dlg-title"><span>{err.status === 401 ? t("Sign in") : err.status === 403 ? t("Access denied") : t("Error")}</span></div>
				<div className="dlg-body">
					<div className="dlg-message">
						<span className={"dlg-icon " + (err.status === 401 ? "dlg-icon-info" : "dlg-icon-warn")} aria-hidden="true" />
						<div className="dlg-text">
							{err.status === 401 ? t("Sign in on the website first, the panel uses that session.")
								: err.status === 403 ? t("This account is not an admin.")
									: err.message}
						</div>
					</div>
				</div>
				<div className="dlg-foot">
					{err.status === 401
						? <a className="btn btn-primary" href={"https://www.rophix.lol/login?returnUrl=" + encodeURIComponent("https://admin.rophix.lol/")}>{t("Sign in")}</a>
						: <button type="button" className="btn" onClick={() => window.location.reload()}>{t("Try again")}</button>}
				</div>
			</div>
		</div>
	);
}

function App({ initial, error }) {
	const [me, setMe] = useState(initial);
	if (error) return <Denied err={error} />;
	return (
		<MeCtx.Provider value={{ ...me, setMe }}>
			<FlashProvider><Shell setMe={setMe} /></FlashProvider>
			<Watermark uid={me.id} />
		</MeCtx.Provider>
	);
}

// preferences decide theme + language before anything renders
(async () => {
	const root = createRoot(document.getElementById("root"));
	let me = null, error = null;
	try { me = await api("/me"); } catch (e) { error = e; }
	const prefs = (me && me.preferences) || {};
	applyTheme(prefs.theme || defaultTheme(), prefs.accent, prefs.density);
	setClock(prefs.clock);
	await loadLocale(pickLocale(prefs.locale));
	root.render(<App initial={me} error={error} />);
})();
