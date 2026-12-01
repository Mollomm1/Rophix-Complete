import { T } from "../../i18n";

// the auth service sends Discord signup/login failures back as ?discordError=<code>
function text(code) {
	switch (code) {
		case "cancelled": return T("Rophix.Login:Label.DiscordError.cancelled");
		case "expired": return T("Rophix.Login:Label.DiscordError.expired");
		case "failed": return T("Rophix.Login:Label.DiscordError.failed");
		case "unavailable": return T("Rophix.Login:Label.DiscordError.unavailable");
		case "taken": return T("Rophix.Login:Label.DiscordError.taken");
		case "username_taken": return T("Rophix.Login:Label.DiscordError.username_taken");
		case "signup_failed": return T("Rophix.Login:Label.DiscordError.signup_failed");
		case "incomplete": return T("Rophix.Login:Label.DiscordError.incomplete");
		case "not_linked": return T("Rophix.Login:Label.DiscordError.not_linked");
		case "disabled": return T("Rophix.Login:Label.DiscordError.disabled");
		case "link_taken": return T("Rophix.Login:Label.DiscordError.link_taken");
		case "already_linked": return T("Rophix.Login:Label.DiscordError.already_linked");
		case "dm_failed": return T("Rophix.Login:Label.DiscordError.dm_failed");
		default: return T("Rophix.Login:Label.DiscordError.failed");
	}
}

// reads the error once and drops it from the address bar, so a reload doesn't show it again
export function takeDiscordError() {
	try {
		const url = new URL(window.location.href);
		const code = url.searchParams.get("discordError");
		if (!code) return "";
		url.searchParams.delete("discordError");
		window.history.replaceState(window.history.state, "", url.pathname + url.search + url.hash);
		return text(code);
	} catch (e) {
		return "";
	}
}
