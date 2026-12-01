import React, { useEffect, useRef, useState } from "react";
import ReactDOM from "react-dom";
import { useConfigStore } from "../../../stores/ConfigStore";
import { loadSiteFlags, clientChannelSuffix } from "../../../stores/siteFlags";
import studioLogo from "../../../assets/images/studio_launch_2021.svg";
import step1 from "../../../assets/images/install/step1.png";
import step2 from "../../../assets/images/install/step2.png";
import step3 from "../../../assets/images/install/step3.png";

import { T } from "../../../i18n";
const ARE_YOU_INSTALLED_AFTER = 2000;
const HIDE_AFTER_LAUNCH = 10000;
const CONTINUE_AFTER = 5000;
const PLATFORM_KEY = "rophix.launchPlatform";
function savedPlatform() {
	try { const v = localStorage.getItem(PLATFORM_KEY); return v === "web" || v === "play" ? v : ""; } catch (e) { return ""; }
}
function savePlatform(v) {
	try { if (v) localStorage.setItem(PLATFORM_KEY, v); else localStorage.removeItem(PLATFORM_KEY); } catch (e) { /* storage off: asks every time */ }
}

const resources = () => ({
	starting: {
		play: <><span className="icon-logo-r-95" /><p>{T("Common.VisitGame:Label.RobloxLoadingToPlay")}</p></>,
		studio: <><img src={studioLogo} width="95" height="95" alt="R" /><p>{T("Common.VisitGame:Label.CheckingForStudio")}</p></>
	},
	installed: {
		play: <><span className="icon-logo-r-95" /><p>{T("Common.VisitGame:Label.PersuadeToInstallRoblox")}</p></>,
		studio: <><img src={studioLogo} width="95" height="95" alt="R" /><p>{T("Common.VisitGame:Label.PersuadeToDevelopRoblox")}</p></>
	},
	button: { play: T("Common.VisitGame:Label.DownloadInstallRoblox"), studio: T("Common.VisitGame:Label.DownloadStudio") }
});

async function authTicket(apiUrl) {
	const res = await fetch(apiUrl("auth", "/v1/authentication-ticket"), {
		method: "POST", credentials: "include", headers: { "RBXAuthenticationNegotiation": "1" },
	});
	const t = res.headers.get("rbx-authentication-ticket");
	if (!res.ok || !t) throw new Error("ticket");
	return t;
}

function Dialog({ cssClass, title, body, accept, onAccept, footer, onClose, closeButton, noHeader }) {
	return (
		<div className={"modal fade in modal-confirmation " + cssClass} data-modal-type="confirmation" role="dialog" style={{ display: "block" }}>
			<div id="modal-dialog" className="modal-dialog">
				<div className="modal-content">
					{noHeader && closeButton && (
						<button type="button" className="close" onClick={onClose} style={{ position: "absolute", top: 10, right: 12, zIndex: 1, opacity: 1 }}>
							<span aria-hidden="true"><span className="icon-close" style={{ width: 28, height: 28, backgroundSize: "56px auto", verticalAlign: "top" }} /></span><span className="sr-only">{T("Feature.Chat:Label.Close")}</span>
						</button>
					)}
					{!noHeader && <div className="modal-header">
						{closeButton && (
							<button type="button" className="close" onClick={onClose}>
								<span aria-hidden="true"><span className="icon-close" /></span><span className="sr-only">{T("Feature.Chat:Label.Close")}</span>
							</button>
						)}
						<h5 className="modal-title">{title}</h5>
					</div>}
					<div className="modal-body">
						<div className="modal-top-body">
							<div className="modal-message">{body}</div>
						</div>
						{accept && (
							<div className="modal-btns">
								<a href="" id="confirm-btn" className="btn-primary-md" onClick={e => { e.preventDefault(); onAccept(); }}><span>{accept}</span></a>
							</div>
						)}
					</div>
					{footer && <div className="modal-footer text-footer">{footer}</div>}
				</div>
			</div>
		</div>
	);
}

