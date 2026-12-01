import React, { useEffect, useState } from "react";
import "../../../styles/pages/upgrades/paymentmethods";
import { useAuthStore, apiCall } from "../../../stores/AuthStore";
import { useConfigStore } from "../../../stores/ConfigStore";
import { useSiteFlags } from "../../../stores/siteFlags";
import { SITE_NAME, T, formatDate } from "../../../i18n";
import maintenanceArt from "../../../assets/images/payments/payment-unavailable.jpg";
import robloxCardIcon from "../../../assets/images/payments/roblox-card.png";
import Thumb from "../../../components/common/thumb";
import { redeemedText, redeemErrorText } from "../../redeem/text";

export function PaymentMaintenance() {
	return (
		<div className="payment-maintenance">
			<div className="payment-maintenance-art">
				<img src={maintenanceArt} alt={T("Rophix.Checkout:Label.PaymentSystemMaintenance")} />
				<a className="payment-maintenance-back" href="/home" aria-label={T("Rophix.Checkout:Action.BackToRoblox")} />
			</div>
		</div>
	);
}

function RobloxCardBadge() {
	return <img className="payment-badge" src={robloxCardIcon} width="40" height="24" alt="" aria-hidden="true" />;
}

function CardBadge() {
	return (
		<svg className="payment-badge" width="40" height="24" viewBox="0 0 40 24" aria-hidden="true">
			<rect x="0.5" y="0.5" width="39" height="23" rx="3" fill="#fff" stroke="#b8b8b8" />
			<rect x="1" y="6" width="38" height="4" fill="#393b3d" />
			<rect x="5" y="15" width="12" height="3" rx="1" fill="#b8b8b8" />
		</svg>
	);
}

function CryptoBadge() {
	return (
		<svg className="payment-badge" width="40" height="24" viewBox="0 0 40 24" aria-hidden="true">
			<rect x="0.5" y="0.5" width="39" height="23" rx="3" fill="#fff" stroke="#b8b8b8" />
			<circle cx="20" cy="12" r="8" fill="#f7931a" />
			<text x="20" y="16" textAnchor="middle" fontSize="11" fontWeight="bold" fontFamily="Arial, sans-serif" fill="#fff">₿</text>
		</svg>
	);
}

// the "before you buy" box: what you're buying (and what you aren't)
function CheckoutWarnings() {
	return (
		<div className="checkout-warning" role="note">
			<div className="checkout-warning-title"><span className="checkout-warning-icon" aria-hidden="true">!</span>{T("Rophix.Checkout:Heading.BeforeYouBuy")}</div>
			<ul>
				<li>{T("Rophix.Checkout:Label.NotRobloxWarning")}</li>
				<li>{T("Rophix.Checkout:Label.NoCashValue")}</li>
				<li>{T("Rophix.Checkout:Label.AskAParent")}</li>
			</ul>
		</div>
	);
}

function Steps({ step }) {
	return (
		<div className="checkout-steps" aria-hidden="true">
			{[1, 2, 3].map(n => (
				<React.Fragment key={n}>
					{n > 1 && <span className={"checkout-step-line" + (step >= n ? " done" : "")} />}
					<span className={"checkout-step" + (step >= n ? " done" : "")}>{n}</span>
				</React.Fragment>
			))}
		</div>
	);
}

