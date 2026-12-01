import React, { useEffect, useRef, useState } from "react";

import "../../styles/pages/login";
import { useLayoutStore } from "../../stores/LayoutStore";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Modal from "../../components/common/modal";

import { T } from "../../i18n";
import { takeDiscordError } from "./discordError";
function isPhoneNumber(v) {
	if (!v || v.length < 4) return false;
	return /\d/.test(v) ? /^[\d|\W|_]+$/.test(v) : false; // ported check
}

function getSafeReturnUrl() {
	try {
		const q = new URLSearchParams(window.location.search).get("ReturnUrl");
		if (q && q.startsWith("/") && !q.startsWith("//")) return q;
	} catch (e) {}
	return "/home";
}

export default function Login() {
    const l = useLayoutStore();
    const auth = useAuthStore();
    const [username, setUsername] = useState("");
    const [password, setPassword] = useState("");
    const [submitting, setSubmitting] = useState(false);
    const [error, setError] = useState(takeDiscordError);
    const { apiUrl } = useConfigStore();
    const [quick, setQuick] = useState(null);
    const quickRef = useRef(null);
    useEffect(() => {
        l.setLoginBtnVisible(false);

        return () => {
            l.setLoginBtnVisible(true);
        };
    }, []);

    const quickPost = (path, body) => apiCall(apiUrl("auth", "/auth-token-service/v1/login/" + path), { method: "POST", body: body ? JSON.stringify(body) : undefined });

    const startQuick = async () => {
        setQuick({ status: "Loading" });
        try {
            const t = await quickPost("create");
            quickRef.current = t;
            setQuick({ code: t.code, privateKey: t.privateKey, status: t.status });
        } catch (err) {
            setQuick({ status: "Error", error: T("Authentication.SignUp:Response.UnknownError") });
        }
    };

    const closeQuick = () => {
        const t = quickRef.current;
        quickRef.current = null;
        setQuick(null);
        if (t) quickPost("cancel", { code: t.code, privateKey: t.privateKey }).catch(() => {});
    };

    useEffect(() => {
        if (!quick || !quick.code || quick.status === "Error") return;
        const t = quickRef.current;
        const timer = setInterval(async () => {
            if (quickRef.current !== t) return;
            try {
                const s = await quickPost("status", { code: t.code, privateKey: t.privateKey });
                if (quickRef.current !== t) return;
                if (s.status === "Validated") {
                    clearInterval(timer);
                    quickRef.current = null;
                    const back = getSafeReturnUrl();
                    await auth.login(t.code, t.privateKey, "AuthToken");
                    window.location.href = back;
                } else if (s.status === "Cancelled") {
                    quickRef.current = null;
                    setQuick({ status: "Error", error: T("Rophix.Login:Label.LoginWasCancelled") });
                } else setQuick(q => q && { ...q, status: s.status, name: s.accountName });
            } catch (err) {
                if (quickRef.current !== t) return;
                quickRef.current = null;
                setQuick({ status: "Error", error: T("Rophix.Login:Label.CodeExpiredPleaseTryAgain") });
            }
        }, 3000);
        return () => clearInterval(timer);
    }, [quick && quick.code]);

    useEffect(() => () => {
        const t = quickRef.current;
        if (t) quickPost("cancel", { code: t.code, privateKey: t.privateKey }).catch(() => {});
    }, []);

    const handleSubmit = async e => {
        e.preventDefault();
        if (submitting) return;

        const credential = username;
        if (!credential || !password) {
            setError(T("Authentication.SignUp:Response.UsernamePasswordRequired"));
            return;
        }

        let enteredType = "Username";
        if (credential.indexOf("@") > -1) enteredType = "Email";
        else if (isPhoneNumber(credential)) enteredType = "PhoneNumber";

        setSubmitting(true);
        setError("");

        try {
            const back = getSafeReturnUrl();
            await auth.login(credential, password, "Username");
            window.location.href = back;
        } catch (err) {
            const code = err && err.code;
            if (code === 8 || enteredType !== "Username") setError(T("Rophix.Login:Label.PleaseLogInWithYourUsername"));
            else if (code === 7) setError(T("Authentication.Login:Response.TooManyAttemptsPleaseWait"));
            else setError((err && err.message) || T("Authentication.SignUp:Response.UnknownError"));
        } finally {
            setSubmitting(false);
        }
    };

    return (
        <div id="login-container" className="login-container">
            <div id="login-base">
                <div className="section-content login-section">
                    <h2 className="login-header">
                        {T("Authentication.Login:Heading.LoginRoblox")}
                    </h2>

                    <div id="login-form">
                        <div className="login-form-container">
                            <form
                                className="login-form"
                                role="form"
                                name="loginForm"
                                onSubmit={handleSubmit}
                            >
                                <div className="form-group username-form-group">
                                    <input
                                        id="login-username"
                                        name="username"
                                        type="text"
                                        className="form-control input-field"
                                        placeholder={T("Authentication.Login:Label.UsernameEmailPhone")}
                                        autoComplete="username"
                                        value={username}
                                        onChange={e => {
                                            setUsername(e.target.value);
                                            setError("");
                                        }}
                                        disabled={submitting}
                                    />
                                </div>

                                <div className="form-group password-form-group">
                                    <input
                                        id="login-password"
                                        name="password"
                                        type="password"
                                        className="form-control input-field"
                                        placeholder={T("Authentication.Login:Label.Password")}
                                        autoComplete="current-password"
                                        value={password}
                                        onChange={e => {
                                            setPassword(e.target.value);
                                            setError("");
                                        }}
                                        disabled={submitting}
                                    />

                                    <p className="form-control-label xsmall text-error login-error">
                                        {error}
                                    </p>
                                </div>

                                <div>
                                    <button
                                        id="login-button"
                                        type="submit"
                                        className="btn-full-width login-button btn-secondary-md"
                                        disabled={submitting}
                                    >
                                        {submitting
                                            ? T("Rophix.Login:Label.LoggingIn")
                                            : T("Authentication.Login:Action.LogInCapitalized")}
                                    </button>
                                </div>

                                {submitting && (
                                    <div className="spinner spinner-sm spinner-no-margin spinner-block" />
                                )}

                                <div className="text-center forgot-credentials-link">
                                    <a
                                        id="forgot-credentials-link"
                                        className="text-link"
                                        href="/login/forgot-password-or-username"
                                    >
                                        {T("Authentication.Login:Action.ForgotPasswordOrUsernameQuestionCapitalized")}
                                    </a>
                                </div>
                            </form>

                            <div>
                                <div className="fb-divider-container">
                                    <div className="rbx-divider fb-divider" />

                                    <div className="divider-text-container">
                                        <span className="divider-text xsmall">
                                            {T("Authentication.Login:Label.LoginWithYour")}
                                        </span>
                                    </div>
                                </div>

                                <button
                                    id="cross-device-login-button"
                                    type="button"
                                    className="btn-full-width btn-control-md cross-device-login-button"
                                    onClick={startQuick}
                                >
                                    <span>{T("Authentication.Login:Action.AnotherLoggedInDevice")}</span>
                                </button>

                                {/* same look as the signup page's "Continue with Discord" button */}
                                <a
                                    id="discord-login-button"
                                    className="btn-primary-md btn-full-width discord-override discord-login-button"
                                    href={apiUrl("auth", "/v1/login/discord") + "?returnUrl=" + encodeURIComponent(getSafeReturnUrl())}
                                >
                                    <span className="discord-icon">
                                        <svg viewBox="0 0 24 24" fill="white" width="32" height="32" aria-hidden="true">
                                            <path d="M19.73 5.1A19.3 19.3 0 0 0 15 3.64a13.5 13.5 0 0 0-.61 1.25 18 18 0 0 0-4.78 0A13.5 13.5 0 0 0 9 3.64a19.3 19.3 0 0 0-4.74 1.47C1.25 9.53.44 13.85.84 18.11a19.4 19.4 0 0 0 5.81 2.94c.47-.64.89-1.33 1.25-2.05-.69-.26-1.35-.58-1.97-.96.17-.13.33-.26.49-.4a13.8 13.8 0 0 0 11.16 0c.16.14.32.27.49.4-.62.38-1.28.7-1.97.96.36.72.78 1.41 1.25 2.05a19.3 19.3 0 0 0 5.81-2.94c.47-4.95-.8-9.23-3.43-13.01ZM8.02 14.86c-1.09 0-1.98-.99-1.98-2.21s.87-2.21 1.98-2.21 2 1 1.98 2.21c0 1.22-.87 2.21-1.98 2.21Zm7.96 0c-1.09 0-1.98-.99-1.98-2.21s.87-2.21 1.98-2.21 2 1 1.98 2.21c0 1.22-.87 2.21-1.98 2.21Z" />
                                        </svg>
                                        <span className="discord-login-text">{T("Rophix.Login:Label.ContinueWithDiscord")}</span>
                                    </span>
                                </a>
                            </div>
                        </div>
                    </div>
                </div>
            </div>

            {quick && (
                <Modal title={T("Authentication.Login:Action.DeviceCode")} onClose={closeQuick} className="cross-device-login-modal">
                    {quick.status === "Loading" ? (
                        <div className="spinner spinner-default" />
                    ) : quick.status === "Error" ? (
                        <div className="text-center">
                            <p className="text-error">{quick.error}</p>
                            <button type="button" className="btn-secondary-md" onClick={startQuick}>{T("Rophix.Login:Label.GetNewCode")}</button>
                        </div>
                    ) : (
                        <div className="text-center">
                            <p className="text-default">{T("Rophix.Login:Label.EnterThisCodeOnYourLogged")}</p>
                            <p className="text-emphasis">{window.location.host}/crossdevicelogin/ConfirmCode</p>
                            <h2 className="cross-device-login-code">{quick.code}</h2>
                            <p className="text-secondary xsmall">
                                {quick.status === "UserLinked"
                                    ? T("Rophix.Login:Label.WaitingForDevice", { device: quick.name || T("Rophix.Login:Label.YourOtherDevice") })
                                    : T("Rophix.Login:Label.WaitingForCode")}
                            </p>
                        </div>
                    )}
                </Modal>
            )}
        </div>
    );
}