function InstallSteps({ canContinue, onContinue }) {
	return (
		<div className="modal-content-container">
			<div className="ph-installinstructions-body">
				<ul className="modal-col-4">
					<li className="step1-of-4">
						<h2>1</h2>
						<p className="larger-font-size">{T("Common.VisitGame:Response.Dialog.PcChromeFirstInstruction", { startBold: () => <strong>RophixPlayerLauncher.exe</strong> })}</p>
						<img src={step1} alt="" />
					</li>
					<li className="step2-of-4">
						<h2>2</h2>
						<p className="larger-font-size">{T("Common.VisitGame:Response.Dialog.PcChromeSecondInstruction", { startBold: x => <strong>{x}</strong> })}</p>
						<img src={step2} alt="" />
					</li>
					<li className="step3-of-4">
						<h2>3</h2>
						<p className="larger-font-size">{T("Common.VisitGame:Response.Dialog.PcChromeThirdInstruction", { startBold: x => <strong>{x}</strong> })}</p>
						<img src={step3} alt="" />
					</li>
					<li className="step4-of-4">
						<h2>4</h2>
						<p className="larger-font-size">{T("Common.VisitGame:Response.Dialog.PcChromeFourthInstruction", { startBold: () => <strong>{T("Common.VisitGame:Label.Play")}</strong> })}</p>
						<div className="VisitButton VisitButtonContinueGLI">
							<a className={"btn btn-primary-lg btn-full-width" + (canContinue ? "" : " disabled")} onClick={() => canContinue && onContinue()}>{T("Common.VisitGame:Label.Play")}</a>
						</div>
					</li>
				</ul>
			</div>
		</div>
	);
}

function startDownload(studio) {
	let f = document.getElementById("downloadInstallerIFrame");
	if (!f) {
		f = document.createElement("iframe");
		f.id = "downloadInstallerIFrame";
		f.name = "downloadInstallerIFrame";
		f.style.cssText = "visibility:hidden;height:0;width:1px;position:absolute";
		document.body.appendChild(f);
	}
	f.src = studio ? "/install/setupStudio.ashx" : "/install/setup.ashx";
}