export default function PaymentMethods() {
	const { user, refresh } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const { ready, on, flags } = useSiteFlags();
	const query = new URLSearchParams(window.location.search);
	const productId = query.get("ap") || "";
	const stripeSession = query.get("stripe_session") || "";
	const cryptoOrder = query.get("np_order") || "";
	const [product, setProduct] = useState(null);
	const [credit, setCredit] = useState(null);        // { balance, balanceText }
	const [step, setStep] = useState(1);
	const [method, setMethod] = useState("");
	const [error, setError] = useState("");
	const [busy, setBusy] = useState(false);
	const [pin, setPin] = useState("");
	const [redeemed, setRedeemed] = useState("");      // the redeem's success message
	const [order, setOrder] = useState(null);
	const [starOpen, setStarOpen] = useState(false);
	const [starInput, setStarInput] = useState("");
	const [starError, setStarError] = useState("");
	const [star, setStar] = useState(null);            // { code, userId, name }
	const [confirming, setConfirming] = useState(!!stripeSession || !!cryptoOrder);
	const [notice, setNotice] = useState(query.get("stripe_cancelled") ? T("Rophix.Checkout:Label.CardPaymentCancelled") : query.get("np_cancelled") ? T("Rophix.Checkout:Label.CryptoPaymentCancelled") : "");
	const billing = path => apiUrl("billing", path);
	const affiliates = () => apiUrl("accountinformation", "/v1/star-code-affiliates");

	useEffect(() => {
		document.title = T("CommonUI.Controls:Action.BuyRobux") + " - " + SITE_NAME;
		if (!user) { window.location.href = "/login?returnUrl=" + encodeURIComponent(window.location.pathname + window.location.search); return; }
		apiCall(billing("/v1/products"), { method: "GET" })
			.then(r => setProduct((r.data || []).find(p => p.id === productId) || false))
			.catch(() => setProduct(false));
		loadCredit();
		apiCall(affiliates(), { method: "GET" })
			.then(a => { if (a && a.code) setStar({ code: a.code, userId: a.userId, name: a.name || "" }); })
			.catch(() => { /* checkout works without it */ });
		if (stripeSession) waitForCard(0);
		else if (cryptoOrder) waitForCrypto(0);
	}, []);

	// back from nowpayments: granted when its ipn says the payment finished, which takes a few blocks on chain (longer for bitcoin)
	function waitForCrypto(tries) {
		apiCall(billing("/v1/checkout/crypto/orders/" + encodeURIComponent(cryptoOrder)), { method: "GET" })
			.then(r => {
				if (r.status === "complete") { setOrder(r); setStep(3); setConfirming(false); refresh(); return; }
				if (r.status === "pending" && tries < 45) { setTimeout(() => waitForCrypto(tries + 1), 4000); return; }
				setConfirming(false);
				setNotice(T("Rophix.Checkout:Label.CryptoStillConfirming"));
			})
			.catch(() => { setConfirming(false); setNotice(T("Rophix.Checkout:Label.CryptoStillConfirming")); });
	}

	// back from stripe: the webhook (or this poll) grants it, usually within a few seconds
	function waitForCard(tries) {
		apiCall(billing("/v1/checkout/stripe/sessions/" + encodeURIComponent(stripeSession)), { method: "GET" })
			.then(r => {
				if (r.status === "complete") { setOrder(r); setStep(3); setConfirming(false); refresh(); return; }
				if (r.status === "pending" && tries < 30) { setTimeout(() => waitForCard(tries + 1), 2000); return; }
				setConfirming(false);
				setNotice(T("Rophix.Checkout:Label.PaymentStillPending"));
			})
			.catch(() => { setConfirming(false); setNotice(T("Rophix.Checkout:Label.PaymentStillPending")); });
	}

	function loadCredit() {
		return apiCall(billing("/v1/credit"), { method: "GET" }).then(c => { setCredit(c); return c; }).catch(() => setCredit({ balance: 0, balanceText: "$0.00" }));
	}

	if (ready && !on("FFlagPaymentsEnabled")) return <PaymentMaintenance />;
	if (!user || product === null || !credit) return <div className="checkout-page"><span className="spinner spinner-default" /></div>;
	if (product === false) {
		return (
			<div className="checkout-page">
				<div className="checkout-missing">
					<p>{T("Rophix.Checkout:Label.ProductNotFound")}</p>
					<a className="btn-secondary-md" href="/upgrades/robux">{T("CommonUI.Controls:Action.BuyRobux")}</a>
				</div>
			</div>
		);
	}

	const premium = product.kind === "Premium";
	const closed = ready && !on(premium ? "FFlagPremiumPurchasesEnabled" : "FFlagRobuxPurchasesEnabled");
	const starsOn = !ready || on("FFlagStarCodesEnabled");
	// off unless the panel sets it
	const cardOn = ready && flags && String(flags.FFlagStripeCheckoutEnabled).toLowerCase() === "true" && !!product.cardPriceText;
	// priced like the card (same currency), also off unless the panel sets it
	const cryptoOn = ready && flags && String(flags.FFlagCryptoCheckoutEnabled).toLowerCase() === "true" && !!product.cardPriceText;
	const enough = credit.balance >= product.price;
	const after = Math.max(0, credit.balance - product.price);
	const errorText = e => (e && e.message ? e.message : T("Rophix.Checkout:Label.AnErrorHasOccured"));

	async function buy() {
		setBusy(true); setError("");
		try {
			const r = await apiCall(billing(premium ? "/v1/checkout/premium" : "/v1/checkout/robux"), {
				method: "POST", body: JSON.stringify({ productId: product.id, paymentMethod: "RobloxCredit", starCode: star ? star.code : "" })
			});
			setOrder(r);
			setStep(3);
			refresh();
		} catch (e) {
			setError(errorText(e));
			loadCredit();
		} finally { setBusy(false); }
	}

	async function payByCard() {
		setBusy(true); setError("");
		try {
			const r = await apiCall(billing("/v1/checkout/stripe"), {
				method: "POST", body: JSON.stringify({ productId: product.id, starCode: star ? star.code : "" })
			});
			window.location.href = r.url;
		} catch (e) {
			setError(errorText(e));
			setBusy(false);
		}
	}

	async function payWithCrypto() {
		setBusy(true); setError("");
		try {
			const r = await apiCall(billing("/v1/checkout/crypto"), {
				method: "POST", body: JSON.stringify({ productId: product.id, starCode: star ? star.code : "" })
			});
			window.location.href = r.url;
		} catch (e) {
			setError(errorText(e));
			setBusy(false);
		}
	}

	async function redeem(e) {
		e.preventDefault();
		if (!pin.trim()) return;
		setBusy(true); setError(""); setRedeemed("");
		try {
			const r = await apiCall(billing("/v1/gamecard/redeem"), { method: "POST", body: JSON.stringify({ pinCode: pin.trim() }) });
			setRedeemed(redeemedText(r));
			setPin("");
			await loadCredit();
			if (r.robuxAdded) refresh();
		} catch (err) {
			setError(redeemErrorText(err));
		} finally { setBusy(false); }
	}

	async function addStar(e) {
		e.preventDefault();
		const code = starInput.trim();
		if (!code) return;
		setStarError("");
		try {
			const a = await apiCall(affiliates(), { method: "POST", body: JSON.stringify({ code }) });
			setStar({ code: a.code, userId: a.userId, name: a.name || "" });
			setStarOpen(false);
			setStarInput("");
		} catch (err) {
			const c = err && err.body && err.body.errors && err.body.errors[0] ? err.body.errors[0].code : null;
			setStarError(c === 1 ? T("Rophix.Checkout:Label.StarCodeInvalid") : c === 2 ? T("Rophix.Checkout:Label.OwnStarCode") : errorText(err));
		}
	}

	async function removeStar(e) {
		e.preventDefault();
		setStar(null);
		try { await apiCall(affiliates(), { method: "DELETE" }); } catch (x) { /* it's gone from this checkout either way */ }
	}

	const summary = (
		<div className="checkout-product">
			<span className="checkout-product-icon icon-robux-130x130" />
			<div className="checkout-product-text">
				<h2 className="checkout-product-name">{product.name}</h2>
				<div className="checkout-product-meta">
					{premium && <div>{T("Rophix.Checkout:Label.Monthly")}</div>}
					{premium && <div>{T("Rophix.Checkout:Label.RenewsOn", { date: formatDate(order && order.renewsOn ? order.renewsOn : product.renewsOn, { month: "numeric", day: "numeric", year: "numeric" }) })}</div>}
					<div>{T("Rophix.Checkout:Label.BalanceDue", { amount: order && order.priceText ? order.priceText : method === "Stripe" || method === "Crypto" ? product.cardPriceText : product.priceText })}</div>
				</div>
				{starsOn && (step < 3 || star) && (
					<div className="checkout-star-code">
						{star ? (
							<div className="checkout-star-applied">
								{star.userId && (
									<a className="checkout-star-avatar" href={"/users/" + star.userId + "/profile"} target="_blank" rel="noreferrer">
										<Thumb kind="headshot" id={star.userId} size="150x150" alt={star.name || ""} />
									</a>
								)}
								<div className="checkout-star-info">
									<div>{T("Rophix.Checkout:Label.StarCodeApplied", { code: star.code })}</div>
									{/* not .text-secondary: the global ".gotham-font .text-secondary:hover" shrinks it to 12px */}
									{star.name && <div className="checkout-star-code-note">{T("Rophix.Checkout:Label.SupportingCreator", { name: "@" + star.name })}</div>}
									{step < 3 && <a className="text-link checkout-star-remove" href="#" onClick={removeStar}>{T("Rophix.Checkout:Action.Remove")}</a>}
								</div>
							</div>
						) : (
							<>
								<a className="text-link" href="#" onClick={e => { e.preventDefault(); setStarOpen(v => !v); setStarError(""); }}>{T("Rophix.Checkout:Label.ClickHere")}</a>
								{" "}{T("Rophix.Checkout:Label.ToAddAStarCode")}
								<span className="icon-moreinfo" title={T("Rophix.Checkout:Label.StarCodeHelp")} />
								{starOpen && (
									<form className="checkout-star-form" onSubmit={addStar} autoComplete="off">
										<input className="form-control input-field" value={starInput} maxLength={32} autoFocus
											onChange={e => { setStarInput(e.target.value); setStarError(""); }} placeholder={T("Rophix.Checkout:Label.EnterStarCode")} />
										<button type="submit" className="btn-secondary-md" disabled={!starInput.trim()}>{T("Rophix.Checkout:Action.Add")}</button>
									</form>
								)}
								{starError && <div className="checkout-error">{starError}</div>}
							</>
						)}
					</div>
				)}
			</div>
		</div>
	);

	let right;
	if (confirming) {
		right = (
			<div className="checkout-pay">
				<span className="spinner spinner-default" />
				<p className="text-secondary">{T("Rophix.Checkout:Label.ConfirmingPayment")}</p>
			</div>
		);
	} else if (closed && step < 3) {
		right = <div className="checkout-pay"><div className="checkout-error checkout-closed">{premium ? T("Rophix.Checkout:Label.PremiumUnavailable") : T("Rophix.Checkout:Label.RobuxUnavailable")}</div></div>;
	} else if (step === 1) {
		right = (
			<form className="checkout-methods" onSubmit={e => { e.preventDefault(); if (method === "Stripe") payByCard(); else if (method === "Crypto") payWithCrypto(); else if (method) { setError(""); setStep(2); } }}>
				<div className="checkout-label">{T("Rophix.Checkout:Label.SelectPaymentType")}</div>
				<label className="checkout-method">
					<input type="radio" name="method" checked={method === "RobloxCard"} onChange={() => setMethod("RobloxCard")} />
					<RobloxCardBadge />
					<span>{T("Rophix.Checkout:Label.RedeemRobloxCard")}</span>
				</label>
				{cardOn && (
					<label className="checkout-method">
						<input type="radio" name="method" checked={method === "Stripe"} onChange={() => { setMethod("Stripe"); setNotice(""); }} />
						<CardBadge />
						<span>{T("Rophix.Checkout:Label.PayByCard")}</span>
						<span className="checkout-method-price">{product.cardPriceText}</span>
					</label>
				)}
				{method === "Stripe" && <p className="checkout-fineprint text-secondary">
					{premium ? T("Rophix.Checkout:Label.CardBilledMonthly", { amount: product.cardPriceText }) : T("Rophix.Checkout:Label.RedirectingToCard")}
				</p>}
				{cryptoOn && (
					<label className="checkout-method">
						<input type="radio" name="method" checked={method === "Crypto"} onChange={() => { setMethod("Crypto"); setNotice(""); }} />
						<CryptoBadge />
						<span>{T("Rophix.Checkout:Label.PayWithCrypto")}</span>
						<span className="checkout-method-price">{product.cardPriceText}</span>
					</label>
				)}
				{method === "Crypto" && <p className="checkout-fineprint text-secondary">
					{premium ? T("Rophix.Checkout:Label.CryptoPremiumOneMonth", { amount: product.cardPriceText }) : T("Rophix.Checkout:Label.RedirectingToCrypto")}
				</p>}
				<CheckoutWarnings />
				{notice && <div className="checkout-error">{notice}</div>}
				<button type="submit" className="btn-growth-md btn-full-width checkout-continue" disabled={!method || busy}>{T("Rophix.Checkout:Action.Continue")}</button>
				{error && <div className="checkout-error">{error}</div>}
			</form>
		);
	} else if (step === 2) {
		const redeemOn = on("FFlagGiftCardRedeemEnabled");
		right = (
			<div className="checkout-pay">
				<div className="checkout-label">{T("Rophix.Checkout:Heading.RedeemRobloxCard")}</div>
				<div className="checkout-lines">
					<div><span>{T("Rophix.Checkout:Label.YourCreditLine")}</span><span>{credit.balanceText}</span></div>
					<div><span>{product.name}</span><span>-{product.priceText}</span></div>
					{enough && <div className="checkout-total"><span>{T("Rophix.Checkout:Label.CreditAfter")}</span><span>${after.toFixed(2)}</span></div>}
				</div>
				{redeemOn ? (
					<form className="checkout-redeem" onSubmit={redeem} autoComplete="off">
						<input className="form-control input-field checkout-pin" value={pin} onChange={e => { setPin(e.target.value); setError(""); }}
							placeholder={T("Rophix.Checkout:Label.EnterPin")} maxLength={40} autoFocus={!enough} />
						<button type="submit" className="btn-secondary-md" disabled={busy || !pin.trim()}>{T("Rophix.Checkout:Action.Redeem")}</button>
					</form>
				) : <div className="checkout-error">{T("Rophix.Checkout:Label.RedeemingDisabled")}</div>}
				{redeemed && <div className="checkout-success">{redeemed} {T("Rophix.Checkout:Label.YourCredit", { amount: credit.balanceText })}</div>}
				{!enough && <div className="checkout-error">{T("Rophix.Checkout:Label.NotEnoughCredit")}</div>}
				{premium && enough && <p className="checkout-fineprint text-secondary">{T("Rophix.Checkout:Label.PremiumRenewalNote", { amount: product.priceText })}</p>}
				<button type="button" className="btn-growth-md btn-full-width checkout-continue" disabled={busy || !enough} onClick={buy}>{T("Rophix.Checkout:Action.Continue")}</button>
				{error && <div className="checkout-error">{error}</div>}
				<a className="text-link checkout-back" href="#" onClick={e => { e.preventDefault(); setStep(1); setError(""); setRedeemed(""); }}>{T("Rophix.Checkout:Action.Back")}</a>
			</div>
		);
	} else {
		return (
			<div className="checkout-page checkout-success">
				<h1 className="checkout-success-title">{T("Feature.Payment:Heading.Success")}</h1>
				<div className="checkout-success-body">
					<div className="checkout-success-product">
						<div>{formatDate(new Date(), { month: "numeric", day: "numeric", year: "numeric" })}</div>
						<div className="checkout-success-name">{order.productName || product.name}</div>
						{premium && <div className="checkout-success-name">{T("Feature.Subscription:Text.Subscribed")}</div>}
						<span className="checkout-success-icon icon-robux-130x130" />
						<div>{order.priceText || product.priceText}</div>
					</div>
					<div className="checkout-success-text">
						<h2 className="checkout-success-heading">{T("Feature.Payment:Heading.ThankYouForPurchase")}</h2>
						<p>{premium
							? T("Feature.Payment:Description.AfterUpgrades")
							: T("Feature.Payment:Description.AfterUpgradesV2", { link: x => <a className="text-link" href="/catalog">{x}</a> })}</p>
						{order.starCode && <p>{T("Rophix.Checkout:Label.ThanksForSupporting", { code: order.starCode })}</p>}
						<p className="checkout-success-gap">{T("Feature.Payment:Description.VisitSupportPage", { link: x => <a className="text-link" href="/support">{x}</a> })}</p>
						<p className="checkout-success-gap">{T("Feature.Payment:Description.ThanksNote", { lineBreak: <br /> })}</p>
					</div>
				</div>
			</div>
		);
	}

	return (
		<div className="checkout-page">
			<Steps step={step} />
			<div className="checkout-body">
				{summary}
				<div className="checkout-divider" />
				<div className="checkout-right">{right}</div>
			</div>
		</div>
	);
}
