//   node tools/i18n/check.js [files...]   (default: all of src)
const fs = require("fs");
const path = require("path");
const babel = require("@babel/core");

const SRC = path.join(__dirname, "..", "..", "src");
const walk = (d, o) => { for (const f of fs.readdirSync(d)) { const p = path.join(d, f); if (fs.statSync(p).isDirectory()) { if (!/^(i18n|assets|public)$/.test(f)) walk(p, o); } else if (/\.js$/.test(f)) o.push(p); } return o; };
const files = process.argv.slice(2).length ? process.argv.slice(2) : walk(SRC, []);
let bad = 0;
for (const file of files) {
	const src = fs.readFileSync(file, "utf8");
	if (src.indexOf("T(\"") === -1) continue;
	const ast = babel.parseSync(src, { filename: file, babelrc: false, configFile: false, sourceType: "module", parserOpts: { plugins: ["jsx", "classProperties"] } });
	const visit = (n, depth) => {
		if (!n || typeof n.type !== "string") return;
		if (/Function|ArrowFunction|ClassMethod|ObjectMethod/.test(n.type)) depth++;
		if (n.type === "CallExpression" && n.callee.name === "T" && depth === 0) {
			bad++;
			console.log(path.relative(SRC, file).replace(/\\/g, "/") + ":" + n.loc.start.line + "  " + src.slice(n.start, n.end).slice(0, 90));
		}
		for (const k of Object.keys(n)) {
			if (k === "loc" || k === "leadingComments" || k === "trailingComments") continue;
			const v = n[k];
			if (Array.isArray(v)) v.forEach(c => visit(c, depth));
			else if (v && typeof v.type === "string") visit(v, depth);
		}
	};
	visit(ast.program, 0);
}
console.log(bad ? bad + " top level t() calls" : "no top level t() calls");
process.exitCode = bad ? 1 : 0;
