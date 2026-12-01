import React, { useState } from "react";
import "../../../styles/pages/upgrades/robux"
const ROBUX_PACKAGES = [
    {
        price: "$4.99",
        robux: "400",
        premiumRobux: "450"
    },
    {
        price: "$9.99",
        robux: "800",
        premiumRobux: "1,000"
    },
    {
        price: "$19.99",
        robux: "1,700",
        premiumRobux: "2,200"
    }
];

import { T } from "../../../i18n";
const VALUE_PACKAGES = [
    {
        price: "$49.99",
        robux: "4,500"
    },
    {
        price: "$99.99",
        robux: "10,000"
    }
];

export default function Robux() {
    const [showMore, setShowMore] = useState(false);

    const handleBuy = (type, product) => {
        if (type === "subscription") { window.location.href = "/premium/membership"; return; }
        window.location.href = "/upgrades/paymentmethods?ap=" + String(product.robux).replace(/,/g, "");
    };

    return (
        <div id="robux-page" className="robux-page">
            <div className="row">
                <div className="premium-container">
                    <div className="row premium-container">
                        <div className="page-top">
                            <span className="robux-man" />

                            <div className="top-header">
                                <h1>{T("CommonUI.Controls:Action.BuyRobux")}</h1>

                                <div className="top-subtitle">
                                    {T("Rophix.Economy:Label.GetRobuxToPurchaseUpgradesFor")}{" "}
                                    <a
                                        href="https://en.help.roblox.com/hc/en-us/articles/203313200-How-to-Get-Robux/"
                                        className="text-link"
                                    >
                                        {T("Rophix.Economy:Label.RobuxHelpPage")}
                                    </a>
                                    .
                                    <br />
                                    {T("Rophix.Economy:Label.PurchaseRobloxPremiumToGetMore")}{" "}
                                    <a
                                        href="/premium/membership?ctx=leftnav"
                                        className="text-link"
                                    >
                                        {T("Rophix.Economy:Label.LearnMoreHere")}
                                    </a>
                                    .
                                </div>
                            </div>
                        </div>

                        <div className="page-content">
                            <div className="robux-table">
                                <div className="robux-head-group">
                                    <div className="robux-head">
                                        &nbsp;
                                    </div>

                                    <div className="robux-head robux-head-40-percent">
                                        <div className="font-header-1">
                                            {T("CommonUI.Controls:Action.BuyRobux")}
                                        </div>
                                    </div>

                                    <div className="robux-head robux-head-40-percent">
                                        <div className="font-header-1">
                                            {T("Feature.Premium:Label.Subscribe")}
                                        </div>

                                        <a
                                            href="/premium/membership?ctx=leftnav"
                                            className="text-link"
                                        >
                                            {T("Feature.Premium:Label.AndGetMore")}
                                        </a>
                                    </div>
                                </div>

                                <div className="robux-body">
                                    {ROBUX_PACKAGES.map(product => (
                                        <div
                                            className="robux-row"
                                            key={product.price}
                                        >
                                            <div className="robux-cell">
                                                <span className="font-header-1">
                                                    {product.price}
                                                </span>
                                            </div>

                                            <div className="robux-cell">
                                                <div className="robux-button-container robux-downsell">
                                                    <button
                                                        type="button"
                                                        className="btn-control-md btn-full-width"
                                                        onClick={() =>
                                                            handleBuy(
                                                                "normal",
                                                                product
                                                            )
                                                        }
                                                    >
                                                        <span className="icon-robux-gray" />

                                                        <h4 className="inline-text">
                                                            {product.robux}
                                                        </h4>
                                                    </button>
                                                </div>
                                            </div>

                                            <div className="robux-cell">
                                                <div className="robux-button-container robux-upsell">
                                                    <button
                                                        type="button"
                                                        className="btn-growth-md btn-full-width unsubscribed"
                                                        onClick={() =>
                                                            handleBuy(
                                                                "subscription",
                                                                product
                                                            )
                                                        }
                                                    >
                                                        <span className="icon-robux-white" />

                                                        <h4 className="inline-text">
                                                            {product.premiumRobux}
                                                            <span className="font-small">
                                                                {T("Feature.PaymentRedeem:Label.PerMonth")}
                                                            </span>
                                                        </h4>
                                                    </button>
                                                </div>
                                            </div>
                                        </div>
                                    ))}
                                </div>
                            </div>

                            {!showMore && (
                                <div className="more-robux-button">
                                    <button
                                        type="button"
                                        className="btn-control-md btn-full-width"
                                        onClick={() => setShowMore(true)}
                                    >
                                        {T("Feature.Premium:Label.WantMoreRobux")}
                                    </button>
                                </div>
                            )}

                            {showMore && (
                                <div>
                                    <div className="robux-table">
                                        <div className="robux-head-group">
                                            <div className="robux-head">
                                                &nbsp;
                                            </div>

                                            <div className="robux-head robux-head-40-percent">
                                                <div className="font-header-1">
                                                    {T("Feature.Premium:Label.ValuePacks")}
                                                </div>
                                            </div>

                                            <div className="robux-head robux-head-40-percent" />
                                        </div>

                                        <div className="robux-body">
                                            {VALUE_PACKAGES.map(product => (
                                                <div
                                                    className="robux-row"
                                                    key={product.price}
                                                >
                                                    <div className="robux-cell">
                                                        <span className="font-header-1">
                                                            {product.price}
                                                        </span>
                                                    </div>

                                                    <div className="robux-cell">
                                                        <div className="robux-button-container robux-downsell">
                                                            <button
                                                                type="button"
                                                                className="btn-control-md btn-full-width"
                                                                onClick={() =>
                                                                    handleBuy(
                                                                        "value",
                                                                        product
                                                                    )
                                                                }
                                                            >
                                                                <span className="icon-robux-gray" />

                                                                <h4 className="inline-text">
                                                                    {product.robux}
                                                                </h4>
                                                            </button>
                                                        </div>
                                                    </div>

                                                    <div className="robux-cell">
                                                        <div className="robux-button-container robux-upsell" />
                                                    </div>
                                                </div>
                                            ))}
                                        </div>
                                    </div>
                                </div>
                            )}

                            <div>
                                <p className="text-footer legal-text-holder">
                                    {T("Rophix.Economy:Label.WhenYouBuyRobuxYouReceive")}{" "}
                                    <a
                                        href="/info/privacy"
                                        className="text-link"
                                    >
                                        {T("Feature.IdVerification:Description.PrivacyPolicy")}
                                    </a>
                                    {T("Rophix.Economy:Label.YouCanCancelAtAnyTime2")}{" "}
                                    <a
                                        href="/my/account#!/billing"
                                        className="text-link"
                                    >
                                        {T("Rophix.Economy:Label.BillingTab")}
                                    </a>{" "}
                                    {T("Rophix.Economy:Label.OfTheSettingPageIfYou2")}{" "}
                                    <a
                                        href="/info/terms"
                                        className="text-link"
                                    >
                                        {T("Feature.IdVerification:Description.TermsOfUse")}
                                    </a>{" "}
                                    {T("Rophix.Economy:Label.ForOtherLimitations")}
                                </p>
                            </div>
                        </div>
                    </div>
                </div>
            </div>
        </div>
    );
}