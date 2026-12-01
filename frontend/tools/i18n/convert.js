//   node tools/i18n/convert.js src/views/games/detail.js [more files...]   (--dry to only report)
const fs = require("fs");
const path = require("path");
const babel = require("@babel/core");

const DATA = __dirname;
const SRC = path.join(__dirname, "..", "..", "src");
const args = process.argv.slice(2);
const dry = args.includes("--dry");
const files = args.filter(a => !a.startsWith("--"));

const readJson = (p, d) => { try { return JSON.parse(fs.readFileSync(p, "utf8")); } catch (e) { return d; } };
const siteEnPath = path.join(DATA, "site_en.json");
const siteEn = readJson(siteEnPath, {});
const en2021 = readJson(path.join(DATA, "roblox", "en_2021.json"), {});
const live = readJson(path.join(DATA, "roblox", "en_us.json"), {});

const norm = s => s.replace(/\s+/g, " ").trim();
const RENAMES = [[/\bexperiences\b/g, "games"], [/\bExperiences\b/g, "Games"], [/\bexperience\b/g, "game"], [/\bExperience\b/g, "Game"],
	[/\bMarketplace\b/g, "Avatar Shop"], [/\bCommunities\b/g, "Groups"], [/\bcommunities\b/g, "groups"], [/\bCommunity\b/g, "Group"], [/\bcommunity\b/g, "group"]];
const undoRenames = s => RENAMES.reduce((a, [re, to]) => a.replace(re, to), s);

const index = new Map();
const add = (text, id, rank) => {
	const k = norm(text);
	if (!k) return;
	const list = index.get(k) || [];
	if (!list.some(x => x.id === id)) list.push({ id, rank });
	index.set(k, list);
};
for (const [ns, kv] of Object.entries(en2021)) for (const [k, v] of Object.entries(kv)) add(v, ns + ":" + k, 0);
for (const [ns, kv] of Object.entries(live)) for (const [k, v] of Object.entries(kv)) { add(v, ns + ":" + k, 1); add(undoRenames(v), ns + ":" + k, 2); }
for (const [ns, kv] of Object.entries(siteEn)) for (const [k, v] of Object.entries(kv)) add(v, ns + ":" + k, ns.startsWith("Rophix.") ? 3 : 0);

const AREAS = [
	[/views\/games|privateServer/, "Games", ["Feature.GameDetails", "Feature.GamePage", "Feature.ExperienceDetails", "Common.VisitGame", "Feature.ServerList", "Feature.PrivateServers", "Feature.VIPServer", "Feature.GamePass", "Feature.GameBadges", "Common.GameSorts", "Feature.VotingPanel"]],
	[/views\/catalog|views\/bundle|catalogItem/, "Catalog", ["Feature.Catalog", "Feature.Item", "Feature.ItemModel", "Purchasing.PurchaseDialog", "Common.AssetTypes"]],
	[/views\/profile|views\/users/, "Profile", ["Feature.Profile", "Feature.ProfileBadges", "Feature.PeopleList", "Feature.Friends"]],
	[/views\/groups|search\/groups/, "Groups", ["Feature.Groups", "Feature.GroupManagement"]],
	[/views\/trades/, "Trades", ["Feature.Trades"]],
	[/views\/my\/account|settings/, "Account", ["Feature.AccountSettings", "Feature.Privacy"]],
	[/views\/my\/messages/, "Messages", ["Feature.Messages", "CommonUI.Messages"]],
	[/views\/friends/, "Friends", ["Feature.Friends", "Feature.AddFriends", "Feature.PeopleList"]],
	[/views\/inventory/, "Inventory", ["Feature.Inventory", "Common.AssetTypes"]],
	[/views\/login|crossdevice/, "Login", ["Authentication.Login", "Authentication.CrossDevice"]],
	[/views\/signup/, "Signup", ["Authentication.SignUp", "Feature.Landing"]],
	[/views\/home/, "Home", ["Feature.Home", "Common.GameSorts"]],
	[/views\/develop|views\/create|userAds/, "Develop", ["Feature.Build", "Feature.ItemConfiguration", "Feature.DeveloperProducts", "Feature.GamePass", "Feature.PromotedChannels"]],
	[/views\/badges/, "Badges", ["Feature.GameBadges", "Feature.ProfileBadges"]],
	[/views\/premium|views\/robux|views\/upgrades|views\/redeem/, "Economy", ["Feature.Premium", "Feature.BuyRobux", "Feature.PaymentRedeem", "Common.PremiumFeatures"]],
	[/views\/transactions/, "Transactions", ["Feature.Transactions"]],
	[/views\/search/, "Search", ["Feature.PlayerSearchResults", "Search.GlobalSearch"]],
	[/views\/my\/avatar/, "Avatar", ["Feature.Avatar", "Common.AssetTypes"]],
	[/notificationPopover/, "Notifications", ["Notifications.NotificationStream"]],
	[/chatContainer/, "Chat", ["Feature.Chat"]],
	[/components\/layout|views\/notApproved|views\/errors/, "Layout", ["CommonUI.Features", "Feature.NotApproved"]],
];
const COMMON = ["CommonUI.Features", "CommonUI.Controls", "CommonUI.Messages", "Common.AlertsAndOptions"];

