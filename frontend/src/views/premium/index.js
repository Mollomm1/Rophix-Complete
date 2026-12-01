import React, { useEffect, useState } from "react";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Modal from "../../components/common/modal";
import "../../styles/pages/premium.css";

import { T, SITE_NAME } from "../../i18n";
const PLANS = [
	{ price: "$4.99", robux: 450 },
	{ price: "$9.99", robux: 1000 },
	{ price: "$19.99", robux: 2200 },
];

const PERKS = [
	{ title: T("Feature.Premium:Label.GetMoreRobux"), text: T("Feature.Premium:Description.GetMoreRobux") },
	{ title: T("Feature.Premium:Label.SellMore"), text: T("Feature.Premium:Description.SellMoreItems") },
	{ title: T("Feature.Premium:Label.Trade"), text: T("Feature.Premium:Description.Trade") },
];

export default function Premium() {
	const { user } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const [premium, setPremium] = useState(false);
	const [notice, setNotice] = useState(false);

	useEffect(() => {
		document.title = "Premium - " + SITE_NAME;
		if (!user) return;
		apiCall(apiUrl("premiumfeatures", "/v1/users/" + user.id + "/validate-membership"), { method: "GET" })
			.then(r => setPremium(r === true)).catch(() => setPremium(false));
	}, [user && user.id]);

	function buy(p) {
		if (!user) { window.location.href = "/login?returnUrl=" + encodeURIComponent("/premium/membership"); return; }
		window.location.href = "/upgrades/paymentmethods?ap=premium-" + p.robux;
	}

	return (
		<div id="premium-page" className="premium-page">
			<div className="row premium-container">
				<div className="page-top">
					<span className="robux-man" />
					<div className="top-header">
						<span className="icon-container icon-white-premium-medium" />
						<h1 className="premium-header">{T("Feature.Premium:Heading.RobloxPremium")}</h1>
						<div className="top-subtitle">
							{T("Feature.Premium:Description.RobloxPremiumSubtitle")}
						</div>
					</div>
				</div>
				<div className="page-content">
					<div className="premium-card-container">
						<ul className="premium-card-list">
							{PLANS.map(p => (
								<li key={p.robux} className="premium-card-item">
									<div className={"premium-card" + (premium ? " subscribed" : "")}>
										<div className="premium-card-top text-info">
											<div className="top-text">
												<h3 className="inline-text">{p.price}<span>{T("Feature.PaymentRedeem:Label.PerMonth")}</span></h3>
											</div>
										</div>
										<div className="premium-card-body">
											<div className="price font-bold">
												<span className="icon-robux-gray" />
												<h2 className="inline-text">{p.robux}<span className="font-small">{T("Feature.PaymentRedeem:Label.PerMonth")}</span></h2>
											</div>
											<div className="premium-card-footer">
												{premium
													? <a className="btn-control-lg disabled">{T("Feature.Subscription:Text.Subscribed")}</a>
													: <a className="btn-growth-lg" onClick={() => buy(p)}>{T("Feature.Premium:Action.BuyNow")}</a>}
											</div>
										</div>
									</div>
								</li>
							))}
						</ul>
					</div>
					<h3 className="perks-header">{T("Feature.Premium:Heading.EvenMoreFeatures")}</h3>
					<div className="perks">
						<div className="perks-panel">
							<ul>
								{PERKS.map(k => (
									<li key={k.title}>
										<div className="perk-item">
											<span className="icon-success" />
											<p className="perk-title font-header-2">{k.title}</p>
										</div>
										<div className="perk-item">
											<p className="perk-description">{k.text}</p>
										</div>
									</li>
								))}
							</ul>
						</div>
					</div>
					<div>
						<p className="text-footer legal-text-holder legal-text-margin-bottom">
							{T("Rophix.Economy:Label.IfYouAreUnder18Make")} <a href="/info/terms" className="text-link">{T("Feature.IdVerification:Description.TermsOfUse")}</a> {T("Rophix.Economy:Label.And")} <a href="/info/privacy" className="text-link">{T("Feature.IdVerification:Description.PrivacyPolicy")}</a>{T("Rophix.Economy:Label.YouCanCancelAtAnyTime")} <a href="/my/account#!/billing" className="text-link">{T("Rophix.Economy:Label.BillingTab")}</a> {T("Rophix.Economy:Label.OfTheSettingPageIfYou")}
						</p>
					</div>
				</div>
			</div>
			{notice && (
				<Modal title={T("Feature.Premium:Heading.RobloxPremium")} onClose={() => setNotice(false)}
					footer={<button type="button" className="btn-control-md" onClick={() => setNotice(false)}>{T("CommonUI.Controls:Action.OK")}</button>}>
					<p>{T("Rophix.Economy:Label.PremiumPurchasesArenTAvailableYet")}</p>
				</Modal>
			)}
		</div>
	);
}
