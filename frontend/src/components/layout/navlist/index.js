import React, { useEffect, useState } from "react";
import { useAuthStore } from "../../../stores/AuthStore";
import { useConfigStore } from "../../../stores/ConfigStore";

import { T } from "../../../i18n";
import "../../../styles/common/nav-download.css";
function Navlist({ toggle }) {
    const auth = useAuthStore();
    const { apiUrl } = useConfigStore();
    const [tradeCount, setTradeCount] = useState(0);
    const [messageCount, setMessageCount] = useState(0);

    useEffect(() => {
        if (!auth.user || auth.moderation) return;
        const get = path => fetch(apiUrl("privatemessages", path), { credentials: "include" }).then(r => (r.ok ? r.json() : null)).catch(() => null);
        const load = () => Promise.all([get("/v1/messages/unread/count"), get("/v1/announcements/metadata")])
            .then(([m, n]) => setMessageCount(((m && m.count) || 0) + ((n && n.numOfAnnouncements) || 0)));
        load();
        window.addEventListener("rophix:messages", load);
        return () => window.removeEventListener("rophix:messages", load);
    }, [auth.user && auth.user.id]);

    useEffect(() => {
        if (!auth.user || auth.moderation) return;
        const load = () => fetch(apiUrl("trades", "/v1/trades/Inbound/count"), { credentials: "include" })
            .then(r => (r.ok ? r.json() : null))
            .then(r => setTradeCount((r && r.count) || 0))
            .catch(() => {});
        load();
        window.addEventListener("rophix:trades", load);
        return () => window.removeEventListener("rophix:trades", load);
    }, [auth.user && auth.user.id]);

    return (
        <div id="left-navigation-container">
            <div
                id="navigation"
                className={`rbx-left-col${toggle ? " nav-show" : ""}`}
            >
                <ul>
                    <li className="text-lead nav-username">
                        <a
                            className="text-nav font-header-2 text-overflow"
                            href={`/users/${auth.user.id}/profile`}
                        >
                            {auth.user.displayName || auth.user.username}
                        </a>
                    </li>

                    <li className="rbx-divider"></li>
                </ul>

                {/* punished accounts only get their name */}
                <div data-simplebar="init" className="rbx-scrollbar" style={auth.moderation ? { display: "none" } : undefined}>
                    <div
                        className="simplebar-wrapper"
                        style={{ margin: "0px" }}
                    >
                        <div className="simplebar-height-auto-observer-wrapper">
                            <div className="simplebar-height-auto-observer"></div>
                        </div>

                        <div className="simplebar-mask">
                            <div
                                className="simplebar-offset"
                                style={{
                                    right: "0px",
                                    bottom: "0px"
                                }}
                            >
                                <div
                                    className="simplebar-content-wrapper"
                                    style={{
                                        height: "100%",
                                        overflow: "hidden"
                                    }}
                                >
                                    <div
                                        className="simplebar-content"
                                        style={{ padding: "0px" }}
                                    >
                                        <ul className="left-col-list">
                                            <li>
                                                <a
                                                    className="dynamic-overflow-container text-nav"
                                                    href="/"
                                                    id="nav-home"
                                                >
                                                    <div>
                                                        <span className="icon-nav-home"></span>
                                                    </div>

                                                    <span className="font-header-2 dynamic-ellipsis-item">
                                                        {T("CommonUI.Features:Label.sHome")}
                                                    </span>
                                                </a>
                                            </li>

                                            <li>
                                                <a
                                                    className="dynamic-overflow-container text-nav"
                                                    href={`/users/${auth.user.id}/profile`}
                                                    id="nav-profile"
                                                >
                                                    <div>
                                                        <span className="icon-nav-profile"></span>
                                                    </div>

                                                    <span className="font-header-2 dynamic-ellipsis-item">
                                                        {T("CommonUI.Features:Label.sProfile")}
                                                    </span>
                                                </a>
                                            </li>

                                            <li>
                                                <a
                                                    className="dynamic-overflow-container text-nav"
                                                    href="/my/messages/#!/inbox"
                                                    id="nav-message"
                                                >
                                                    <div>
                                                        <span className="icon-nav-message"></span>
                                                    </div>

                                                    <span className="font-header-2 dynamic-ellipsis-item">
                                                        {T("CommonUI.Features:Label.sMessages")}
                                                    </span>
                                                    {messageCount > 0 && <div className="dynamic-width-item notification-margin"><span className="notification-blue notification" title={String(messageCount)}>{messageCount}</span></div>}
                                                </a>
                                            </li>

                                            <li>
                                                <a
                                                    className="dynamic-overflow-container text-nav"
                                                    href="/users/friends"
                                                    id="nav-friends"
                                                >
                                                    <div>
                                                        <span className="icon-nav-friends"></span>
                                                    </div>

                                                    <span className="font-header-2 dynamic-ellipsis-item">
                                                        {T("Feature.PeopleList:Heading.Friends")}
                                                    </span>
                                                </a>
                                            </li>

                                            <li>
                                                <a
                                                    className="dynamic-overflow-container text-nav"
                                                    href="/my/avatar"
                                                    id="nav-character"
                                                >
                                                    <div>
                                                        <span className="icon-nav-charactercustomizer"></span>
                                                    </div>

                                                    <span className="font-header-2 dynamic-ellipsis-item">
                                                        {T("CommonUI.Features:Label.Avatar")}
                                                    </span>
                                                </a>
                                            </li>

                                            <li>
                                                <a
                                                    className="dynamic-overflow-container text-nav"
                                                    href={`/users/${auth.user.id}/inventory`}
                                                    id="nav-inventory"
                                                >
                                                    <div>
                                                        <span className="icon-nav-inventory"></span>
                                                    </div>

                                                    <span className="font-header-2 dynamic-ellipsis-item">
                                                        {T("Feature.Item:Action.Inventory")}
                                                    </span>
                                                </a>
                                            </li>

                                            <li>
                                                <a
                                                    className="dynamic-overflow-container text-nav"
                                                    href="/trades"
                                                    id="nav-trade"
                                                >
                                                    <div>
                                                        <span className="icon-nav-trade"></span>
                                                    </div>

                                                    <span className="font-header-2 dynamic-ellipsis-item">
                                                        {T("CommonUI.Features:Label.sTrade")}
                                                    </span>
                                                    {tradeCount > 0 && <div className="dynamic-width-item notification-margin"><span className="notification-blue notification" title={String(tradeCount)}>{tradeCount}</span></div>}
                                                </a>
                                            </li>

                                            <li>
                                                <a
                                                    className="dynamic-overflow-container text-nav"
                                                    href="/my/groups"
                                                    id="nav-group"
                                                >
                                                    <div>
                                                        <span className="icon-nav-group"></span>
                                                    </div>

                                                    <span className="font-header-2 dynamic-ellipsis-item">
                                                        {T("Feature.Groups:Heading.Groups")}
                                                    </span>
                                                </a>
                                            </li>

                                            <li>
                                                <a
                                                    className="dynamic-overflow-container text-nav"
                                                    href="/feeds/"
                                                    id="nav-my-feed"
                                                >
                                                    <div>
                                                        <span className="icon-nav-my-feed"></span>
                                                    </div>

                                                    <span className="font-header-2 dynamic-ellipsis-item">
                                                        {T("CommonUI.Features:Label.Feeds")}
                                                    </span>
                                                </a>
                                            </li>

                                            <li>
                                                <a
                                                    className="dynamic-overflow-container text-nav"
                                                    href="https://blog.roblox.com"
                                                    id="nav-blog"
                                                >
                                                    <div>
                                                        <span className="icon-nav-blog"></span>
                                                    </div>

                                                    <span className="font-header-2 dynamic-ellipsis-item">
                                                        {T("CommonUI.Features:Label.sBlog")}
                                                    </span>
                                                </a>
                                            </li>

                                            <li>
                                                <a
                                                    role="link"
                                                    tabIndex={0}
                                                    id="nav-shop"
                                                    className="cursor-pointer dynamic-overflow-container text-nav"
                                                    href="https://www.roblox.com/shop"
                                                >
                                                    <div>
                                                        <span className="icon-nav-shop"></span>
                                                    </div>

                                                    <span className="font-header-2 dynamic-ellipsis-item">
                                                        {T("Rophix.Layout:Label.OfficialShop")}
                                                    </span>
                                                </a>
                                            </li>

                                            <li>
                                                <a
                                                    className="dynamic-overflow-container text-nav"
                                                    href="/giftcards-us"
                                                    id="nav-giftcards"
                                                >
                                                    <div>
                                                        <span className="icon-nav-giftcards"></span>
                                                    </div>

                                                    <span className="font-header-2 dynamic-ellipsis-item">
                                                        {T("Rophix.Layout:Label.GiftCards")}
                                                    </span>
                                                </a>
                                            </li>

                                            <li>
                                                <a
                                                    className="dynamic-overflow-container text-nav"
                                                    href="/download"
                                                    id="nav-download"
                                                >
                                                    <div>
                                                        <span className="icon-nav-download"></span>
                                                    </div>

                                                    <span className="font-header-2 dynamic-ellipsis-item">
                                                        {T("Rophix.Layout:Label.Download")}
                                                    </span>
                                                </a>
                                            </li>

                                            <li className="rbx-upgrade-now">
                                                <a
                                                    href="/premium/membership?ctx=leftnav"
                                                    className="btn-growth-md btn-secondary-md"
                                                    id="upgrade-now-button"
                                                >
                                                    {T("Feature.Item:Action.GetPremium")}
                                                </a>
                                            </li>

                                            <li className="font-bold small text-nav">
                                                {T("CommonUI.Features:Label.sEvents")}
                                            </li>
                                        </ul>
                                    </div>
                                </div>
                            </div>
                        </div>

                        <div
                            className="simplebar-placeholder"
                            style={{
                                width: "auto",
                                height: "499px"
                            }}
                        ></div>
                    </div>

                    <div
                        className="simplebar-track simplebar-horizontal"
                        style={{ visibility: "hidden" }}
                    >
                        <div
                            className="simplebar-scrollbar"
                            style={{
                                width: "0px",
                                display: "none",
                                transform:
                                    "translate3d(0px, 0px, 0px)"
                            }}
                        ></div>
                    </div>

                    <div
                        className="simplebar-track simplebar-vertical"
                        style={{ visibility: "hidden" }}
                    >
                        <div
                            className="simplebar-scrollbar"
                            style={{
                                height: "0px",
                                display: "none"
                            }}
                        ></div>
                    </div>
                </div>
            </div>
        </div>
    );
}

export default Navlist;