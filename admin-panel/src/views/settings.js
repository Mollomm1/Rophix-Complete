import React, { useEffect, useRef, useState } from "react";
import { api } from "../api";
import { t, dateTime, LOCALES, locale, setClock, loadLocale } from "../i18n";
import { PageHead, Box, Form, Row, Input, Check, Radio, Status, Loading, ErrorBox, useLoad, useCan, useMe, useAction } from "../components/ui";
import { THEMES, ACCENTS, applyTheme, themeOf, defaultTheme } from "../theme";

export default function Settings() {
	const can = useCan();
	return (
		<>
			<PageHead crumbs={[{ label: t("Access") }, { label: t("Settings") }]} title={t("Settings")} />
			<Preferences />
			{can("settings.edit") && <SystemSettings />}
		</>
	);
}

function Preferences() {
	const me = useMe();
	const p = me.preferences || {};
	const [f, setF] = useState({
		theme: p.theme || defaultTheme(), accent: p.accent || "default", locale: p.locale || locale(),
		density: p.density || "comfortable", clock: p.clock || "24h", pageSize: p.pageSize || 50,
	});
	const [run, busy] = useAction();
	const set = (k, v) => setF(o => ({ ...o, [k]: v }));
	// preview while choosing
	useEffect(() => { applyTheme(f.theme, f.accent === "default" ? null : f.accent, f.density); }, [f.theme, f.accent, f.density]);
	// leaving the page without saving puts the saved look back
	const saved = useRef(p);
	useEffect(() => () => { const x = saved.current; applyTheme(x.theme || defaultTheme(), x.accent === "default" ? null : x.accent, x.density); }, []);

	const save = () => run(async () => {
		const savedPrefs = await api("/me/preferences", { method: "PUT", body: f });
		saved.current = savedPrefs;
		me.setMe({ ...me, preferences: savedPrefs });
		setClock(f.clock);
		if (f.locale !== locale()) { await loadLocale(f.locale); window.location.reload(); }
	}, t("Preferences saved."));

	const accent = f.accent === "default" ? themeOf(f.theme).accent : f.accent;
	return (
		<Box title={t("Preferences")}>
			<Form onSubmit={save} foot={<button type="submit" className="btn btn-primary" disabled={busy}>{t("Save")}</button>}>
				<Row label={t("Theme")}>
					<div className="theme-picker" role="radiogroup" aria-label={t("Theme")}>
						{THEMES.map(th => (
							<label key={th.key} className={"theme-card" + (f.theme === th.key ? " active" : "")} data-preview={th.key}>
								<input type="radio" name="theme" checked={f.theme === th.key} onChange={() => set("theme", th.key)} />
								<span className="theme-sample" aria-hidden="true">
									<span className="ts-bar" /><span className="ts-nav" /><span className="ts-body"><span className="ts-line" /><span className="ts-line short" /><span className="ts-btn" /></span>
								</span>
								<span className="theme-name">{t(th.name)}</span>
							</label>
						))}
					</div>
				</Row>
				<Row label={t("Accent color")}>
					<div className="accent-picker" role="radiogroup" aria-label={t("Accent color")}>
						<label className={"swatch swatch-default" + (f.accent === "default" ? " active" : "")} title={t("Theme default")}>
							<input type="radio" name="accent" checked={f.accent === "default"} onChange={() => set("accent", "default")} />
							<span style={{ background: themeOf(f.theme).accent }} /><span className="swatch-label">{t("Default")}</span>
						</label>
						{ACCENTS.map(c => (
							<label key={c} className={"swatch" + (f.accent.toLowerCase() === c ? " active" : "")} title={c}>
								<input type="radio" name="accent" checked={f.accent.toLowerCase() === c} onChange={() => set("accent", c)} aria-label={c} />
								<span style={{ background: c }} />
							</label>
						))}
						<label className="swatch swatch-custom" title={t("Custom")}>
							<input type="color" value={accent} onChange={e => set("accent", e.target.value)} aria-label={t("Custom")} />
							<span className="swatch-label">{t("Custom")}</span>
						</label>
					</div>
				</Row>
				<Row label={t("Language")}>
					<select className="input input-auto" value={f.locale} onChange={e => set("locale", e.target.value)}>
						{LOCALES.map(l => <option key={l.code} value={l.code}>{l.name}</option>)}
					</select>
				</Row>
				<Row label={t("Density")}>
					<div className="checks">
						<Radio name="density" value="comfortable" current={f.density} onChange={v => set("density", v)}>{t("Comfortable")}</Radio>
						<Radio name="density" value="compact" current={f.density} onChange={v => set("density", v)}>{t("Compact")}</Radio>
					</div>
				</Row>
				<Row label={t("Clock")}>
					<div className="checks">
						<Radio name="clock" value="24h" current={f.clock} onChange={v => set("clock", v)}>{t("24-hour")}</Radio>
						<Radio name="clock" value="12h" current={f.clock} onChange={v => set("clock", v)}>{t("12-hour")}</Radio>
					</div>
				</Row>
				<Row label={t("Rows per page")}>
					<select className="input input-auto" value={f.pageSize} onChange={e => set("pageSize", Number(e.target.value))}>
						{[25, 50, 100].map(n => <option key={n} value={n}>{n}</option>)}
					</select>
				</Row>
			</Form>
		</Box>
	);
}