function areaOf(file) {
	const p = file.replace(/\\/g, "/");
	return AREAS.find(([re]) => re.test(p)) || [null, "Common", []];
}

function pickKey(text, file) {
	const list = index.get(norm(text));
	const [, area, pref] = areaOf(file);
	if (list && list.length) {
		const score = x => {
			const ns = x.id.slice(0, x.id.lastIndexOf(":"));
			const p = pref.indexOf(ns);
			const c = COMMON.indexOf(ns);
			return x.rank * 1000 + (p !== -1 ? p : c !== -1 ? 50 + c : 100);
		};
		return list.slice().sort((a, b) => score(a) - score(b))[0].id;
	}
	const ns = "Rophix." + area;
	const words = norm(text).replace(/[^A-Za-z0-9 ]/g, " ").split(" ").filter(Boolean).slice(0, 6)
		.map(w => w[0].toUpperCase() + w.slice(1)).join("") || "Text";
	let key = "Label." + words, i = 2;
	while (siteEn[ns] && siteEn[ns][key] != null && norm(siteEn[ns][key]) !== norm(text)) key = "Label." + words + i++;
	return ns + ":" + key;
}

function remember(id, text) {
	const c = id.lastIndexOf(":");
	const ns = id.slice(0, c), k = id.slice(c + 1);
	(siteEn[ns] = siteEn[ns] || {})[k] = norm(text);
	add(text, id, ns.startsWith("Rophix.") ? 3 : 0);
}

