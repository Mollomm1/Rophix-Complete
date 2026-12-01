const KEY = "rophix.chat.view";

export function loadView() {
	try { return JSON.parse(window.sessionStorage.getItem(KEY) || "{}") || {}; }
	catch (e) { return {}; }
}

export function saveView(patch) {
	try { window.sessionStorage.setItem(KEY, JSON.stringify({ ...loadView(), ...patch })); }
	catch (e) { }
}

// unsent text per conversation
export function loadDraft(id) {
	const v = loadView();
	return (v.drafts && v.drafts[id]) || "";
}

export function saveDraft(id, text) {
	const v = loadView();
	const drafts = { ...(v.drafts || {}) };
	if (text) drafts[id] = text; else delete drafts[id];
	saveView({ drafts });
}
