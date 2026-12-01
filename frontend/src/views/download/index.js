import React, { useEffect, useState } from "react";

import "../../styles/pages/download";
import { useConfigStore } from "../../stores/ConfigStore";
import { SITE_NAME, T } from "../../i18n";

// what each platform tab shows; the files come from clientsettings /v1/downloads (only what's on setup.rophix.lol)
const TABS = ["windows", "mac", "mobile", "browser"];

function guessTab() {
	const ua = navigator.userAgent || "";
	if (/Android|iPhone|iPad|iPod/i.test(ua)) return "mobile";
	if (/Macintosh/i.test(ua)) return "mac";
	if (/CrOS/i.test(ua)) return "browser";
	return "windows";
}

function tabFromHash() {
	const m = /^#!\/(\w+)/.exec(window.location.hash || "");
	return m && TABS.includes(m[1]) ? m[1] : null;
}

function formatSize(bytes) {
	if (!bytes && bytes !== 0) return "";
	const mb = bytes / (1024 * 1024);
	return mb >= 1 ? (mb >= 100 ? Math.round(mb) : mb.toFixed(1)) + " MB" : Math.max(1, Math.round(bytes / 1024)) + " KB";
}

// button = the launcher, small text under it = the file and the game files
function DownloadCard({ title, description, file, game, button, hint, href, external, app }) {
	return (
		<div className="download-card section-content">
			<h3>{title}</h3>
			<p className="text-description">{description}</p>
			{href || file ? (
				<a className="btn-primary-lg download-button" href={href || file.url} {...(external ? { target: "_blank", rel: "noopener" } : { download: "" })}>
					{button}
				</a>
			) : (
				<span className="btn-primary-lg download-button disabled">{T("Rophix.Download:Label.Unavailable")}</span>
			)}
			{file && (
				<div className="download-small text-secondary">
					{app ? file.name + " (" + formatSize(file.size) + ")" : T("Rophix.Download:Label.Bootstrapper", { file: file.name, size: formatSize(file.size) })}
				</div>
			)}
			{game && (
				<div className="download-small text-secondary">
					{T("Rophix.Download:Label.GameFiles", {
						size: formatSize(game.size),
						link: x => <a className="text-link" href={game.url} download="">{x}</a>
					})}
				</div>
			)}
			{hint && <div className="download-small text-secondary">{hint}</div>}
		</div>
	);
}

export default function Download() {
	const { apiUrl } = useConfigStore();
	const [data, setData] = useState(null);
	const [failed, setFailed] = useState(false);
	const [tab, setTab] = useState(() => tabFromHash() || guessTab());

	useEffect(() => {
		document.title = T("Rophix.Download:Heading.Download") + " - " + SITE_NAME;
		fetch(apiUrl("clientsettings", "/v1/downloads"))
			.then(r => (r.ok ? r.json() : Promise.reject()))
			.then(setData)
			.catch(() => setFailed(true));
		const onHash = () => { const t = tabFromHash(); if (t) setTab(t); };
		window.addEventListener("hashchange", onHash);
		return () => window.removeEventListener("hashchange", onHash);
	}, []);

	const d = data || { windows: { player: {}, studio: {} }, mac: { player: {}, studio: {} } };
	const label = {
		windows: T("Rophix.Download:Tab.Windows"),
		mac: T("Rophix.Download:Tab.Mac"),
		mobile: T("Rophix.Download:Tab.Mobile"),
		browser: T("Rophix.Download:Tab.Browser")
	};

	let cards = null;
	if (tab === "windows") {
		cards = [
			<DownloadCard key="p" title={T("Rophix.Download:Heading.Player")}
				description={T("Rophix.Download:Label.PlayerDescription")}
				file={d.windows.player.bootstrapper} game={d.windows.player.game}
				button={T("Rophix.Download:Action.DownloadPlayer")} />,
			<DownloadCard key="s" title={T("Rophix.Download:Heading.Studio")}
				description={T("Rophix.Download:Label.StudioDescription")}
				file={d.windows.studio.bootstrapper} game={d.windows.studio.game}
				button={T("Rophix.Download:Action.DownloadStudio")} />
		];
	} else if (tab === "mac") {
		cards = [
			<DownloadCard key="p" title={T("Rophix.Download:Heading.Player")}
				description={T("Rophix.Download:Label.PlayerDescription")}
				file={d.mac.player.bootstrapper} game={d.mac.player.game}
				button={T("Rophix.Download:Action.DownloadPlayer")}
				hint={T("Rophix.Download:Label.MacBlocked")} />,
			<DownloadCard key="s" title={T("Rophix.Download:Heading.Studio")}
				description={T("Rophix.Download:Label.StudioDescription")}
				file={d.mac.studio.bootstrapper} game={d.mac.studio.game}
				button={T("Rophix.Download:Action.DownloadStudio")}
				hint={T("Rophix.Download:Label.MacBlocked")} />
		];
	} else if (tab === "mobile") {
		cards = [
			<DownloadCard key="a" title={T("Rophix.Download:Heading.Android")}
				description={T("Rophix.Download:Label.AndroidDescription")}
				app file={d.android} button={T("Rophix.Download:Action.DownloadApk")} />,
			<DownloadCard key="i" title={T("Rophix.Download:Heading.Ios")}
				description={T("Rophix.Download:Label.IosDescription")}
				app file={d.ios} button={T("Rophix.Download:Action.DownloadIpa")} />
		];
	} else {
		cards = [
			<DownloadCard key="w" title={T("Rophix.Download:Heading.Browser")}
				description={T("Rophix.Download:Label.BrowserDescription")}
				href={d.web || "https://play.rophix.lol/"} external
				button={T("Rophix.Download:Action.PlayNow")} />
		];
	}

	return (
		<div className="download-page">
			<div className="download-header">
				<h1>{T("Rophix.Download:Heading.Download")}</h1>
				<p className="download-subtitle">{T("Rophix.Download:Label.Subtitle")}</p>
				{data && data.version && <div className="download-version text-secondary">{T("Rophix.Download:Label.Version", { version: data.version })}</div>}
			</div>

			<div className="rbx-tabs-horizontal">
				<ul className="nav nav-tabs" role="tablist">
					{TABS.map(t => (
						<li key={t} role="tab" className="rbx-tab">
							<a className={"rbx-tab-heading" + (t === tab ? " active" : "")} href={window.location.pathname + "#!/" + t}
								onClick={e => { e.preventDefault(); setTab(t); window.history.replaceState(null, "", window.location.pathname + "#!/" + t); }}>
								<span className="text-lead">{label[t]}</span>
								<span className="rbx-tab-subtitle" />
							</a>
						</li>
					))}
				</ul>
				<div className="tab-content rbx-tab-content">
					<div role="tabpanel" className="tab-pane active">
						{failed && <div className="download-error section-content-off">{T("Rophix.Download:Label.LoadFailed")}</div>}
						<div className={"download-cards" + (cards && cards.length === 1 ? " download-cards-single" : "")}>{cards}</div>
					</div>
				</div>
			</div>
		</div>
	);
}
