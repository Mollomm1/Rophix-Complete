// bundles the panel into Roblox.Admin/wwwroot (served from disk, no service rebuild needed)
const esbuild = require("esbuild");
const fs = require("fs");
const path = require("path");

const out = path.resolve(__dirname, "../Roblox/src/services/Roblox.Admin/wwwroot");
const build = Date.now().toString(36);

function copyDir(from, to) {
	fs.mkdirSync(to, { recursive: true });
	for (const f of fs.readdirSync(from)) {
		const a = path.join(from, f), b = path.join(to, f);
		if (fs.statSync(a).isDirectory()) copyDir(a, b);
		else fs.copyFileSync(a, b);
	}
}

function statics() {
	fs.mkdirSync(out, { recursive: true });
	const html = fs.readFileSync(path.join(__dirname, "public/index.html"), "utf8").replace(/__BUILD__/g, build);
	fs.writeFileSync(path.join(out, "index.html"), html);
	copyDir(path.join(__dirname, "public/fonts"), path.join(out, "fonts"));
	fs.copyFileSync(path.join(__dirname, "public/roblox-3d.js"), path.join(out, "roblox-3d.js"));
	for (const f of ["favicon.ico", "favicon.svg"]) fs.copyFileSync(path.join(__dirname, "public", f), path.join(out, f));
	const loc = path.join(__dirname, "src/i18n/locales");
	if (fs.existsSync(loc)) copyDir(loc, path.join(out, "i18n"));
}

const opts = {
	entryPoints: [path.join(__dirname, "src/index.js")],
	bundle: true,
	minify: true,
	sourcemap: false,
	target: ["chrome100", "firefox100", "safari15", "edge100"],
	loader: { ".js": "jsx" },
	jsx: "automatic",
	external: ["/fonts/*"],
	outdir: out,
	entryNames: "app",
	logLevel: "info"
};

statics();
if (process.argv.includes("--watch")) esbuild.context(opts).then(c => c.watch());
else esbuild.build(opts).catch(() => process.exit(1));
