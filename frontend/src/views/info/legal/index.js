import React, { useEffect } from "react";
import "../../../styles/pages/info/legal";
import { SITE_NAME, T, formatDate } from "../../../i18n";

// "Rophix.Legal:*" (keys below are built from these lists)
const UPDATED = "2026-11-13T12:00:00Z";
const DISCORD = "https://discord.gg/9ffrHPB5SK";

// h heading, p paragraph, ul list of keys
const TERMS = [
	["p", "Intro"],
	["h", "H1"], ["p", "P1"],
	["h", "H2"], ["p", "P2"],
	["h", "H3"], ["p", "P3"],
	["h", "H4"], ["p", "P4"], ["ul", ["L4a", "L4b", "L4c", "L4d", "L4e", "L4f", "L4g"]], ["p", "P4b"],
	["h", "H5"], ["p", "P5"], ["p", "P5b"],
	["h", "H6"], ["p", "P6"], ["p", "P6b"], ["p", "P6c"],
	["h", "H7"], ["p", "P7"], ["p", "P7b"],
	["h", "H8"], ["p", "P8"],
	["h", "H9"], ["p", "P9"],
	["h", "H10"], ["p", "P10"],
	["h", "H11"], ["p", "P11"],
	["h", "H12"], ["p", "P12"],
	["h", "H13"], ["p", "P13"],
	["h", "H14"], ["p", "P14"],
	["h", "H15"], ["p", "P15"],
];

const PRIVACY = [
	["p", "Intro"],
	["h", "H1"], ["p", "C1"], ["p", "C2"], ["p", "C3"], ["p", "C4"], ["p", "C5"], ["p", "C6"],
	["h", "H2"], ["p", "P2"],
	["h", "H3"], ["ul", ["L3a", "L3b", "L3c", "L3d"]],
	["h", "H4"], ["p", "P4"], ["p", "P4b"], ["ul", ["L4a", "L4b", "L4c"]], ["p", "P4c"],
	["h", "H5"], ["p", "P5"],
	["h", "H6"], ["p", "P6"],
	["h", "H7"], ["p", "P7"],
	["h", "H8"], ["p", "P8"],
	["h", "H9"], ["p", "P9"],
	["h", "H10"], ["p", "P10"],
];

const links = {
	discord: x => <a className="text-link" href={DISCORD} target="_blank" rel="noreferrer">{x}</a>,
	privacy: x => <a className="text-link" href="/info/privacy">{x}</a>,
	stripe: x => <a className="text-link" href="https://stripe.com/privacy" target="_blank" rel="noreferrer">{x}</a>,
	bold: x => <strong>{x}</strong>,
};

function Page({ title, doc, blocks }) {
	useEffect(() => { document.title = title + " - " + SITE_NAME; }, [title]);
	const t = k => T("Rophix.Legal:" + doc + "." + k, links);
	return (
		<div className="legal-page">
			<h1>{title}</h1>
			<p className="legal-updated">{T("Rophix.Legal:Label.LastUpdated", { date: formatDate(UPDATED, { day: "numeric", month: "long", year: "numeric" }) })}</p>
			{blocks.map(([kind, k], i) =>
				kind === "h" ? <h2 key={i}>{t(k)}</h2>
					: kind === "ul" ? <ul key={i}>{k.map(x => <li key={x}>{t(x)}</li>)}</ul>
						: <p key={i}>{t(k)}</p>)}
		</div>
	);
}

export function Terms() {
	return <Page title={T("CommonUI.Features:Label.Terms")} doc="Terms" blocks={TERMS} />;
}

export function Privacy() {
	return <Page title={T("CommonUI.Features:Label.Privacy")} doc="Privacy" blocks={PRIVACY} />;
}
