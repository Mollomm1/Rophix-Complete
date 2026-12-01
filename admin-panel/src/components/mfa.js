import React, { useState } from "react";
import { api } from "../api";
import { t } from "../i18n";
import QrCode from "./qr";

// 2fa gate, shows instead of the panel until the code is in. enroll = first time, verify = every new panel session
export default function MfaGate({ mode }) {
	const [setup, setSetup] = useState(null);
	const [code, setCode] = useState("");
	const [busy, setBusy] = useState(false);
	const [error, setError] = useState(null);

	async function go(fn) {
		setBusy(true);
		setError(null);
		try { await fn(); } catch (e) { setError(e.message); } finally { setBusy(false); }
	}

	const start = () => go(async () => setSetup(await api("/mfa/enroll", { method: "POST" })));
	const send = e => {
		e.preventDefault();
		go(async () => {
			await api(mode === "enroll" ? "/mfa/confirm" : "/mfa/verify", { method: "POST", body: { code: code.replace(/\s/g, "") } });
			window.location.reload();
		});
	};
	// 4 char groups, easier to type into a phone
	const pretty = s => (s || "").replace(/(.{4})/g, "$1 ").trim();

	return (
		<div className="denied">
			<form className="dlg dlg-static" role="dialog" aria-label={t("Two-step verification")} onSubmit={send}>
				<div className="dlg-title"><span>{t("Two-step verification")}</span></div>
				<div className="dlg-body">
					<div className="dlg-message">
						<span className="dlg-icon dlg-icon-info" aria-hidden="true" />
						<div className="dlg-text">
							{mode === "enroll" && !setup && <p>{t("The panel needs a code from an authenticator app. Set one up to continue.")}</p>}
							{mode === "enroll" && setup && <>
								<p>{t("Scan this QR code with your authenticator app, or add the key by hand, then enter the code it shows.")}</p>
								{setup.uri && <div className="mfa-qr"><QrCode value={setup.uri} label={t("QR code for your authenticator app")} /></div>}
								<p><code className="mfa-key">{pretty(setup.secret)}</code></p>
								<p><a href={setup.uri}>{t("Open in authenticator app")}</a></p>
							</>}
							{mode === "verify" && <p>{t("Enter the code from your authenticator app.")}</p>}
							{(mode === "verify" || setup) && (
								<input className="input mfa-code" inputMode="numeric" autoComplete="one-time-code" maxLength={7} autoFocus
									value={code} onChange={e => setCode(e.target.value)} aria-label={t("Code")} placeholder="123456" />
							)}
							{error && <p className="text-bad" role="alert">{error}</p>}
						</div>
					</div>
				</div>
				<div className="dlg-foot">
					{mode === "enroll" && !setup
						? <button type="button" className="btn btn-primary" disabled={busy} onClick={start}>{t("Set up")}</button>
						: <button type="submit" className="btn btn-primary" disabled={busy || code.replace(/\s/g, "").length !== 6}>{t("Continue")}</button>}
				</div>
			</form>
		</div>
	);
}
