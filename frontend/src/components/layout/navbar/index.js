import React, { useEffect, useMemo, useRef, useState } from "react";
import { useAuthStore } from "../../../stores/AuthStore";
import { TooltipTrigger } from "../tooltipTrigger";
import NotificationsPopover, { useUnreadNotifications } from "../notificationPopover";
import SettingsPopover from "../settingsPopover";
import BuyRobuxPopover from "../buyRobuxPopover";
import numericalFormat from "../../../utils/numericalFormat";
import { useLayoutStore } from "../../../stores/LayoutStore";

import { T } from "../../../i18n";
// IE11 has no Element.closest()
function isInsidePopover(target) {
    while (target && target !== document) {
        if (
            target.nodeType === 1 &&
            target.getAttribute("data-popover") === "true"
        ) {
            return true;
        }

        target = target.parentNode;
    }

    return false;
}

export default function Navbar({ onHamburger }) {
    const location = window.location;

    const l = useLayoutStore();

    const {
        authenticated,
        user,
        moderation,
        logout
    } = useAuthStore();

    const searchRef = useRef(null);
    const inputRef = useRef(null);
    const mobilePanelRef = useRef(null);

    const notificationButtonRef = useRef(null);
    const settingsButtonRef = useRef(null);
    const robuxButtonRef = useRef(null);

    const [query, setQuery] = useState("");
    const [isFocused, setIsFocused] = useState(false);
    const [searchIndex, setSearchIndex] = useState(() => {
        const p = window.location.pathname.toLowerCase();
        if (p.startsWith("/develop/library")) return 1;
        if (p.startsWith("/search/groups") || p.startsWith("/groups")) return 2;
        if (p.startsWith("/catalog")) return 3;
        if (p.startsWith("/search/users") || p.startsWith("/users")) return 4;
        return 0;
    });
    const [isMobile, setIsMobile] = useState(false);
    const [isMobileMenuOpen, setIsMobileMenuOpen] = useState(false);
    const [isMobileSearchOpen, setIsMobileSearchOpen] = useState(false);

    const [isNotificationsOpen, setIsNotificationsOpen] = useState(false);
    const [isSettingsOpen, setIsSettingsOpen] = useState(false);
    const [isRobuxOpen, setIsRobuxOpen] = useState(false);

    const trimmedQuery = query.trim();
    const hasQuery = trimmedQuery.length > 0;

    const encodedQuery = useMemo(
        () => encodeURIComponent(trimmedQuery),
        [trimmedQuery]
    );

    const [unread, setUnread] = useUnreadNotifications(user);

    useEffect(() => {
        const updateViewport = () => {
            setIsMobile(window.innerWidth < 992);
        };

        updateViewport();

        window.addEventListener(
            "resize",
            updateViewport
        );

        return () => {
            window.removeEventListener(
                "resize",
                updateViewport
            );
        };
    }, []);

    const searchTargets = [
        {
            path: `/games/?Keyword=${encodedQuery}`,
            icon: "icon-menu-games-off",
            suffix: T("CommonUI.Features:Label.sSearchPhraseV2", { location: T("Rophix.Nav:Label.SearchGames") })
        },
        {
            path: `/develop/library?CatalogContext=2&Category=6&Keyword=${encodedQuery}`,
            icon: "icon-menu-library",
            suffix: T("CommonUI.Features:Label.sSearchPhraseV2", { location: T("Rophix.Nav:Label.SearchLibrary") })
        },
        {
            path: `/search/groups?keyword=${encodedQuery}`,
            icon: "icon-menu-groups",
            suffix: T("CommonUI.Features:Label.sSearchPhraseV2", { location: T("Rophix.Nav:Label.SearchGroups") })
        },
        {
            path: `/catalog?Keyword=${encodedQuery}`,
            icon: "icon-menu-shop",
            suffix: T("CommonUI.Features:Label.sSearchPhraseV2", { location: T("Rophix.Nav:Label.SearchAvatarShop") })
        },
        {
            path: `/search/users?keyword=${encodedQuery}`,
            icon: "icon-menu-profile",
            suffix: T("CommonUI.Features:Label.sSearchPhraseV2", { location: T("Rophix.Nav:Label.SearchPlayers") })
        }
    ];

    const isDesktopSearchOpen =
        isFocused &&
        hasQuery;

    const isSearchOpen = isMobile
        ? isMobileSearchOpen && hasQuery
        : isDesktopSearchOpen;

    useEffect(() => {
        function handleMouseDown(event) {
            if (isInsidePopover(event.target)) {
                return;
            }

            const insideSearch =
                searchRef.current &&
                searchRef.current.contains(
                    event.target
                );

            const insideMobilePanel =
                mobilePanelRef.current &&
                mobilePanelRef.current.contains(
                    event.target
                );

            const insideNotifications =
                notificationButtonRef.current &&
                notificationButtonRef.current.contains(
                    event.target
                );

            const insideSettings =
                settingsButtonRef.current &&
                settingsButtonRef.current.contains(
                    event.target
                );

            const insideRobux =
                robuxButtonRef.current &&
                robuxButtonRef.current.contains(
                    event.target
                );

            if (
                !insideSearch &&
                !insideMobilePanel
            ) {
                setIsFocused(false);
                setIsMobileMenuOpen(false);
                setIsMobileSearchOpen(false);
            }

            if (!insideNotifications) {
                setIsNotificationsOpen(false);
            }

            if (!insideSettings) {
                setIsSettingsOpen(false);
            }

            if (!insideRobux) {
                setIsRobuxOpen(false);
            }
        }

        function handleKeyDown(event) {
            if (event.key === "Escape") {
                setIsFocused(false);
                setIsMobileMenuOpen(false);
                setIsMobileSearchOpen(false);

                setIsNotificationsOpen(false);
                setIsSettingsOpen(false);
                setIsRobuxOpen(false);

                if (inputRef.current) {
                    inputRef.current.blur();
                }
            }
        }

        document.addEventListener(
            "mousedown",
            handleMouseDown
        );

        document.addEventListener(
            "keydown",
            handleKeyDown
        );

        return () => {
            document.removeEventListener(
                "mousedown",
                handleMouseDown
            );

            document.removeEventListener(
                "keydown",
                handleKeyDown
            );
        };
    }, []);

    useEffect(() => {
        if (!isMobile) {
            setIsMobileMenuOpen(false);
            setIsMobileSearchOpen(false);
        }
    }, [isMobile]);

    function closePopovers() {
        setIsNotificationsOpen(false);
        setIsSettingsOpen(false);
        setIsRobuxOpen(false);
    }

    function closeSearch() {
        setIsFocused(false);
        setIsMobileMenuOpen(false);
        setIsMobileSearchOpen(false);
    }

    function handleSubmit(event) {
        event.preventDefault();

        if (!hasQuery) {
            return;
        }

        window.location.href =
            searchTargets[searchIndex].path;

        closeSearch();
    }

    function handleSearchLinkClick() {
        closeSearch();
        closePopovers();
    }

    function handleSearchIconClick() {
        if (isMobile) {
            setIsMobileSearchOpen(prev => {
                const next = !prev;

                if (next) {
                    setTimeout(() => {
                        if (inputRef.current) {
                            inputRef.current.focus();
                        }
                    }, 0);
                }

                return next;
            });

            return;
        }

        if (inputRef.current) {
            inputRef.current.focus();
        }

        if (hasQuery) {
            setIsFocused(true);
        }
    }

    function handleHamburgerClick() {
        if (typeof onHamburger === "function") {
            onHamburger();
        } else {
            setIsMobileMenuOpen(
                prev => !prev
            );
        }

        setIsMobileSearchOpen(false);
    }

    function handleNotificationsClick(event) {
        event.preventDefault();

        setIsSettingsOpen(false);
        setIsRobuxOpen(false);

        setIsNotificationsOpen(
            prev => !prev
        );
    }

    function handleSettingsClick(event) {
        event.preventDefault();

        setIsNotificationsOpen(false);
        setIsRobuxOpen(false);

        setIsSettingsOpen(
            prev => !prev
        );
    }

    function handleRobuxClick(event) {
        event.preventDefault();

        setIsNotificationsOpen(false);
        setIsSettingsOpen(false);

        setIsRobuxOpen(
            prev => !prev
        );
    }

    return (
        <div
            id="header"
            className="navbar-fixed-top rbx-header"
            role="navigation"
        >
            <div className="container-fluid">

                <div className="rbx-navbar-header">
                    {authenticated && (
                        <div
                            id="header-menu-icon"
                            role="button"
                            tabIndex={0}
                            className="rbx-nav-collapse"
                            onClick={
                                handleHamburgerClick
                            }
                            onKeyDown={e => {
                                if (
                                    e.key === "Enter" ||
                                    e.key === " "
                                ) {
                                    e.preventDefault();
                                    handleHamburgerClick();
                                }
                            }}
                        >
                            <span className="icon-nav-menu" />
                        </div>
                    )}

                    <div className="navbar-header">
                        <a
                            className="navbar-brand"
                            href={authenticated ? "/home" : "/"}
                            onClick={
                                handleSearchLinkClick
                            }
                        >
                            <span className="icon-logo" />
                            <span className="icon-logo-r" />
                        </a>
                    </div>
                </div>

                <ul className="nav rbx-navbar hidden-xs hidden-sm col-md-5 col-lg-4">
                    <li className="cursor-pointer">
                        <a
                            className="font-header-2 nav-menu-title text-header"
                            href="/games"
                            onClick={
                                handleSearchLinkClick
                            }
                        >
                            {T("Rophix.Nav:Label.Games")}
                        </a>
                    </li>

                    <li className="cursor-pointer">
                        <a
                            className="font-header-2 nav-menu-title text-header"
                            href="/catalog"
                            onClick={
                                handleSearchLinkClick
                            }
                        >
                            {T("CommonUI.Features:Label.AvatarShop")}
                        </a>
                    </li>

                    <li className="cursor-pointer">
                        <a
                            className="font-header-2 nav-menu-title text-header"
                            href="/develop"
                            onClick={
                                handleSearchLinkClick
                            }
                        >
                            {T("Rophix.Nav:Label.Create")}
                        </a>
                    </li>

                    <li className="cursor-pointer">
                        <a
                            className="font-header-2 nav-menu-title text-header"
                            href="/robux?ctx=nav"
                            onClick={
                                handleSearchLinkClick
                            }
                        >
                            {T("Common.AlertsAndOptions:Label.sRobux")}
                        </a>
                    </li>
                </ul>

                <ul className="nav rbx-navbar hidden-md hidden-lg col-xs-12">
                    <li className="cursor-pointer">
                        <a
                            className="font-header-2 nav-menu-title text-header"
                            href="/games"
                            onClick={
                                handleSearchLinkClick
                            }
                        >
                            {T("Rophix.Nav:Label.Games")}
                        </a>
                    </li>

                    <li className="cursor-pointer">
                        <a
                            className="font-header-2 nav-menu-title text-header"
                            href="/catalog"
                            onClick={
                                handleSearchLinkClick
                            }
                        >
                            {T("CommonUI.Features:Label.AvatarShop")}
                        </a>
                    </li>

                    <li className="cursor-pointer">
                        <a
                            className="font-header-2 nav-menu-title text-header"
                            href="/develop"
                            onClick={
                                handleSearchLinkClick
                            }
                        >
                            {T("Rophix.Nav:Label.Create")}
                        </a>
                    </li>

                    <li className="cursor-pointer">
                        <a
                            className="font-header-2 nav-menu-title text-header"
                            href="/robux?ctx=nav"
                            onClick={
                                handleSearchLinkClick
                            }
                        >
                            {T("Common.AlertsAndOptions:Label.sRobux")}
                        </a>
                    </li>
                </ul>

                <div id="right-navigation-header">

                    <div
                        ref={searchRef}
                        id="navbar-universal-search"
                        className={
                            "navbar-left navbar-search col-xs-5 col-sm-6 col-md-2 col-lg-3" +
                            (isSearchOpen ? " navbar-search-open" : "") +
                            (isSearchOpen || (isMobile && isMobileSearchOpen) ? " shown" : "")
                        }
                        role="search"
                    >
                        <div className="input-group">
                            <form
                                onSubmit={
                                    handleSubmit
                                }
                            >
                                <input
                                    ref={inputRef}
                                    id="navbar-search-input"
                                    className="form-control input-field"
                                    type="text"
                                    placeholder={T("CommonUI.Controls:Action.Search")}
                                    maxLength={120}
                                    autoComplete="off"
                                    value={query}
                                    onKeyDown={e => {
                                        if (e.key === "ArrowDown" || e.key === "ArrowUp") {
                                            e.preventDefault();
                                            const n = searchTargets.length;
                                            setSearchIndex(i => (i + (e.key === "ArrowDown" ? 1 : n - 1)) % n);
                                        } else if (e.key === "Escape") {
                                            closeSearch();
                                        }
                                    }}
                                    onChange={e => {
                                        setQuery(
                                            e.target.value
                                        );

                                        setIsFocused(
                                            true
                                        );

                                        if (isMobile) {
                                            setIsMobileSearchOpen(
                                                true
                                            );
                                        }
                                    }}
                                    onFocus={() => {
                                        setIsFocused(
                                            true
                                        );

                                        if (isMobile) {
                                            setIsMobileSearchOpen(
                                                true
                                            );
                                        }
                                    }}
                                />
                            </form>

                            <div className="input-group-btn">
                                <button
                                    id="navbar-search-btn"
                                    className="input-addon-btn"
                                    type="button"
                                    onClick={
                                        handleSubmit
                                    }
                                >
                                    <span className="icon-nav-search" />
                                </button>
                            </div>
                        </div>

                        <ul
                            className="dropdown-menu"
                            role="menu"
                        >
                            {searchTargets.map(
                                (target, index) => (
                                    <li
                                        key={
                                            target.suffix
                                        }
                                        onMouseEnter={() => setSearchIndex(index)}
                                        className={
                                            "navbar-search-option rbx-clickable-li" +
                                            (
                                                index === searchIndex &&
                                                isSearchOpen &&
                                                hasQuery
                                                    ? " selected"
                                                    : ""
                                            )
                                        }
                                    >
                                        <a
                                            className="navbar-search-anchor"
                                            href={
                                                target.path
                                            }
                                            onClick={
                                                handleSearchLinkClick
                                            }
                                        >
                                            {T("Rophix.Layout:Label.Search")}
                                            {trimmedQuery}
                                            "
                                            {" "}
                                            {
                                                target.suffix
                                            }
                                        </a>
                                    </li>
                                )
                            )}
                        </ul>
                    </div>

                    <div className="navbar-right rbx-navbar-right">

                        {authenticated ? (
                            <ul className="nav navbar-right rbx-navbar-icon-group">

                                {/* punished accounts are still signed in, but only see who they are */}
                                {!moderation && <>
                                <li
                                    id="navbar-setting"
                                    className="navbar-icon-item"
                                >
                                    <a
                                        ref={
                                            settingsButtonRef
                                        }
                                        className="rbx-menu-item roblox-popover-close"
                                        href="#"
                                        onClick={
                                            handleSettingsClick
                                        }
                                    >
                                        <span
                                            className="icon-nav-settings roblox-popover-close"
                                            id="nav-settings"
                                        />

                                        <span className="notification-red notification nav-setting-highlight hidden">
                                            0
                                        </span>
                                    </a>

                                    <SettingsPopover
                                        open={
                                            isSettingsOpen
                                        }
                                        anchorRef={
                                            settingsButtonRef
                                        }
                                        onLogout={async () => {
											await logout();
											window.location.href = "/login"; // go login
                                        }}
                                    />
                                </li>

                                <li
                                    id="navbar-robux"
                                    className="navbar-icon-item"
                                >
                                    <a
                                        ref={
                                            robuxButtonRef
                                        }
                                        id="nav-robux-icon"
                                        className="nav-robux-icon rbx-menu-item"
                                        href="/robux"
                                        onClick={
                                            handleRobuxClick
                                        }
                                    >
                                        <TooltipTrigger
                                            content={T("Rophix.Nav:Message.CurrencyUnavailable")}
                                            arrow={false}
                                            enabled={false}
                                        >
                                            <span
                                                className="icon-robux-28x28 roblox-popover-close"
                                                id="nav-robux"
                                            />

                                            <span
                                                className="rbx-text-navbar-right text-header"
                                                id="nav-robux-amount"
                                            >
                                                {
                                                    numericalFormat.formatKMBT(
                                                        user.robux
                                                    )
                                                }
                                            </span>
                                        </TooltipTrigger>
                                    </a>

                                    <BuyRobuxPopover
                                        open={
                                            isRobuxOpen
                                        }
                                        anchorRef={
                                            robuxButtonRef
                                        }
                                        robux={
                                            user.robux
                                        }
                                    />
                                </li>

                                <li className="navbar-icon-item navbar-stream">
                                    <span className="nav-robux-icon rbx-menu-item">
                                        <div
                                            id="notification-stream-icon-container"
                                            className="notification-stream"
                                            ref={
                                                notificationButtonRef
                                            }
                                        >
                                            <a
                                                id="nav-ns-icon"
                                                className="roblox-popover rbx-menu-item notification-stream-icon"
                                                href="#"
                                                onClick={
                                                    handleNotificationsClick
                                                }
                                            >
                                                <span
                                                    className="icon-nav-notification-stream"
                                                    id="nav-notifications"
                                                />
                                                {unread > 0 && (
                                                    <span className="notification-red notification">
                                                        {unread > 99 ? "99+" : unread}
                                                    </span>
                                                )}
                                            </a>

                                            <NotificationsPopover
                                                open={
                                                    isNotificationsOpen
                                                }
                                                anchorRef={
                                                    notificationButtonRef
                                                }
                                                onRead={() =>
                                                    setUnread(0)
                                                }
                                            />
                                        </div>
                                    </span>
                                </li>

                                {/* phones only, opens the search bar like signed out, same 25% slot as the other icons */}
                                <li
                                    className="navbar-icon-item cursor-pointer rbx-navbar-right-search"
                                    role="menuitem"
                                    tabIndex={0}
                                    onClick={
                                        handleSearchIconClick
                                    }
                                    onKeyDown={e => {
                                        if (
                                            e.key === "Enter" ||
                                            e.key === " "
                                        ) {
                                            e.preventDefault();
                                            handleSearchIconClick();
                                        }
                                    }}
                                >
                                    <span className="rbx-menu-icon rbx-menu-item">
                                        <span className="icon-nav-search-white" />
                                    </span>
                                </li>
                                </>}

                                <div
                                    className="xsmall age-bracket-label text-header"
                                    title=""
                                >
                                    <a
                                        href={
                                            `/users/${user.id}/profile`
                                        }
                                        className="age-bracket-label-username font-caption-header"
                                        onClick={
                                            handleSearchLinkClick
                                        }
                                    >
                                        <span className="text-overflow age-bracket-label-name">{
                                            "@" + user.username
                                        }</span>

                                        <span className="age-bracket-label-age xsmall text-secondary">
                                            {
                                                user.ageBracket
                                            }
                                        </span>
                                    </a>
                                </div>

                            </ul>
                        ) : (
                            <ul className="nav navbar-right rbx-navbar-right-nav">

                                <li className="signup-button-container">
                                    <a
                                        className="rbx-navbar-signup btn-growth-sm nav-menu-title signup-button"
                                        href="/account/signupredir"
                                        onClick={
                                            handleSearchLinkClick
                                        }
                                    >
                                        {T("Authentication.Login:Action.SignUpCapitalized")}
                                    </a>
                                </li>

                                {l.loginBtnVisible && (
                                    <li className="login-action">
                                        <span>
                                            <a
                                                className="font-header-2 rbx-navbar-login nav-menu-title rbx-menu-item"
                                                href="/login"
                                                onClick={
                                                    handleSearchLinkClick
                                                }
                                            >
                                                {T("Authentication.Login:Action.LogInCapitalized")}
                                            </a>
                                        </span>
                                    </li>
                                )}

                                <li
                                    className="cursor-pointer rbx-navbar-right-search"
                                    role="menuitem"
                                    tabIndex={0}
                                    onClick={
                                        handleSearchIconClick
                                    }
                                    onKeyDown={e => {
                                        if (
                                            e.key === "Enter" ||
                                            e.key === " "
                                        ) {
                                            e.preventDefault();
                                            handleSearchIconClick();
                                        }
                                    }}
                                >
                                    <span className="rbx-menu-icon rbx-menu-item">
                                        <span className="icon-nav-search-white" />
                                    </span>
                                </li>
                            </ul>
                        )}

                        {authenticated && (
                            <ul
                                className="nav navbar-right rbx-navbar-right-nav"
                                style={{
                                    display: "none"
                                }}
                            />
                        )}
                    </div>
                </div>
            </div>
        </div>
    );
}