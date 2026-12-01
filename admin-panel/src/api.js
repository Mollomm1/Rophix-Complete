import { t } from "./i18n";

// same origin as Roblox.Admin; the session cookie comes from the www login
export async function api(path, opts = {}) {
	const init = { method: opts.method || "GET", credentials: "include", headers: {} };
	if (opts.form) init.body = opts.form;
	else if (opts.body !== undefined) {
		init.headers["Content-Type"] = "application/json";
		init.body = JSON.stringify(opts.body);
	}
	let res;
	try { res = await fetch("/api" + path, init); }
	catch (e) {
		const err = new Error(t("The panel could not reach the server."));
		err.status = 0;
		throw err;
	}
	let data = null;
	try { data = await res.json(); } catch (e) { /* empty body */ }
	if (!res.ok) {
		const msg = data && data.errors && data.errors[0] ? t(data.errors[0].message) : t("Request failed ({status}).", { status: res.status });
		const err = new Error(msg);
		err.status = res.status;
		err.mfa = data && data.mfa; // "enroll" | "verify": the gate wants a 2fa code first
		throw err;
	}
	return data;
}

// upload with progress (fetch can't report it)
export function upload(path, form, onProgress) {
	return new Promise((resolve, reject) => {
		const x = new XMLHttpRequest();
		x.open("POST", "/api" + path);
		x.withCredentials = true;
		x.upload.onprogress = e => { if (e.lengthComputable && onProgress) onProgress(e.loaded / e.total); };
		x.onload = () => {
			let d = null;
			try { d = JSON.parse(x.responseText); } catch (e) { /* empty */ }
			if (x.status >= 200 && x.status < 300) resolve(d);
			else {
				const err = new Error(d && d.errors && d.errors[0] ? t(d.errors[0].message) : t("Request failed ({status}).", { status: x.status }));
				err.status = x.status;
				reject(err);
			}
		};
		x.onerror = () => reject(new Error(t("The panel could not reach the server.")));
		x.send(form);
	});
}

// thumbnails through the panel: 404 while a render is still being made (the Thumb component retries),
// and assets waiting for review still show to reviewers
export const thumbUrl = (kind, id, size) =>
	kind === "Asset"
		? "/api/assets/" + id + "/thumbnail.png?size=" + (size || "420x420")
		: "/api/thumbs/" + kind + "/" + id + ".png?size=" + (size || "150x150");

export const site = path => "https://www.rophix.lol" + path;
