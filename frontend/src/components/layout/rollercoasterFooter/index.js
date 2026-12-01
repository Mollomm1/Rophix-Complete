import React, { useState } from "react";

import { T } from "../../../i18n";
export default function RollercoasterFooter() {
    const [languageOpen, setLanguageOpen] = useState(false);

    const languages = [
        "Deutsch",
        "English",
        "Español",
        "Français",
        "Português (Brasil)",
        "中文(简体)",
        "中文(繁體)",
        "日本語",
        "한국어",
        "Bahasa Indonesia*",
        "Bahasa Melayu*",
        "Bokmål*",
        "Cрпски*",
        "Dansk*",
        "Eesti*",
        "Filipino*",
        "Hrvatski*",
        "Italiano*",
        "Latviešu*",
        "Lietuvių*",
        "Magyar*",
        "Nederlands*",
        "Polski*",
        "Română*",
        "Shqipe*",
        "Slovenski*",
        "Slovenčina*",
        "Suomi*",
        "Svenska*",
        "Tiếng Việt*",
        "Türkçe*",
        "Yкраїньска*",
        "Čeština*",
        "Ελληνικά*",
        "Босански*",
        "Български*",
        "Русский*",
        "Қазақ Тілі*",
        "हिन्दी*",
        "বাংলা*",
        "සිංහල*",
        "ภาษาไทย*",
        "ဗမာစာ*",
        "ქართული*",
        "ភាសាខ្មែរ*"
    ];

    const links = [
        ["About Us", "/info/about-us?locale=en_us"],
        ["Jobs", "/info/jobs?locale=en_us"],
        ["Blog", "/info/blog?locale=en_us"],
        ["Parents", "/info/parents?locale=en_us"],
        ["Gift Cards", "/giftcards?locale=en_us", "giftcards"],
        ["Help", "/info/help?locale=en_us"],
        ["Terms", "/info/terms?locale=en_us"],
        ["Privacy", "/info/privacy?locale=en_us", "privacy"]
    ];

    return (
        <div className="dark-theme">
            <footer
                className="container-footer"
                id="footer-container"
                data-is-giftcards-footer-enabled="True"
            >
                <div className="footer">
                    <ul className="row footer-links">
                        {links.map(([label, href, className]) => (
                            <li className="footer-link" key={label}>
                                <a
                                    className={`text-footer-nav ${className || ""}`}
                                    href={href}
                                >
                                    {label}
                                </a>
                            </li>
                        ))}
                    </ul>

                    <div className="row copyright-container">
                        <div className="col-sm-6 col-md-3">
                            <div className="language-selector-wrapper">
                                <div className="input-group-btn dropdown btn-group">
                                    <button
                                        id="language-switcher"
                                        type="button"
                                        role="button"
                                        aria-haspopup="true"
                                        aria-expanded={languageOpen}
                                        className="input-dropdown-btn dropdown-toggle btn btn-default"
                                        onClick={() =>
                                            setLanguageOpen(prev => !prev)
                                        }
                                    >
                                        <span className="dropdown-icon icon-globe" />

                                        <span className="rbx-selection-label">
                                            {T("Rophix.Layout:Label.English")}
                                        </span>

                                        <span className="icon-down-16x16" />
                                    </button>

                                    {languageOpen && (
                                        <ul
                                            role="menu"
                                            className="dropdown-menu"
                                            aria-labelledby="language-switcher"
                                        >
                                            {languages.map(language => (
                                                <li
                                                    role="presentation"
                                                    key={language}
                                                >
                                                    <a
                                                        role="menuitem"
                                                        tabIndex="-1"
                                                        href="#"
                                                        onClick={event => {
                                                            event.preventDefault();
                                                            setLanguageOpen(false);
                                                        }}
                                                    >
                                                        {language}
                                                    </a>
                                                </li>
                                            ))}
                                        </ul>
                                    )}
                                </div>
                            </div>
                        </div>

                        <div className="col-sm-6 col-md-9">
                            <p className="text-footer footer-note">
                                {T("CommonUI.Features:Description.CopyRightMessageDynamicYear", { copyrightYear: String(new Date().getFullYear()) })}
                            </p>
                            <p className="text-footer footer-note">
                                {T("Rophix.Layout:Label.NotAffiliatedFooter")}
                            </p>
                        </div>
                    </div>
                </div>
            </footer>
        </div>
    );
}