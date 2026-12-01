import React, { useState } from "react";
import { useAuthStore, apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Modal from "../../components/common/modal";
import Thumb from "../../components/common/thumb";

import { T } from "../../i18n";
function Robux({ n }) {
	return <span className="text-robux-tile"><span className="icon-robux-16x16" /> {Number(n || 0).toLocaleString()}</span>;
}

export function usePassPurchase(onBought) {
	const { user, refresh } = useAuthStore();
	const { apiUrl } = useConfigStore();
	const [modal, setModal] = useState(null);
	const [busy, setBusy] = useState(false);
	const balance = user ? user.robux || 0 : 0;

	function start(pass) {
		if (!user) { window.location.href = "/login?returnUrl=" + encodeURIComponent(window.location.pathname); return; }
		setModal({ kind: pass.price > balance ? "funds" : "confirm", pass });
	}

	async function buy() {
		const pass = modal.pass;
		setBusy(true);
		try {
			const r = await apiCall(apiUrl("economy", "/v1/purchases/products/" + pass.productId), {
				method: "POST", body: JSON.stringify({ expectedCurrency: 1, expectedPrice: pass.price, expectedSellerId: pass.sellerId })
			});
			if (r && r.purchased) {
				setModal({ kind: "done", pass });
				if (refresh) refresh();
				if (onBought) onBought(pass);
			} else if (r && r.reason === "InsufficientFunds") setModal({ kind: "funds", pass });
			else if (r && r.reason === "AlreadyOwned") { setModal(null); if (onBought) onBought(pass); }
			else setModal({ kind: "error", pass, text: (r && r.errorMsg) || T("Feature.Item:Label.ErrorOccurred") });
		} catch (e) {
			setModal({ kind: "error", pass, text: T("Feature.Item:Label.ErrorOccurred") });
		}
		setBusy(false);
	}

	const close = () => setModal(null);
	const thumb = modal && (
		<div className="img-container modal-image-container">
			<Thumb kind={modal.pass.access ? "gameicon" : "gamepass"} id={modal.pass.id} size="150x150" alt="" className="modal-thumb" />
		</div>
	);

	const ui = !modal ? null : modal.kind === "confirm" ? (
		<Modal title={T("Feature.Chat:Heading.BuyItem")} className="modal-window" onClose={close} footer={(
			<>
				<div className="modal-buttons">
					<button type="button" className="btn-primary-md modal-button" disabled={busy} onClick={buy}>{modal.pass.access ? T("Feature.Chat:Action.BuyAccess") : T("Purchasing.PurchaseDialog:Action.BuyNow")}</button>
					<button type="button" className="btn-control-md modal-button" onClick={close}>{T("Common.VisitGame:Label.Cancel")}</button>
				</div>
				<div className="text-footer">{T("Feature.Groups:Message.TransactionBalance")} <Robux n={balance - modal.pass.price} /></div>
			</>
		)}>
			<div className="modal-message">
				{T(modal.pass.access ? "Purchasing.PurchaseDialog:Message.PromptBuyAccess" : "Purchasing.PurchaseDialog:Message.PromptBuy", { assetType: modal.pass.access ? T("Feature.PlacesList:Label.ContextMenuTitle") : T("Common.AssetTypes:Label.GamePass"), assetName: <span className="font-bold">{modal.pass.name}</span>, seller: modal.pass.sellerName, robux: <Robux n={modal.pass.price} /> })}
			</div>
			{thumb}
		</Modal>
	) : modal.kind === "funds" ? (
		<Modal title={T("Purchasing.PurchaseDialog:Heading.InsufficientFunds")} className="modal-window" onClose={close} footer={(
			<div className="modal-buttons">
				<a className="btn-primary-md modal-button" href="/upgrades/robux">{T("CommonUI.Controls:Action.BuyRobux")}</a>
				<button type="button" className="btn-control-md modal-button" onClick={close}>{T("Common.VisitGame:Label.Cancel")}</button>
			</div>
		)}>
			<div className="modal-message">{T("Purchasing.PurchaseDialog:Message.InsufficientFunds", { robux: <Robux n={Math.max(0, modal.pass.price - balance)} /> })}</div>
			<div className="img-container modal-image-container"><span className="money-stack-icon" /></div>
		</Modal>
	) : modal.kind === "done" ? (
		<Modal title={T("Purchasing.PurchaseDialog:Heading.PurchaseComplete")} className="modal-window" onClose={close} footer={(
			<div className="modal-buttons">
				<button type="button" className="btn-control-md modal-button" onClick={close}>{T("CommonUI.Controls:Action.Continue")}</button>
			</div>
		)}>
			<div className="modal-message">
				{T(modal.pass.access ? "Purchasing.PurchaseDialog:Message.SuccessfullyBoughtAccess" : "Purchasing.PurchaseDialog:Message.SuccessfullyBought", { assetType: modal.pass.access ? T("Feature.PlacesList:Label.ContextMenuTitle") : T("Common.AssetTypes:Label.GamePass"), assetName: <span className="font-bold">{modal.pass.name}</span>, seller: modal.pass.sellerName, robux: <Robux n={modal.pass.price} /> })}
			</div>
			{thumb}
		</Modal>
	) : (
		<Modal title={T("Feature.Chat:Message.Error")} className="modal-window" onClose={close} footer={(
			<div className="modal-buttons">
				<button type="button" className="btn-control-md modal-button" onClick={close}>{T("Feature.PrivateServers:Label.VIPServerGameJoinErrorAcknowledgement")}</button>
			</div>
		)}>
			<div className="modal-message">{modal.text}</div>
		</Modal>
	);

	return [start, ui];
}
