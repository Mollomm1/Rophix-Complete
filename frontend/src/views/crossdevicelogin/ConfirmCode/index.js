import React, { useState } from "react";

import "../../../styles/pages/crossdevicelogin/ConfirmCode";
import { useAuthStore, apiCall } from "../../../stores/AuthStore";
import { useConfigStore } from "../../../stores/ConfigStore";
import SystemFeedback, { useSystemFeedback } from "../../../components/common/systemFeedback";

import { T } from "../../../i18n";
export default function ConfirmCode() {
    const [code, setCode] = useState("");
    const auth = useAuthStore();
    const { apiUrl } = useConfigStore();
    const [linked, setLinked] = useState(null);
    const [busy, setBusy] = useState(false);
    const [alert, flash] = useSystemFeedback();

    const post = (path, body) => apiCall(apiUrl("auth", "/auth-token-service/v1/login/" + path), { method: "POST", body: JSON.stringify(body) });

    const handleCodeChange = (e) => {
        const value = e.target.value
            .toUpperCase()
            .replace(/[^A-Z0-9]/g, "")
            .slice(0, 6);

        setCode(value);
    };

    const handleSubmit = async (e) => {
        e.preventDefault();

        if (code.length !== 6 || busy) {
            return;
        }

        setBusy(true);
        try {
            setLinked(await post("enterCode", { code }));
        } catch (err) {
            flash(T("Rophix.Login:Label.CodeIsInvalidOrExpired"), "warning");
        } finally {
            setBusy(false);
        }
    };

    const confirm = async () => {
        setBusy(true);
        try {
            await post("validateCode", { code: linked.code });
            setLinked(null);
            setCode("");
            flash(T("Rophix.Login:Label.DeviceLoggedIn"));
        } catch (err) {
            setLinked(null);
            flash(T("Rophix.Login:Label.CodeIsInvalidOrExpired"), "warning");
        } finally {
            setBusy(false);
        }
    };

    const cancel = async () => {
        const c = linked.code;
        setLinked(null);
        setCode("");
        try { await post("cancel", { code: c }); } catch (err) {}
    };

    return (
        <div id="cross-device-login-confirm-code-web-app">
            <SystemFeedback alert={alert} />
            <div>
                <h1 className="enter-code-title">{T("Rophix.Account:Label.QuickLogin")}</h1>

                <div className="content">
                    <div className="enter-code-container">
                        <h2 className="font-header-2">
                            {T("Authentication.CrossDevice:Heading.SigninAnotherDevice")}
                        </h2>

                        <p className="quick-sign-in-lead text-default">
                            {T("Rophix.Login:Label.ToSignInAs")}{" "}
                            <span className="quick-sign-in-username">
                                {auth.user.username}
                            </span>{" "}
                            {T("Rophix.Login:Label.OnANewDevice")}
                        </p>

                        <ol className="enter-code-list quick-sign-in-instruction-list text-default">
                            <li>{T("Authentication.CrossDevice:Label.SigninInstructionOne")}</li>
                            <li>{T("Rophix.Login:Label.2SelectAnotherLoggedInDevice")}</li>
                            <li>{T("Authentication.CrossDevice:Label.SigninInstructionThree")}</li>
                        </ol>

                        {linked ? (
                        <div className="quick-sign-in-form">
                            <p className="text-default">
                                {T("Rophix.Login:Label.LogInOn")} <b>{linked.deviceInfo}</b>?
                            </p>
                            <div className="quick-sign-in-field-row">
                                <button
                                    type="button"
                                    className="btn-cta-md btn-primary-md btn-min-width"
                                    disabled={busy}
                                    onClick={confirm}
                                >
                                    {T("Authentication.Login:Action.LogInCapitalized")}
                                </button>
                                <button
                                    type="button"
                                    className="btn-control-md btn-min-width"
                                    disabled={busy}
                                    onClick={cancel}
                                >
                                    {T("Authentication.Login:Action.Cancel")}
                                </button>
                            </div>
                        </div>
                        ) : (
                        <form
                            className="quick-sign-in-form"
                            onSubmit={handleSubmit}
                        >
                            <div className="quick-sign-in-field-row">
                                <input
                                    className="quick-sign-in-input input-field form-control"
                                    type="text"
                                    placeholder={T("Authentication.CrossDevice:Label.EnterCodeTextBox")}
                                    value={code}
                                    maxLength={6}
                                    onChange={handleCodeChange}
                                />

                                <button
                                    type="submit"
                                    className="quick-sign-in-confirm-btn btn-cta-md btn-primary-md btn-min-width"
                                    disabled={code.length !== 6 || busy}
                                >
                                    {T("CommonUI.Controls:Action.Continue")}
                                </button>
                            </div>
                        </form>
                        )}

                        <p className="quick-sign-in-disclaimer muted">
                            {T("Authentication.CrossDevice:Label.QuickSignInWarning")}
                        </p>
                    </div>
                </div>
            </div>
        </div>
    );
}