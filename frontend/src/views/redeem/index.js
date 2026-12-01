import React, { useEffect, useState } from "react";

import "../../styles/pages/redeem";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import { useSiteFlags } from "../../stores/siteFlags";
import { PaymentMaintenance } from "../upgrades/paymentmethods";

import { SITE_NAME, T } from "../../i18n";
import { redeemedText, redeemErrorText } from "./text";

export default function RedeemGiftCard() {
    const { user, refresh } = useAuthStore();
    const { apiUrl } = useConfigStore();
    const { ready, on } = useSiteFlags();

    const [code, setCode] = useState("");
    const [status, setStatus] = useState(null);   // null | "error" | "success"
    const [message, setMessage] = useState("");
    const [credit, setCredit] = useState(null);
    const [busy, setBusy] = useState(false);

    useEffect(() => {
        document.title = T("Purchasing.RedeemGameCard:Heading.RedeemRobloxCodes") + " - " + SITE_NAME;
        if (!user) { window.location.href = "/login?returnUrl=" + encodeURIComponent("/redeem"); return; }
        apiCall(apiUrl("billing", "/v1/credit"), { method: "GET" }).then(setCredit).catch(() => setCredit({ balanceText: "$0.00" }));
    }, []);

    const handleSubmit = async e => {
        e.preventDefault();
        if (!code.trim() || busy) return;
        setBusy(true);
        try {
            const r = await apiCall(apiUrl("billing", "/v1/gamecard/redeem"), { method: "POST", body: JSON.stringify({ pinCode: code.trim() }) });
            setStatus("success");
            setMessage(redeemedText(r));
            setCredit({ balance: r.balance, balanceText: r.balanceText });
            setCode("");
            if (r.robuxAdded) refresh(); // the robux in the header
        } catch (err) {
            setStatus("error");
            setMessage(redeemErrorText(err));
        } finally {
            setBusy(false);
        }
    };

    if (ready && !on("FFlagPaymentsEnabled")) return <PaymentMaintenance />;

    const closed = ready && !on("FFlagGiftCardRedeemEnabled") && !on("FFlagPromoCodesEnabled") && !on("FFlagToyCodesEnabled");

    return (
        <div className="redeem-gift-card">
            <div className="row">
                <div className="col-xs-12">
                    <h1 className="page-header">
                        {T("Purchasing.RedeemGameCard:Heading.RedeemRobloxCodes")}
                    </h1>
                </div>

                <div className="col-xs-12 col-sm-6">
                    <h4>
                        {T("Purchasing.RedeemGameCard:Action.RedeemGiftCardOrItemOrPromoCodeInstructions")}
                    </h4>

                    {closed && <p className="text-error">{T("Rophix.Checkout:Label.RedeemingDisabled")}</p>}

                    <form onSubmit={handleSubmit} autoComplete="off">
                        <div className={`form-group ${status === "error" ? "form-has-error" : status === "success" ? "form-has-success" : ""}`}>
                            <label htmlFor="code">
                                {T("Authentication.TwoStepVerification:Label.Code")}
                            </label>

                            <input
                                id="code"
                                type="text"
                                className="input-field form-control"
                                placeholder={T("Authentication.CrossDevice:Label.EnterCodeTextBox")}
                                value={code}
                                maxLength={40}
                                disabled={closed}
                                onChange={e => {
                                    setCode(e.target.value);
                                    setStatus(null);
                                    setMessage("");
                                }}
                                autoComplete="off"
                            />
                            {message && <p className="form-control-label">{message}</p>}
                        </div>

                        <button type="submit" className="btn-cta-md btn-primary-md" disabled={!code.trim() || busy || closed}>
                            {T("Feature.PaymentRedeem:Action.Redeem")}
                        </button>
                    </form>

                    <p className="text-muted redeem-legal">
                        {T("Rophix.Economy:Label.ByRedeemingYourCodeYouAgree")}
                    </p>

                    <div className="redeem-credit">
                        <strong>{T("Purchasing.RedeemGameCard:Label.AvailableCreditWithColon")}</strong>{" "}
                        {credit ? credit.balanceText : ""}
                        {credit && credit.balance > 0 && (
                            <div className="redeem-spend">
                                <a className="text-link" href="/upgrades/robux">{T("Rophix.Checkout:Label.SpendCreditOnRobux")}</a>
                            </div>
                        )}
                    </div>
                </div>

                <div className="col-xs-12 col-sm-6 redeem-info">
                    <h4>
                        {T("Purchasing.RedeemGameCard:Heading.AdditionalInfo")}
                    </h4>

                    <a href="/giftcards">
                        {T("Purchasing.RedeemGameCard:Label.HowToRedeemGiftCards")}
                    </a>

                    <a href="/help">
                        {T("Purchasing.RedeemGameCard:Label.MoreHelpOnGiftCardsLinkText")}
                    </a>

                    <a href="/help">
                        {T("Purchasing.RedeemGameCard:Label.HowToRedeemVirtualItemCodes")}
                    </a>

                    <a href="/help">
                        {T("Purchasing.RedeemGameCard:Label.HowToRedeemPromoCodes")}
                    </a>

                    <a href="/safety">
                        {T("Rophix.Economy:Label.LearnAboutRobloxSafety")}
                    </a>
                </div>
            </div>
        </div>
    );
}
