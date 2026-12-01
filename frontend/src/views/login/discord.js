import React, { useEffect, useState } from "react";

import "../../styles/pages/login";
import { useLayoutStore } from "../../stores/LayoutStore";
import { apiCall } from "../../stores/AuthStore";
import { useConfigStore } from "../../stores/ConfigStore";
import Thumb from "../../components/common/thumb";

import { T } from "../../i18n";

function safePath(p) {
	return typeof p === "string" && p.startsWith("/") && !p.startsWith("//") && !p.startsWith("/\\") ? p : "/home";
}

// shown after "Log in with Discord" when the Discord account is linked to several accounts
export default function DiscordAccountPicker() {
	const l = useLayoutStore();
	const { apiUrl } = useConfigStore();
	const [accounts, setAccounts] = useState(null);
	const [defaultId, setDefaultId] = useState(0);
	const [busy, setBusy] = useState(false);
	const [error, setError] = useState("");

	useEffect(() => {
		l.setLoginBtnVisible(false);
		return () => l.setLoginBtnVisible(true);
	}, []);

	useEffect(() => {
		apiCall(apiUrl("auth", "/v1/login/discord/accounts"))
			.then(r => {
				setAccounts((r && r.accounts) || []);
				setDefaultId((r && r.defaultUserId) || 0);
			})
			.catch(e => {
				setAccounts([]);
				setError((e && e.message) || T("Rophix.Login:Label.DiscordError.expired"));
			});
	}, [apiUrl]);

	const choose = async userId => {
		if (busy) return;
		setBusy(true);
		setError("");
		try {
			const r = await apiCall(apiUrl("auth", "/v1/login/discord/select"), {
				method: "POST",
				body: JSON.stringify({ userId: userId || 0 })
			});
			window.location.href = safePath(r && r.returnUrl); // full load picks up the new session
		} catch (e) {
			setError((e && e.message) || T("Authentication.SignUp:Response.UnknownError"));
			setBusy(false);
		}
	};

	return (
		<div id="login-container" className="login-container discord-picker">
			<div id="login-base">
				<div className="section-content login-section">
					<h2 className="login-header">{T("Rophix.Login:Label.ChooseAnAccount")}</h2>

					<div className="login-form-container">
						{accounts === null ? (
							<div className="spinner spinner-default" />
						) : (
							<>
								{accounts.length > 0 && (
									<>
										<p className="text-default discord-picker-text">{T("Rophix.Login:Label.DiscordHasSeveralAccounts")}</p>
										<ul className="discord-accounts">
											{accounts.map(a => (
												<li key={a.id}>
													<button
														type="button"
														className="discord-account"
														disabled={busy}
														onClick={() => choose(a.id)}
													>
														<span className="discord-account-thumb">
															<Thumb kind="headshot" id={a.id} size="48x48" alt={a.name} />
														</span>
														<span className="discord-account-names">
															<span className="text-emphasis">{a.displayName || a.name}</span>
															<br />
															<span className="text-secondary xsmall">@{a.name}</span>
														</span>
														{a.id === defaultId && (
															<span className="discord-account-default">{T("Rophix.Login:Label.DefaultAccount")}</span>
														)}
													</button>
												</li>
											))}
										</ul>
										<button
											type="button"
											className="btn-full-width btn-secondary-md"
											disabled={busy}
											onClick={() => choose(defaultId)}
										>
											{T("Rophix.Login:Label.ContinueWithDefault")}
										</button>
									</>
								)}

								<p className="form-control-label xsmall text-error login-error">{error}</p>

								<div className="text-center forgot-credentials-link">
									<a className="text-link" href="/login">{T("Rophix.Login:Label.BackToLogin")}</a>
								</div>
							</>
						)}
					</div>
				</div>
			</div>
		</div>
	);
}
