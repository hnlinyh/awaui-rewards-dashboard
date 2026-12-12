// 从原稿 index.html 的 <symbol> 图标表生成 AwAUI 的 Icon 组件。
// 用法：node gen-icon.js <index.html> <Icon.awaui>
"use strict";
const fs = require("fs");

const [src, out] = process.argv.slice(2);
if (!src || !out) {
  console.error("usage: node gen-icon.js <index.html> <Icon.awaui>");
  process.exit(2);
}

const html = fs.readFileSync(src, "utf8");
const re = /<symbol id="i-([\w-]+)"([^>]*)>([\s\S]*?)<\/symbol>/g;
const icons = [];
let m;
while ((m = re.exec(html))) {
  const attrs = {};
  m[2].replace(/([\w-]+)="([^"]*)"/g, (_, k, v) => (attrs[k] = v));
  const body = m[3]
    // 压成一行，去掉源码里的缩进空白
    .replace(/\s+/g, " ")
    .replace(/>\s+</g, "><")
    .trim();
  icons.push({ name: m[1], attrs, body });
}
if (icons.length < 30) {
  console.error("only " + icons.length + " symbols found; aborting");
  process.exit(1);
}

const rootAttrs = (a) =>
  ["viewBox", "fill", "stroke", "stroke-width", "stroke-linecap", "stroke-linejoin"]
    .filter((k) => a[k] !== undefined)
    .map((k) => `${k}="${a[k]}"`)
    .join(" ");

const names = icons.map((i) => JSON.stringify(i.name)).join(", ");

const lines = [];
lines.push("@* 图标：原稿 index.html 顶部的 <symbol> 图标表（lucide 线条图标，统一 24 网格）。");
lines.push("   AwAUI 的内联 <svg> 在编译期序列化成静态文档，不能放表达式，所以每个图标是一段独立的静态 <svg>，按 Name 挑选。");
lines.push("   尺寸由 .od-icon 的 --od-icon-size 决定（默认 1em）。 *@");
lines.push(`@if (Name == ${JSON.stringify(icons[0].name)})`);
let first = true;
for (const ic of icons) {
  if (!first) lines.push(`else if (Name == ${JSON.stringify(ic.name)})`);
  first = false;
  lines.push("{");
  lines.push(`    <svg ${rootAttrs(ic.attrs)} class="od-icon @Cls" style="@Style">${ic.body}</svg>`);
  lines.push("}");
}
lines.push("else");
lines.push("{");
lines.push('    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" class="od-icon @Cls" style="@Style"><circle cx="12" cy="12" r="9"></circle></svg>');
lines.push("}");
lines.push("");
lines.push("@code {");
lines.push('    /// <summary>图标名，即原稿 symbol id 去掉 "i-" 前缀，如 grid / users / terminal。</summary>');
lines.push(`    public string Name { get; set; } = ${JSON.stringify(icons[0].name)};`);
lines.push("");
lines.push("    /// <summary>附加到 svg 上的额外 class（可空）。</summary>");
lines.push('    public string Cls { get; set; } = "";');
lines.push("");
lines.push("    /// <summary>附加到 svg 上的行内样式，如 --od-icon-size:15px。</summary>");
lines.push('    public string Style { get; set; } = "";');
lines.push("}");
lines.push("");

fs.writeFileSync(out, lines.join("\n"), "utf8");
console.log(`wrote ${icons.length} icons to ${out}: ${names}`);