export function useLauncher(flash) {
	const { apiUrl } = useConfigStore();
	const [dialog, setDialog] = useState(null);
	const [canContinue, setCanContinue] = useState(false);
	const [remember, setRemember] = useState(false);
	const timer = useRef(null);
	const hide = useRef(null);
	const shift = useRef(false);

	const clear = () => { clearTimeout(timer.current); clearTimeout(hide.current); };
	const close = () => { clear(); setDialog(null); };

	useEffect(() => {
		const note = e => { shift.current = !!e.shiftKey; };
		const off = () => { shift.current = false; };
		for (const t of ["pointerdown", "click", "keydown", "keyup"]) window.addEventListener(t, note, true);
		window.addEventListener("blur", off);
		return () => {
			for (const t of ["pointerdown", "click", "keydown", "keyup"]) window.removeEventListener(t, note, true);
			window.removeEventListener("blur", off);
		};
	}, []);

	useEffect(() => {
		if (!dialog || dialog.stage === "instructions") return;
		const blur = () => {
			if (dialog.stage === "choose") return; // nothing started yet
			clear();
			setDialog(d => d && d.stage !== "instructions" ? { ...d, stage: "starting" } : d);
			hide.current = setTimeout(() => setDialog(d => d && d.stage === "instructions" ? d : null), HIDE_AFTER_LAUNCH);
		};
		const esc = e => { if (e.keyCode === 27) close(); };
		window.addEventListener("blur", blur);
		document.addEventListener("keydown", esc);
		return () => { window.removeEventListener("blur", blur); document.removeEventListener("keydown", esc); };
	}, [dialog && dialog.mode, dialog && dialog.stage === "instructions", dialog && dialog.stage === "choose"]);
	useEffect(() => () => clear(), []);

	function openWeb(o) {
		window.open(apiUrl("play", "/" + o.placeId), "_blank", "noopener");
	}

	function launch(mode, o) {
		clear();
		if (mode === "play") {
			const saved = savedPlatform();
			if (saved && !shift.current) {
				if (saved === "web") { openWeb(o); return; }
			} else {
				setRemember(!!saved);
				setDialog({ mode, stage: "choose", o });
				return;
			}
		}
		return start(mode, o);
	}

	function choose(platform) {
		const d = dialog;
		savePlatform(remember ? platform : "");
		if (platform === "web") { close(); openWeb(d.o); return; }
		start(d.mode, d.o);
	}

	async function start(mode, o) {
		clear();
		setDialog({ mode, stage: "starting", o });
		try {
			const [t, flags] = await Promise.all([authTicket(apiUrl), loadSiteFlags(apiUrl)]);
			const ch = clientChannelSuffix(flags); // "" on prod, "-staging" on staging
			let url;
			if (mode === "studio") {
				url = "rophix-studio" + ch + ":1+launchmode:edit+task:EditPlace+placeId:" + o.placeId + "+universeId:" + o.universeId +
					"+gameinfo:" + t + "+browsertrackerid:0";
			} else {
				const placeUrl = apiUrl("assetgame", "/game/PlaceLauncher.ashx?request=" + (o.request || "RequestGame") + "&placeId=" + o.placeId + "&isPlayTogetherGame=false");
				url = "rophix-player" + ch + ":1+launchmode:play+gameinfo:" + t + "+launchtime:" + Date.now() +
					"+placelauncherurl:" + encodeURIComponent(placeUrl) + "+browsertrackerid:0+robloxLocale:en_us+gameLocale:en_us";
			}
			window.location.href = url;
			clearTimeout(timer.current);
			timer.current = setTimeout(() => setDialog(d => d && d.stage === "starting" ? { ...d, stage: "installed" } : d), ARE_YOU_INSTALLED_AFTER);
		} catch (e) {
			close();
			if (flash) flash(mode === "studio" ? T("Rophix.Common:Label.CouldnTStartRobloxStudioPlease") : T("Rophix.Common:Label.CouldnTStartTheGamePlease"), "warning");
		}
	}

	function download() {
		const d = dialog;
		startDownload(d.mode === "studio");
		if (d.mode === "studio") { close(); return; }
		clear();
		setCanContinue(false);
		setDialog({ ...d, stage: "instructions" });
		timer.current = setTimeout(() => setCanContinue(true), CONTINUE_AFTER);
	}

	let ui = null;
	if (dialog) {
		const { stage, mode } = dialog;
		let box;
		if (stage === "choose") {
			box = <Dialog cssClass="protocolhandler-starting-modal" onClose={close} noHeader closeButton
				body={<>
					<span className="icon-logo-r-95" style={{ marginTop: 8 }} />
					<p>{T("Rophix.Common:Label.SelectPlatform")}</p>
					<div style={{ display: "flex", gap: 12, justifyContent: "center", margin: "12px 0" }}>
						<button type="button" className="btn-secondary-md" style={{ minWidth: 110 }} onClick={() => choose("web")}>{T("Rophix.Common:Label.PlatformWeb")}</button>
						<button type="button" className="btn-primary-md" style={{ minWidth: 110 }} onClick={() => choose("play")}>{T("Rophix.Common:Label.PlatformPlay")}</button>
					</div>
					<label style={{ display: "inline-flex", alignItems: "center", gap: 6, fontWeight: "normal", cursor: "pointer", marginTop: 4 }}>
						<input type="checkbox" checked={remember} onChange={e => setRemember(e.target.checked)} style={{ margin: 0 }} />
						{T("Rophix.Common:Label.DoNotShowAgain")}
					</label>
				</>} />;
		} else if (stage === "starting") {
			box = <Dialog cssClass="protocolhandler-starting-modal" onClose={close}
				body={<>{resources().starting[mode]}<span className="spinner spinner-default" /></>} />;
		} else if (stage === "installed") {
			box = <Dialog cssClass="protocolhandler-are-you-installed-modal" onClose={close} closeButton
				body={resources().installed[mode]} accept={resources().button[mode]} onAccept={download} />;
		} else {
			box = <Dialog cssClass="install-instructions-modal" onClose={close} closeButton title={T("Common.VisitGame:Response.Dialog.ThanksForPlayingRoblox")}
				body={<InstallSteps canContinue={canContinue} onContinue={() => start(mode, dialog.o)} />}
				footer={<div className="xsmall">{T("Common.VisitGame:Response.Dialog.InstallingMessageWithLink", { link: x => <a id="GameLaunchManualInstallLink" href="#" className="text-link"
					onClick={e => { e.preventDefault(); startDownload(false); }}>{x}</a> })}</div>} />;
		}
		ui = ReactDOM.createPortal((
			<div>
				{box}
				<div className="modal-backdrop fade in" />
				{stage === "starting" && mode === "play" && (
					<div id="ProtocolHandlerClickAlwaysAllowed" className="ph-clickalwaysallowed">
						<p className="larger-font-size">
							<span className="icon-moreinfo" /> {T("Common.VisitGame:Response.CheckAlwaysOpenRobloxURL", { startBold: x => <strong>{x}</strong>, startBold2: x => <strong>{x}</strong> })}
						</p>
					</div>
				)}
			</div>
		), document.body);
	}

	return [launch, ui];
}
