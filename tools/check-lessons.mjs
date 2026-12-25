// 「しくみを見る」ページの計算が、本物の ApexPack と同じバイト列になるかを確かめる。
// 使い方: node tools/check-lessons.mjs
// 期待するバイト列は、ApexPack 1.0.1 で書いた物。保存形式を変えたら、本物で書き直して直す。
import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { existsSync, readFileSync, readdirSync } from "node:fs";
import { fileURLToPath } from "node:url";
const how = new URL("../docs/how/", import.meta.url);
createRequire(import.meta.url)(fileURLToPath(new URL("pack.js", how)));
const L = globalThis.ApexLesson, hex = (bytes) => Buffer.from(bytes).toString("hex").toUpperCase(), written = (segments) => hex(L.flat(segments));
const members = (types, values) => types.split(",").map((type, i) => ({ type, name: `項目${i + 1}`, value: values[i] }));

// 型の 1 件
for (const [types, values, want] of [
  ["int,bool,int?,string", [42, true, null, "Tokyo"], "032A0000000B546F6B796F"],
  ["int,int", [1, 2], "010100000002000000"],
  ["int,bool,int?,string", [7, true, null, "ab"], "0307000000056162"]
]) {
  const m = members(types, values), bytes = L.flat(L.apex(m));
  assert.equal(hex(bytes), want);
  assert.deepEqual(L.read(m.map((x) => x.type), m.map((x) => x.name), bytes).values, values);
}
// 数の型と、並びの頭
for (const [type, value, want] of [["byte", 200, "C8"], ["short", 1000, "E803"], ["int", 100000, "A0860100"], ["long", 9007199254740991, "FFFFFFFFFFFF1F00"], ["double", 100000, "00000000006AF840"], ["decimal", 100000, "0000000000000000A086010000000000"]]) assert.equal(hex(L.number(type, value)), want);
assert.equal(L.number("byte", 256), null);
assert.equal(written([L.count("", 300)]), "FD2D01");
assert.equal(written([L.count("", null)]), "00");
assert.equal(written([L.count("", 2), ...L.text("", "りんご"), ...L.text("", "ab")]), "03088A3093305430056162");
// つながり
const people = (...links) => links.map((friend, i) => ({ name: "ABCD"[i], friend }));
assert.equal(written(L.group(people(-1, 0), false)), "03010341030342010341");
assert.equal(written(L.group(people(1, 0, -1), true)), "040103034101030342020301010343");
assert.equal(L.group(people(1, 0), false), null);

// ページの中のリンク、部品、図の番号が、実際にあるか。
for (const page of readdirSync(how).filter((x) => x.endsWith(".html"))) {
  const html = readFileSync(new URL(page, how), "utf8"), ids = new Set([...html.matchAll(/ id="([^"]+)"/g)].map((m) => m[1]));
  for (const [, link] of html.matchAll(/(?:href|src)="([^"]+)"/g)) {
    const [path, anchor] = link.split("#");
    if (/^https?:/.test(link)) continue;
    if (path === "") assert.ok(ids.has(anchor), `${page}: #${anchor} がない`);
    else assert.ok(existsSync(new URL(path, how)), `${page}: ${path} がない`);
  }
  const script = page.replace(".html", ".js");
  if (existsSync(new URL(script, how))) for (const [, id] of readFileSync(new URL(script, how), "utf8").matchAll(/(?:figure|getElementById)\("([^"]+)"\)/g)) assert.ok(ids.has(id), `${script}: ${id} の図が ${page} にない`);
}
console.log("計算は、本物と同じです。リンクと図もそろっています。");
