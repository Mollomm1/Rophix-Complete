// OG theme layout: port of the 2016 (ECS) navbar, navSidebar and footer onto the rophix stores/APIs.
// react-jss styles from the original became plain classes in styles/og-layout.css (all prefixed og-).
import React, { useEffect, useRef, useState } from "react";
import { useAuthStore } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import numericalFormat from "../../utils/numericalFormat";
import { T, getLocale } from "../../i18n";
import "@fontsource/source-sans-pro/300.css";
import "@fontsource/source-sans-pro/400.css";
import "@fontsource/source-sans-pro/600.css";
import "../../styles/og-layout.css";

const SIDEBAR_BREAK = 1300; // the 2016 site hid the sidebar behind the menu button at or below this

function useWidth() {
    const [w, setW] = useState(window.innerWidth);
    useEffect(() => {
        const on = () => setW(window.innerWidth);
        window.addEventListener("resize", on);
        return () => window.removeEventListener("resize", on);
    }, []);
    return w;
}

// same sources and refresh events as the normal left nav
function useNavCounts(user, moderation) {
    const { apiUrl } = useConfigStore();
    const [messages, setMessages] = useState(0);
    const [trades, setTrades] = useState(0);
    const uid = user && user.id;
    useEffect(() => {
        if (!uid || moderation) return;
        const get = (svc, path) => fetch(apiUrl(svc, path), { credentials: "include" }).then(r => (r.ok ? r.json() : null)).catch(() => null);
        const loadMessages = () => Promise.all([get("privatemessages", "/v1/messages/unread/count"), get("privatemessages", "/v1/announcements/metadata")])
            .then(([m, n]) => setMessages(((m && m.count) || 0) + ((n && n.numOfAnnouncements) || 0)));
        const loadTrades = () => get("trades", "/v1/trades/Inbound/count").then(r => setTrades((r && r.count) || 0));
        loadMessages(); loadTrades();
        window.addEventListener("rophix:messages", loadMessages);
        window.addEventListener("rophix:trades", loadTrades);
        return () => {
            window.removeEventListener("rophix:messages", loadMessages);
            window.removeEventListener("rophix:trades", loadTrades);
        };
    }, [uid, moderation]);
    return { messages, trades };
}

function useOutsideClose(ref, open, close) {
    useEffect(() => {
        if (!open) return;
        const on = e => { if (ref.current && !ref.current.contains(e.target)) close(); };
        document.addEventListener("mousedown", on);
        return () => document.removeEventListener("mousedown", on);
    }, [open]);
}

function OgSearch() {
    const [query, setQuery] = useState("");
    const [open, setOpen] = useState(false);
    const ref = useRef(null);
    useOutsideClose(ref, open, () => setOpen(false));
    const q = encodeURIComponent(query.trim());
    const targets = [
        ["Catalog", "/catalog?Keyword=" + q],
        ["People", "/search/users?keyword=" + q],
        ["Games", "/games/?Keyword=" + q],
        ["Groups", "/search/groups?keyword=" + q],
        ["Library", "/develop/library?CatalogContext=2&Category=6&Keyword=" + q],
    ];
    const submit = e => {
        e.preventDefault();
        if (query.trim()) window.location.href = targets[0][1];
    };
    return (
        <form className="og-search" ref={ref} onSubmit={submit}>
            <div className="og-search-box">
                <input
                    className="og-search-input"
                    placeholder="Search"
                    value={query}
                    onChange={e => { setQuery(e.target.value); setOpen(e.target.value.trim() !== ""); }}
                    onFocus={() => setOpen(query.trim() !== "")}
                />
                <button type="submit" className="og-search-btn" aria-label="Search"><span className="og-icon og-icon-search" /></button>
            </div>
            {open && (
                <div className="og-search-suggest">
                    {targets.map(([mode, url]) => (
                        <a key={mode} className="og-search-entry" href={url}>Search "{query.trim()}" in {mode}</a>
                    ))}
                </div>
            )}
        </form>
    );
}

function OgLoggedIn({ user, logout }) {
    const [open, setOpen] = useState(false);
    const ref = useRef(null);
    useOutsideClose(ref, open, () => setOpen(false));
    return (
        <div className="og-right" ref={ref}>
            <a className="og-right-item" href="/transactions" title={(user.robux || 0).toLocaleString()}>
                <span className="og-icon og-icon-robux" />
                <span className="og-right-text">{numericalFormat.formatKMBT(user.robux || 0)}</span>
            </a>
            <a className="og-right-item og-settings" href="/my/account" onClick={e => { e.preventDefault(); setOpen(!open); }} aria-label="Settings">
                <span className="og-icon og-icon-settings" />
            </a>
            {open && (
                <div className="og-dropdown">
                    <a className="og-dropdown-item" href="/my/account">Settings</a>
                    <a className="og-dropdown-item" href="/info/help">Help</a>
                    <a className="og-dropdown-item" href="/login" onClick={async e => { e.preventDefault(); await logout(); window.location.href = "/login"; }}>Logout</a>
                </div>
            )}
        </div>
    );
}

