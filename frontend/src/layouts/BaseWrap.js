import React, { useEffect, useState } from "react";
import Footer from "../components/layout/footer";
import Navbar from "../components/layout/navbar";
import Navlist from "../components/layout/navlist";
import ChatContainer from "../components/layout/chatContainer";
import { NoticeHost } from "../components/common/notice";

import '../styles/global.css';
import '../styles/base/abp.css';
import '../styles/common/thumbnails.css';
import '../styles/base/phone.css';
import '../styles/og.css';
import { useAuthStore } from "../stores/AuthStore";
import { useLayoutStore } from "../stores/LayoutStore";
import { useConfigStore } from "../stores/ConfigStore";
import { apiCall } from "../stores/AuthStore";
import AlertInfo from "../components/layout/alertInfo";
import { OgHeader, OgFooter } from "../components/og";
// OG is the 2016 shell (styles/og.css) on top of the light theme, so pages keep their light styling
const normTheme = t => { t = String(t || "").toLowerCase(); return t === "dark" || t === "og" ? t : "light"; };
const themeClass = t => t === "og" ? "light-theme og-theme" : t + "-theme";

function BaseWrap({ children }) {
    const a = useAuthStore();
    const l = useLayoutStore();
    const { apiUrl } = useConfigStore();
    const [hbstate, setHbstate] = useState(false);
    const [theme, setTheme] = useState(() => { try { return normTheme(localStorage.getItem("rophix.theme")); } catch (e) { return "light"; } }); // boot script already applied it
    const uid = a.user && a.user.id;

    useEffect(() => {
        if (!uid) { if (!a.loading) setTheme("light"); return; }
        let dead = false;
        apiCall(apiUrl("accountsettings", "/v1/themes/User/" + uid)).then(r => {
            if (!dead && r && r.themeType) setTheme(normTheme(r.themeType));
        }).catch(() => {});
        return () => { dead = true; };
    }, [uid, a.loading]);
    const beat = !!uid && !a.moderation;
    useEffect(() => {
        if (!beat) return;
        const send = () => apiCall(apiUrl("presence", "/v1/presence/register-app-presence"), { method: "POST", body: JSON.stringify({ location: "Website" }) }).catch(() => { });
        send();
        const t = setInterval(send, 10000);
        return () => clearInterval(t);
    }, [beat]);
    useEffect(() => {
        const on = e => setTheme(normTheme(e.detail));
        window.addEventListener("rophix:theme", on);
        return () => window.removeEventListener("rophix:theme", on);
    }, []);
    useEffect(() => {
        const b = document.body;
        b.classList.remove("light-theme", "dark-theme", "og-theme");
        themeClass(theme).split(" ").forEach(c => b.classList.add(c));
        var h = document.documentElement;
        h.className = (h.className.replace(/\s*rophix-(dark|og)/g, "") + (theme === "light" ? "" : " rophix-" + theme)).trim();
        try { localStorage.setItem("rophix.theme", theme); } catch (e) { }
    }, [theme]);

    function onHamburger() {
        setHbstate((prev) => !prev);
    }
    
    return (<>
        <div id="wrap" className={"wrap no-gutter-ads" + (a.authenticated ? " logged-in" : " logged-out")}>
            <div
                id="navigation-container"
                className={themeClass(theme) + " gotham-font"}
                data-number-of-autocomplete-suggestions="0"
            >
                {theme === "og" ? <OgHeader /> : <>
                    <Navbar onHamburger={onHamburger} />

                    {a.authenticated ? (
                        <Navlist toggle={hbstate} />
                    ) : null}
                </>}
            </div>

            <div className="container-main" id="container-main">
                <AlertInfo />

                <div className="content">
                    {children}
                </div>
            </div>

            <footer
                className="container-footer"
                id="footer-container"
                data-is-giftcards-footer-enabled="True"
            >
                {theme === "og" ? <OgFooter /> : <Footer />}
            </footer>
        </div>
        {a.authenticated && !a.moderation ? <ChatContainer/> : null}
        <NoticeHost />
        </>
    );
}

export default BaseWrap;