// themes are whole skins on the same markup: <html data-theme="metro-dark" data-density="compact">
// every theme takes an accent colour; it drives --accent and the tinted --accent-subtle background (see base.css)
export const THEMES = [
	{ key: "winaero-light", name: "WinAero Light", family: "winaero", dark: false, accent: "#4580c4" },
	{ key: "winaero-dark", name: "WinAero Dark", family: "winaero", dark: true, accent: "#4f8fd6" },
	{ key: "roblox-light", name: "Rophix Light", family: "roblox", dark: false, accent: "#00a2ff" },
	{ key: "roblox-dark", name: "Rophix Dark", family: "roblox", dark: true, accent: "#00a2ff" },
	{ key: "metro-light", name: "Metro Light", family: "metro", dark: false, accent: "#1ba1e2" },
	{ key: "metro-dark", name: "Metro Dark", family: "metro", dark: true, accent: "#1ba1e2" },
];

// windows 7 colorization / windows 8 start screen colours, a shared set so every theme offers the same picks
export const ACCENTS = ["#4580c4", "#1ba1e2", "#00a2ff", "#00aba9", "#339933", "#8cbf26", "#f09609", "#e51400", "#d80073", "#a200ff", "#6a00ff", "#647687"];

export function defaultTheme() {
	const dark = window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches;
	return dark ? "winaero-dark" : "winaero-light";
}

export const themeOf = key => THEMES.find(x => x.key === key) || THEMES[0];

export function applyTheme(key, accent, density) {
	const th = themeOf(key);
	const html = document.documentElement;
	html.dataset.theme = th.key;
	html.dataset.family = th.family;
	html.dataset.mode = th.dark ? "dark" : "light";
	html.dataset.density = density === "compact" ? "compact" : "comfortable";
	html.style.colorScheme = th.dark ? "dark" : "light";
	const a = accent && /^#[0-9a-f]{6}$/i.test(accent) ? accent : null;
	if (a) {
		html.style.setProperty("--accent", a);
		html.style.setProperty("--accent-ink", inkOn(a));
		html.dataset.accent = "custom";
	} else {
		html.style.removeProperty("--accent");
		html.style.removeProperty("--accent-ink");
		delete html.dataset.accent;
	}
	try {
		localStorage.setItem("admin-look", JSON.stringify({ theme: th.key, family: th.family, mode: th.dark ? "dark" : "light", density: html.dataset.density, accent: a, ink: a ? inkOn(a) : null }));
	} catch (e) { /* private mode */ }
}

// black or white text on the accent, whichever reads better (wcag relative luminance)
export function inkOn(hex) {
	const c = [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16) / 255).map(v => (v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4)));
	const L = 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
	return (L + 0.05) / 0.05 > 1.05 / (L + 0.05) ? "#000000" : "#ffffff";
}