const ATTRS = ["title", "placeholder", "alt", "aria-label"];
const SKIP_PARENT = ["style", "script", "code", "pre"];
const isText = s => /[A-Za-z]/.test(s) && !/^[\s\d.,:%+\-x/×•|()#@$&*!?]*$/.test(s);

function convert(file) {
	const src = fs.readFileSync(file, "utf8");
	let ast;
	try { ast = babel.parseSync(src, { filename: file, babelrc: false, configFile: false, sourceType: "module", parserOpts: { plugins: ["jsx", "classProperties"] } }); }
	catch (e) { console.error("parse failed " + file + ": " + e.message); return; }
	const edits = []; // [start, end, replacement]
	const report = [];
	const visit = (node, parent) => {
		if (!node || typeof node.type !== "string") return;
		if (node.type === "JSXText" && isText(node.value)) {
			const pname = parent && parent.openingElement && parent.openingElement.name && parent.openingElement.name.name;
			if (SKIP_PARENT.indexOf(pname) === -1) {
				const raw = src.slice(node.start, node.end);
				const lead = raw.match(/^\s*/)[0].length, trail = raw.match(/\s*$/)[0].length;
				const id = pickKey(node.value, file);
				remember(id, node.value);
				edits.push([node.start + lead, node.end - trail, "{T(\"" + id + "\")}"]);
			}
		} else if (node.type === "JSXAttribute" && node.value && node.value.type === "StringLiteral" && node.name && ATTRS.indexOf(node.name.name) !== -1 && isText(node.value.value)) {
			const id = pickKey(node.value.value, file);
			remember(id, node.value.value);
			edits.push([node.value.start, node.value.end, "{T(\"" + id + "\")}"]);
		} else if ((node.type === "StringLiteral" || node.type === "TemplateLiteral") && parent && parent.type !== "ImportDeclaration" && parent.type !== "JSXAttribute" && !(parent.type === "ObjectProperty" && parent.key === node)) {
			const v = node.type === "StringLiteral" ? node.value : node.quasis.map(q => q.value.cooked).join("{…}");
			if (/[A-Za-z]{2,}.*\s.*[A-Za-z]/.test(v) && !/^[a-z0-9 _./:-]+$/.test(v) && !/^(https?:|\/|\.)/.test(v) && !/[A-Za-z]+\.[A-Za-z.]+:[A-Za-z]/.test(v)) {
				const match = node.type === "StringLiteral" && index.get(norm(v)) && pickKey(v, file);
				if (node.type === "StringLiteral" && depth > 0 && safeSpot(node, parent)) {
					const id = match || pickKey(v, file);
					remember(id, v);
					edits.push([node.start, node.end, "T(\"" + id + "\")"]);
				} else report.push(node.loc.start.line + ": " + JSON.stringify(v).slice(0, 110) + (match ? "  -> " + match + (depth > 0 ? "" : " (module top level)") : ""));
			}
		}
		const fn = /Function|ArrowFunction|ClassMethod|ObjectMethod/.test(node.type);
		if (fn) depth++;
		for (const k of Object.keys(node)) {
			if (k === "loc" || k === "start" || k === "end" || k === "leadingComments" || k === "trailingComments") continue;
			const v = node[k];
			if (Array.isArray(v)) v.forEach(c => visit(c, node));
			else if (v && typeof v.type === "string") visit(v, node);
		}
		if (fn) depth--;
	};
	let depth = 0;
	const UI_PROPS = ["text", "title", "message", "label", "body", "heading", "description", "placeholder", "error", "header", "subtitle", "caption", "tooltip", "confirmText", "acceptText", "declineText"];
	const NO_CALL = ["apiUrl", "apiCall", "api", "fetch", "require", "import", "get", "post", "setItem", "getItem", "querySelector", "addEventListener", "getElementById", "createElement", "split", "indexOf", "includes", "startsWith", "endsWith", "replace", "match", "test"];
	const safeSpot = (n, p) => {
		if (p.type === "CallExpression" && p.arguments.indexOf(n) !== -1) {
			const callee = p.callee.type === "MemberExpression" ? p.callee.property.name : p.callee.name;
			if (p.callee.type === "MemberExpression" && p.callee.object.name === "console") return false;
			return NO_CALL.indexOf(callee) === -1;
		}
		if (p.type === "NewExpression") return p.callee.name === "Error";
		if (p.type === "ConditionalExpression") return p.test !== n;
		if (p.type === "LogicalExpression") return p.right === n && (p.operator === "||" || p.operator === "??");
		if (p.type === "ReturnStatement" || p.type === "JSXExpressionContainer") return true;
		if (p.type === "ObjectProperty") return p.value === n && UI_PROPS.indexOf(p.key.name || p.key.value) !== -1;
		return false;
	};
	visit(ast.program, null);
	let out = src;
	edits.sort((a, b) => b[0] - a[0]).forEach(([s, e, r]) => { out = out.slice(0, s) + r + out.slice(e); });
	if (edits.length && !/import \{[^}]*\bt\b[^}]*\} from "[^"]*i18n"/.test(out)) {
		const rel = path.relative(path.dirname(file), path.join(SRC, "i18n")).replace(/\\/g, "/");
		const imp = "import { T } from \"" + (rel.startsWith(".") ? rel : "./" + rel) + "\";\n";
		const lastImport = [...out.matchAll(/^import [^;]*;\s*$/gm)].pop();
		out = lastImport ? out.slice(0, lastImport.index + lastImport[0].length) + "\n" + imp.trimEnd() + out.slice(lastImport.index + lastImport[0].length) : imp + out;
	}
	console.log(file.replace(/\\/g, "/").replace(/^.*src\//, "src/") + ": " + edits.length + " converted" + (report.length ? ", " + report.length + " literals to review" : ""));
	report.forEach(r => console.log("    " + r));
	if (!dry) fs.writeFileSync(file, out);
}

files.forEach(f => convert(path.resolve(f)));
if (!dry) fs.writeFileSync(siteEnPath, JSON.stringify(siteEn, null, 1));
