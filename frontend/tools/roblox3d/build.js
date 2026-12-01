// usage: node tools/roblox3d/build.js
const fs = require("fs");
const path = require("path");

const src = path.join(__dirname, "src");
const out = path.join(__dirname, "../../src/public/js/roblox-3d.js");

const files = [
	"3D_three.js",
	"3D_MTLLoader.js",
	"3D_OBJMTLLoader.js",
	"3D_tween.js",
	"3D_RobloxOrbitControls.js",
	"Thumbnails_ThumbnailUtils.js",
	"adapter.js",
	"adapter-animated.js",
];

const patches = [
	[/"https:\/\/t"\+\(i%8\)\.toString\(\)\+"\.rbxcdn\.com\/"\+n/g, " Roblox.ThreeDeeCdn+n"],
	[/\$\.now\(\)/g, "Date.now()"],
	[/o=\$\("#use-dynamic-thumbnail-lighting"\)/g, "o=null"],
];

let body = "var Roblox=window.Roblox=window.Roblox||{};Roblox.FixedUI=Roblox.FixedUI||{isMobile:!1};Roblox.ThreeDeeCdn=Roblox.ThreeDeeCdn||\"https://thumbnails.rophix.lol/3d/\";\n";
for (const f of files) {
	let s = fs.readFileSync(path.join(f.startsWith("adapter") ? __dirname : src, f), "utf8");
	for (const [re, to] of patches) s = s.replace(re, to);
	body += ";// " + f + "\n" + s.trim() + "\n";
}
if (/rbxcdn|\$\(|\$\./.test(body.replace(/\$\{/g, ""))) console.warn("warning: leftover rbxcdn or jquery refs");
fs.mkdirSync(path.dirname(out), { recursive: true });
fs.writeFileSync(out, body);
console.log("wrote", out, body.length);
