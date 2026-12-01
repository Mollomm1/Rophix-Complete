import React, { useEffect, useState } from "react";
import "../../../styles/pages/login/forgot-password-or-username";
import PHONE_PREFIXES from "../../../utils/phonePrefixes";
import { apiCall } from "../../../stores/AuthStore";
import { useConfigStore } from "../../../stores/ConfigStore";
import Thumb from "../../../components/common/thumb";
import { takeDiscordError } from "../discordError";

import { T } from "../../../i18n";

// email and phone recovery aren't wired up yet: only resetting with Discord is offered
const EMAIL_PHONE_ENABLED = false;

const DISCORD_PATH = "M19.73 5.1A19.3 19.3 0 0 0 15 3.64a13.5 13.5 0 0 0-.61 1.25 18 18 0 0 0-4.78 0A13.5 13.5 0 0 0 9 3.64a19.3 19.3 0 0 0-4.74 1.47C1.25 9.53.44 13.85.84 18.11a19.4 19.4 0 0 0 5.81 2.94c.47-.64.89-1.33 1.25-2.05-.69-.26-1.35-.58-1.97-.96.17-.13.33-.26.49-.4a13.8 13.8 0 0 0 11.16 0c.16.14.32.27.49.4-.62.38-1.28.7-1.97.96.36.72.78 1.41 1.25 2.05a19.3 19.3 0 0 0 5.81-2.94c.47-4.95-.8-9.23-3.43-13.01ZM8.02 14.86c-1.09 0-1.98-.99-1.98-2.21s.87-2.21 1.98-2.21 2 1 1.98 2.21c0 1.22-.87 2.21-1.98 2.21Zm7.96 0c-1.09 0-1.98-.99-1.98-2.21s.87-2.21 1.98-2.21 2 1 1.98 2.21c0 1.22-.87 2.21-1.98 2.21Z";

function DiscordLogo({ size, color }) {
    return (
        <svg viewBox="0 0 24 24" fill={color} width={size} height={size} aria-hidden="true">
            <path d={DISCORD_PATH} />
        </svg>
    );
}

function backFromDiscord() {
    try { return new URLSearchParams(window.location.search).get("discord") === "1"; } catch (e) { return false; }
}

const DISCORD_SERVER = "https://discord.gg/9ffrHPB5SK";

// verify with Discord, then the bot DMs every username linked to that Discord account
function DiscordUsernames() {
    const { apiUrl } = useConfigStore();
    const [error] = useState(takeDiscordError);
    const [sent] = useState(() => {
        try {
            const url = new URL(window.location.href);
            if (url.searchParams.get("discordSent") !== "1") return false;
            url.searchParams.delete("discordSent");
            window.history.replaceState(window.history.state, "", url.pathname + url.search + url.hash);
            return true;
        } catch (e) { return false; }
    });

    return (
        <div className="discord-reset">
            <div className="discord-reset-logo">
                <DiscordLogo size={120} color="#5865F2" />
            </div>

            {sent ? (
                <p className="discord-reset-text discord-reset-sent">{T("Rophix.Login:Label.UsernamesSent")}</p>
            ) : (
                <>
                    <p className="discord-reset-text">{T("Rophix.Login:Label.UsernamesByDm")}</p>
                    <p className="discord-reset-text discord-reset-hint">
                        {T("Rophix.Login:Label.UsernamesDmHint")}{" "}
                        <a className="text-link" href={DISCORD_SERVER} target="_blank" rel="noreferrer">{T("Rophix.Login:Action.JoinOurDiscord")}</a>
                    </p>
                    <a
                        id="discord-usernames-button"
                        className="btn-primary-md btn-full-width discord-override discord-login-button"
                        href={apiUrl("auth", "/v1/username-recovery/discord")}
                    >
                        <span className="discord-icon">
                            <DiscordLogo size={22} color="white" />
                            <span className="discord-login-text">{T("Rophix.Login:Label.ContinueWithDiscord")}</span>
                        </span>
                    </a>
                </>
            )}

            <p className="form-control-label error-message discord-reset-error">{error}</p>
        </div>
    );
}

