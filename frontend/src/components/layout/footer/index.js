import React from "react";
import "../../../styles/base/footer.css";

import { T, getLocale } from "../../../i18n";
import LanguageSelector from "./languageSelector";
export default function Footer() {
    const currentYear = new Date().getFullYear();
    const loc = getLocale().code;

    return (
        <footer className="footer">
            <ul className="row footer-links">
                <li className="footer-link">
                    <a
                        className="text-footer-nav"
                        href={"/info/about-us?locale=" + loc}
                    >
                        {T("CommonUI.Features:Label.AboutUs")}
                    </a>
                </li>

                <li className="footer-link">
                    <a
                        className="text-footer-nav"
                        href={"/info/jobs?locale=" + loc}
                    >
                        {T("CommonUI.Features:Label.Jobs")}
                    </a>
                </li>

                <li className="footer-link">
                    <a
                        className="text-footer-nav"
                        href={"/info/blog?locale=" + loc}
                    >
                        {T("CommonUI.Features:Label.sBlog")}
                    </a>
                </li>

                <li className="footer-link">
                    <a
                        className="text-footer-nav"
                        href={"/info/parents?locale=" + loc}
                    >
                        {T("CommonUI.Features:Label.Parents")}
                    </a>
                </li>

                <li className="footer-link">
                    <a
                        className="text-footer-nav giftcards"
                        href={"/giftcards?locale=" + loc}
                    >
                        {T("Rophix.Layout:Label.GiftCards")}
                    </a>
                </li>

                <li className="footer-link">
                    <a
                        className="text-footer-nav"
                        href={"/info/help?locale=" + loc}
                    >
                        {T("Common.AlertsAndOptions:Label.sHelp")}
                    </a>
                </li>

                <li className="footer-link">
                    <a
                        className="text-footer-nav"
                        href={"/info/terms?locale=" + loc}
                    >
                        {T("CommonUI.Features:Label.Terms")}
                    </a>
                </li>

                <li className="footer-link">
                    <a
                        className="text-footer-nav privacy"
                        href={"/info/privacy?locale=" + loc}
                    >
                        {T("CommonUI.Features:Label.Privacy")}
                    </a>
                </li>
            </ul>

            <div className="row copyright-container">
                <div className="col-sm-6 col-md-3">
                    <LanguageSelector />
                </div>
                <div className="col-sm-6 col-md-9">
                    <p className="text-footer footer-note">
                        {T("CommonUI.Features:Description.CopyRightMessageDynamicYear", { copyrightYear: String(currentYear) })}
                    </p>
                    <p className="text-footer footer-note">
                        {T("Rophix.Layout:Label.NotAffiliatedFooter")}
                    </p>
                </div>
            </div>
        </footer>
    );
}