const SETTING = {
	"Importer:WaybackTimestamp": ["Wayback snapshot", "Year or timestamp the importer looks for (2021 = latest capture up to the end of 2021)."],
	"Importer:BundlePageTimestamp": ["Bundle page snapshot", null],
	"Importer:MaxDepth": ["Reference depth", "How many levels of meshes and textures an import follows."],
	"Importer:CreatorId": ["Creator of imports and uploads", "User id."],
	"Importer:RobloSecurity": ["Live Roblox login", "A .ROBLOSECURITY cookie, used when the Wayback Machine misses an asset."],
	"EmoteCalibration:Enabled": ["Emote camera calibration", "Shows the emote thumbnail camera on the Rendering page."],
};
const SETTING_GROUP = { importer: "Roblox import", rendering: "Rendering" };

function SystemSettings() {
	const [d, err, reload] = useLoad(() => api("/settings").then(x => x.data), []);
	if (err) return <ErrorBox error={err} onRetry={reload} />;
	if (!d) return <Loading />;
	return Object.keys(SETTING_GROUP).map(g => (
		<Box key={g} title={t(SETTING_GROUP[g])}>
			<table className="form"><tbody>{d.filter(s => s.group === g).map(s => <SettingRow key={s.key} s={s} onDone={reload} />)}</tbody></table>
		</Box>
	));
}

function SettingRow({ s, onDone }) {
	const me = useMe();
	const [v, setV] = useState(s.secret ? "" : s.value);
	const [run, busy] = useAction();
	const [label, hint] = SETTING[s.key] || [s.key, null];
	const save = value => run(async () => {
		await api("/settings", { method: "PUT", body: { key: s.key, value } });
		onDone();
		if (s.key === "Importer:RobloSecurity" || s.key === "EmoteCalibration:Enabled") api("/me").then(x => me.setMe({ ...me, ...x }));
	}, t("Saved."));
	const reset = () => run(async () => { await api("/settings", { method: "PUT", body: { key: s.key, reset: true } }); onDone(); }, t("Back to the default."));
	return (
		<Row label={t(label)} hint={<>
			{hint && <span>{t(hint)} </span>}
			{s.overridden && <span className="muted">{t("Changed {when}.", { when: dateTime(s.updated) })}</span>}
		</>}>
			<span className="inline">
				{s.type === "bool"
					? <Check checked={v === "true"} disabled={busy} onChange={c => { setV(c ? "true" : "false"); save(c ? "true" : "false"); }}>{v === "true" ? t("On") : t("Off")}</Check>
					: <>
						<input className={"input" + (s.type === "int" ? " input-sm" : "") + (s.secret ? " mono" : "")} type={s.secret ? "password" : "text"} value={v}
							placeholder={s.secret ? (s.isSet ? t("Set, enter a new value to replace it") : t("Not set")) : ""} autoComplete="off" onChange={e => setV(e.target.value)} aria-label={t(label)} />
						<button type="button" className="btn btn-sm" disabled={busy || (s.secret ? !v : v === s.value)} onClick={() => { save(v); if (s.secret) setV(""); }}>{t("Save")}</button>
					</>}
				{s.overridden && <button type="button" className="btn btn-sm btn-link" disabled={busy} onClick={reset}>{t("Reset")}</button>}
				{s.secret && s.isSet && <Status kind="good">{t("Set")}</Status>}
			</span>
		</Row>
	);
}