// verify with Discord, choose one of its accounts, set a new password (then you're signed in)
function DiscordReset({ isUsernameSelected }) {
    const { apiUrl } = useConfigStore();
    const [error, setError] = useState(takeDiscordError);
    const [accounts, setAccounts] = useState(backFromDiscord() ? null : undefined); // undefined: not verified yet, null: loading
    const [defaultId, setDefaultId] = useState(0);
    const [chosen, setChosen] = useState(null);
    const [password, setPassword] = useState("");
    const [confirm, setConfirm] = useState("");
    const [busy, setBusy] = useState(false);

    useEffect(() => {
        if (accounts !== null) return;
        apiCall(apiUrl("auth", "/v1/password-reset/discord/accounts"))
            .then(r => {
                const list = (r && r.accounts) || [];
                setAccounts(list);
                setDefaultId((r && r.defaultUserId) || 0);
                if (list.length === 1) setChosen(list[0]); // nothing to choose
            })
            .catch(e => {
                setAccounts(undefined); // back to the start: verify again
                setError((e && e.message) || T("Rophix.Login:Label.DiscordError.expired"));
            });
    }, []);

    const submit = async e => {
        e.preventDefault();
        if (busy || !chosen) return;
        if (password.length < 8) { setError(T("Authentication.SignUp:Response.PasswordWrongShort")); return; }
        if (password !== confirm) { setError(T("Rophix.Login:Label.PasswordsDoNotMatch")); return; }
        setBusy(true);
        setError("");
        try {
            await apiCall(apiUrl("auth", "/v1/password-reset/discord/reset"), {
                method: "POST",
                body: JSON.stringify({ userId: chosen.id, password })
            });
            window.location.href = "/home"; // signed in with the new password
        } catch (err) {
            setError((err && err.message) || T("Authentication.SignUp:Response.UnknownError"));
            setBusy(false);
        }
    };

    const account = (a, onClick) => (
        <button type="button" className="discord-account" disabled={busy} onClick={onClick}>
            <span className="discord-account-thumb">
                <Thumb kind="headshot" id={a.id} size="48x48" alt={a.name} />
            </span>
            <span className="discord-account-names">
                <span className="text-emphasis">{a.displayName || a.name}</span>
                <br />
                <span className="text-secondary xsmall">@{a.name}</span>
            </span>
            {a.id === defaultId && accounts && accounts.length > 1 && (
                <span className="discord-account-default">{T("Rophix.Login:Label.DefaultAccount")}</span>
            )}
        </button>
    );

    return (
        <div className="discord-reset">
            <div className="discord-reset-logo">
                <DiscordLogo size={120} color="#5865F2" />
            </div>

            {accounts === undefined && (
                <>
                    <p className="discord-reset-text">
                        {isUsernameSelected
                            ? T("Rophix.Login:Label.ResetWithDiscordUsername")
                            : T("Rophix.Login:Label.ResetWithDiscordPassword")}
                    </p>
                    <a
                        id="discord-reset-button"
                        className="btn-primary-md btn-full-width discord-override discord-login-button"
                        href={apiUrl("auth", "/v1/password-reset/discord")}
                    >
                        <span className="discord-icon">
                            <DiscordLogo size={22} color="white" />
                            <span className="discord-login-text">{T("Rophix.Login:Label.ContinueWithDiscord")}</span>
                        </span>
                    </a>
                </>
            )}

            {accounts === null && <div className="spinner spinner-default" />}

            {accounts && !chosen && (
                <>
                    <p className="discord-reset-text">{T("Rophix.Login:Label.ChooseAccountToReset")}</p>
                    <ul className="discord-accounts">
                        {accounts.map(a => <li key={a.id}>{account(a, () => { setChosen(a); setError(""); })}</li>)}
                    </ul>
                </>
            )}

            {accounts && chosen && (
                <form className="discord-reset-form" onSubmit={submit}>
                    <ul className="discord-accounts">
                        <li>{account(chosen, () => {})}</li>
                    </ul>
                    <div className="form-group">
                        <input
                            type="password"
                            className="form-control input-field"
                            placeholder={T("Rophix.Login:Label.NewPassword")}
                            autoComplete="new-password"
                            value={password}
                            onChange={e => { setPassword(e.target.value); setError(""); }}
                            disabled={busy}
                        />
                    </div>
                    <div className="form-group">
                        <input
                            type="password"
                            className="form-control input-field"
                            placeholder={T("Rophix.Login:Label.ConfirmNewPassword")}
                            autoComplete="new-password"
                            value={confirm}
                            onChange={e => { setConfirm(e.target.value); setError(""); }}
                            disabled={busy}
                        />
                    </div>
                    <button type="submit" className="btn-full-width btn-secondary-md" disabled={busy || !password || !confirm}>
                        {T("Rophix.Login:Action.ResetPassword")}
                    </button>
                    {accounts.length > 1 && (
                        <a className="text-link footer-link" onClick={() => { setChosen(null); setPassword(""); setConfirm(""); setError(""); }}>
                            {T("Rophix.Login:Label.ChooseAnotherAccount")}
                        </a>
                    )}
                </form>
            )}

            <p className="form-control-label error-message discord-reset-error">{error}</p>
        </div>
    );
}
export default function Forgotusernameorpassword() {
    const [isUsernameSelected, setIsUsernameSelected] = useState(() => {
        try { return new URLSearchParams(window.location.search).get("tab") === "username"; } catch (e) { return false; }
    });

    const [method, setMethod] = useState("email");

    const [email, setEmail] = useState("");
    const [phone, setPhone] = useState("");

    const [phonePrefix, setPhonePrefix] = useState("+1");

    const [emailError, setEmailError] = useState("");
    const [phoneError, setPhoneError] = useState("");

    const [submitting, setSubmitting] = useState(false);

    const instructions = isUsernameSelected
        ? T("Rophix.Login:Label.EnterYourEmailToFindYour")
        : T("Authentication.ResetPassword:Description.EmailToResetPassword");

    const handleEmailSubmit = async e => {
        e.preventDefault();

        setEmailError("");

        if (!email) {
            setEmailError(T("Authentication.ResetPassword:Label.InvalidEmail"));
            return;
        }

        setSubmitting(true);

        try {
            console.log({
                type: isUsernameSelected ? "username" : "password",
                method: "email",
                email
            });
        } finally {
            setSubmitting(false);
        }
    };

    const handlePhoneSubmit = async e => {
        e.preventDefault();

        setPhoneError("");

        if (!phone) {
            setPhoneError(T("Authentication.ResetPassword:Label.InvalidPhoneNumber"));
            return;
        }

        setSubmitting(true);

        try {
            console.log({
                type: isUsernameSelected ? "username" : "password",
                method: "phone",
                phonePrefix,
                phone
            });
        } finally {
            setSubmitting(false);
        }
    };

    const toggleUsername = selected => {
        setIsUsernameSelected(selected);
        setEmailError("");
        setPhoneError("");
    };

    return (
        <div id="forgot-credentials-container">
            <div
                id="forgot-credentials"
                className="security-container security-password-container"
            >
                <h1>
                    {T("Authentication.ResetPassword:HeadingForgetPasswordOrUsername")}
                </h1>

                <div className="rbx-tabs-horizontal forgot-credentials-with-email-phone">
                    <ul
                        className="nav nav-tabs"
                        role="tablist"
                    >
                        <li
                            className={`rbx-tab ${
                                !isUsernameSelected ? "active" : ""
                            }`}
                        >
                            <a
                                className="rbx-tab-heading"
                                onClick={() => toggleUsername(false)}
                                role="tab"
                            >
                                <span className="text-lead">
                                    {T("Authentication.Login:Label.Password")}
                                </span>
                            </a>
                        </li>

                        <li
                            className={`rbx-tab ${
                                isUsernameSelected ? "active" : ""
                            }`}
                        >
                            <a
                                className="rbx-tab-heading"
                                onClick={() => toggleUsername(true)}
                                role="tab"
                            >
                                <span className="text-lead">
                                    {T("Authentication.Login:Label.Username")}
                                </span>
                            </a>
                        </li>
                    </ul>

                    {!EMAIL_PHONE_ENABLED ? (
                        <div
                            id="form-forgot-credentials"
                            className="section-content form-forgot-password-username"
                        >
                            {isUsernameSelected ? <DiscordUsernames /> : <DiscordReset isUsernameSelected={false} />}
                        </div>
                    ) : (
                    <div
                        id="form-forgot-credentials"
                        className="section-content form-forgot-password-username"
                    >
                        <div
                            className={`credentials-image ${
                                isUsernameSelected
                                    ? "username-image"
                                    : "password-image"
                            }`}
                        />

                        <div className="forgot-credentials-container">
                            {method === "email" && (
                                <>
                                    <div className="form-warning">
                                        <span className="icon-warning-orange" />

                                        <p className="text-warning form-warning-text font-caption-body">
                                            {T("Rophix.Login:Label.IfYouDidNotGiveUs")}{" "}
                                            <span className="font-caption-header">
                                                {T("Rophix.Login:Label.RealEmailAddress")}
                                            </span>{" "}
                                            {T("Rophix.Login:Label.WhenYouCreatedYourAccountWe")}
                                        </p>
                                    </div>

                                    <div>
                                        {instructions}
                                    </div>

                                    <form
                                        className="form-horizontal"
                                        role="form"
                                        onSubmit={handleEmailSubmit}
                                    >
                                        <div
                                            className={`form-group bottom-form-group ${
                                                emailError
                                                    ? "form-has-error form-has-feedback"
                                                    : ""
                                            }`}
                                        >
                                            <input
                                                id="email"
                                                name="email"
                                                type="email"
                                                className="form-control input-field"
                                                value={email}
                                                onChange={e => {
                                                    setEmail(e.target.value);
                                                    setEmailError("");
                                                }}
                                                placeholder={T("Authentication.Login:Label.Email")}
                                                autoComplete="off"
                                                disabled={submitting}
                                            />

                                            <p className="form-control-label error-message">
                                                {emailError}
                                            </p>
                                        </div>

                                        <button
                                            type="submit"
                                            className="btn-full-width btn-secondary-md"
                                            disabled={!email || submitting}
                                        >
                                            {T("CommonUI.Controls:Action.Submit")}
                                        </button>

                                        <div className="spinner spinner-sm spinner-no-margin" />

                                    </form>

                                    <div>
                                        <a
                                            className="text-link footer-link"
                                            onClick={() => setMethod("phone")}
                                        >
                                            {T("Authentication.ResetPassword:Action.PhoneToResetPassword")}
                                        </a>
                                    </div>
                                </>
                            )}

                            {method === "phone" && (
                                <>
                                    <div>
                                        {instructions}
                                    </div>

                                    <form
                                        className="form-horizontal"
                                        role="form"
                                        onSubmit={handlePhoneSubmit}
                                    >
                                        <div className="form-group">
                                            <div className="rbx-select-group phone-prefix-list">
                                                <select
                                                    className="rbx-select"
                                                    value={phonePrefix}
                                                    onChange={e =>
                                                        setPhonePrefix(
                                                            e.target.value
                                                        )
                                                    }
                                                    disabled={submitting}
                                                >
                                                    {PHONE_PREFIXES.map(
                                                        ([country, prefix]) => (
                                                            <option
                                                                key={`${country}-${prefix}`}
                                                                value={prefix}
                                                            >
                                                                {country} ({prefix})
                                                            </option>
                                                        )
                                                    )}
                                                </select>
                                            </div>
                                        </div>

                                        <div
                                            className={`input-group form-group phone-number-group bottom-form-group ${
                                                phoneError
                                                    ? "form-has-error form-has-feedback"
                                                    : ""
                                            }`}
                                        >
                                            <div className="clearfix phone-input-row">
                                                <div className="form-control input-field phone-prefix">
                                                    {phonePrefix}
                                                </div>

                                                <input
                                                    id="phone"
                                                    className="form-control input-field last-input phone-input"
                                                    name="phone"
                                                    type="tel"
                                                    placeholder={T("Authentication.ResetPassword:Placeholder.PhoneNumber")}
                                                    value={phone}
                                                    onChange={e => {
                                                        setPhone(
                                                            e.target.value
                                                        );
                                                        setPhoneError("");
                                                    }}
                                                    autoComplete="off"
                                                    maxLength="20"
                                                    required
                                                    disabled={submitting}
                                                />
                                            </div>

                                            <p className="form-control-label error-message">
                                                {phoneError}
                                            </p>
                                        </div>

                                        <button
                                            type="submit"
                                            className="btn-full-width btn-secondary-md"
                                            disabled={!phone || submitting}
                                        >
                                            {T("CommonUI.Controls:Action.Submit")}
                                        </button>

                                        <div className="spinner spinner-sm spinner-no-margin" />
                                    </form>

                                    <a
                                        className="text-link footer-link"
                                        onClick={() => setMethod("email")}
                                    >
                                        {T("Authentication.ResetPassword:Action.EmailToResetPassword")}
                                    </a>
                                </>
                            )}
                        </div>

                        <div className="captcha-container">
                            <div
                                id="captchaV2-1"
                                className="captchav2-funcaptcha-modal-body"
                            />
                        </div>
                    </div>
                    )}
                </div>
            </div>
        </div>
    );
}