function OgLoggedOut() {
    return (
        <div className="og-right">
            <a className="og-right-link" href="/">Sign Up</a>
            <a className="og-right-link" href="/login">Login</a>
        </div>
    );
}

function OgSidebarEntry({ name, url, icon, count, hover }) {
    return (
        <a className={"og-side-entry" + (hover ? " og-hover-" + hover : "")} href={url}>
            <span className={"og-icon og-icon-" + icon} />
            <span className="og-side-name">{name}</span>
            {count > 0 && <span className="og-side-count">{count > 99 ? "99+" : count}</span>}
        </a>
    );
}

function OgSidebar({ user, moderation }) {
    const { messages, trades } = useNavCounts(user, moderation);
    return (
        <div className="og-sidebar">
            <p className="og-side-username">{user.displayName || user.username}</p>
            <div className="og-side-divider" />
            {!moderation && <>
                <OgSidebarEntry name={T("CommonUI.Features:Label.sHome")} url="/home" icon="home" hover="green" />
                <OgSidebarEntry name={T("CommonUI.Features:Label.sProfile")} url={"/users/" + user.id + "/profile"} icon="profile" hover="orange" />
                <OgSidebarEntry name={T("CommonUI.Features:Label.sMessages")} url="/my/messages/#!/inbox" icon="message" count={messages} />
                <OgSidebarEntry name={T("Feature.PeopleList:Heading.Friends")} url="/users/friends" icon="friends" />
                <OgSidebarEntry name="Character" url="/my/avatar" icon="character" hover="orange" />
                <OgSidebarEntry name={T("Feature.Item:Action.Inventory")} url={"/users/" + user.id + "/inventory"} icon="inventory" hover="green" />
                <OgSidebarEntry name={T("CommonUI.Features:Label.sTrade")} url="/trades" icon="trade" count={trades} />
                <OgSidebarEntry name={T("Feature.Groups:Heading.Groups")} url="/my/groups" icon="group" />
                <OgSidebarEntry name={T("CommonUI.Features:Label.sBlog")} url="/info/blog" icon="blog" />
                <a className="og-upgrade" href="/premium/membership?ctx=leftnav">Upgrade Now</a>
            </>}
        </div>
    );
}

export function OgHeader() {
    const { authenticated, user, moderation, logout } = useAuthStore();
    const width = useWidth();
    const [sideOpen, setSideOpen] = useState(false);
    const wide = width > SIDEBAR_BREAK;
    const loggedIn = authenticated && user;
    return (
        <div className="og-navbar-wrapper">
            <nav className="og-navbar">
                <div className="og-nav-left">
                    {loggedIn && !wide && (
                        <span className="og-icon og-icon-menu og-menu-btn" onClick={() => setSideOpen(!sideOpen)} role="button" aria-label="Menu" />
                    )}
                    <a href="/" className="og-logo-link" aria-label="ROPHIX">
                        <span className={wide ? "og-logo" : "og-logo-r"} />
                    </a>
                    <div className="og-links">
                        <a className="og-link" href="/games">Games</a>
                        <a className="og-link" href="/catalog">Catalog</a>
                        <a className="og-link" href="/develop">Develop</a>
                        <a className="og-link" href="/robux?ctx=nav">ROBUX</a>
                    </div>
                    <OgSearch />
                </div>
                {loggedIn ? <OgLoggedIn user={user} logout={logout} /> : <OgLoggedOut />}
            </nav>
            {loggedIn && (wide || sideOpen) && <OgSidebar user={user} moderation={moderation} />}
        </div>
    );
}

const footerLinks = [
    ["/info/about-us", "CommonUI.Features:Label.AboutUs", "About Us"],
    ["/info/jobs", "CommonUI.Features:Label.Jobs", "Jobs"],
    ["/info/blog", "CommonUI.Features:Label.sBlog", "Blog"],
    ["/info/privacy", "CommonUI.Features:Label.Privacy", "Privacy"],
    ["/info/help", "Common.AlertsAndOptions:Label.sHelp", "Help"],
];

export function OgFooter() {
    // same grid as the ECS footer: five col-2 links from the left, legal text in col-lg-10 offset-lg-1
    const loc = getLocale().code;
    return (
        <div className="og-footer">
            <div className="og-footer-container">
                <div className="og-footer-row">
                    {footerLinks.map(([url, key]) => (
                        <div className="og-footer-col" key={url}>
                            <h2 className="og-footer-link-h">
                                <a className="og-footer-link" href={url + "?locale=" + loc}>{T(key)}</a>
                            </h2>
                        </div>
                    ))}
                    <div className="og-footer-legal">
                        <p className="og-footer-text">
                            ROPHIX, characters, logos, names, and all related indicia belong to their respective owners, ©{new Date().getFullYear()}.{" "}
                            {T("Rophix.Layout:Label.NotAffiliatedFooter")}{" "}
                            Use of this site signifies your acceptance of the <a href="/info/terms">Terms and Conditions</a>.
                        </p>
                    </div>
                </div>
            </div>
        </div>
    );
}
