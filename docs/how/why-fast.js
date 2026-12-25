// 「どうして速いのか」のページの図。計算は speed.js と pack.js、測定値は ../data から読む。
(async () => {
  "use strict";
  const { part, num, el, choices, walk } = window.GuideKit;
  const { bars, hidden, verdict, quiz } = window.LessonKit;
  const pack = window.ApexLesson, speed = window.ApexSpeed;
  const figure = (id) => document.getElementById(id);
  const hex = (b) => b.toString(16).toUpperCase().padStart(2, "0");
  const card = (title, value, note = "", tone = "") => el("div", { class: `result ${tone}` }, el("span", {}, title), el("b", {}, value), el("span", {}, note));
  const time = (ns) => (ns >= 1000 ? `${(ns / 1000).toPrecision(3)} マイクロ秒` : `${ns >= 100 ? Math.round(ns) : ns.toPrecision(3)} ナノ秒`);
  const bytesText = (n) => (n >= 1024 * 1024 ? `${(n / 1048576).toFixed(1)} MB` : n >= 1024 ? `${(n / 1024).toFixed(n < 10240 ? 1 : 0)} KB` : `${num(n)} バイト`);
  const log = (v, lo, hi) => Math.round(lo * (hi / lo) ** (v / 100));

  // 1-1. 1 個ずつか、まとめてか
  {
    const fig = figure("fig-copy"), range = part(fig, "range");
    const lanes = [["1 個ずつ", 1], ["まとめて", 8]];
    let boxes = [];
    const show = (tick) => boxes.forEach(({ slots, head, per }) => {
      const done = Math.min(slots.length, tick * per);
      slots.forEach((s, i) => { s.className = `slot${i < done ? " is-full" : ""}${i < done && i >= done - per && done < slots.length ? " is-now" : ""}`; });
      head.textContent = `${Math.ceil(done / per)} 回${done === slots.length ? "で、運び終わりました" : ""}`;
    });
    const render = () => {
      const n = Number(range.value);
      part(fig, "value").textContent = `${n} 個`;
      boxes = lanes.map(([title, per]) => ({ title, per, head: el("span", {}), slots: Array.from({ length: n }, () => el("div", { class: "slot" })) }));
      part(fig, "lanes").replaceChildren(...boxes.map((b) => el("div", { class: "strip" }, el("div", { class: "strip-head" }, el("b", {}, b.title), b.head), el("div", { class: "slots" }, ...b.slots))));
      walk(fig, 0, 0, () => {}, () => show(n));
    };
    range.addEventListener("input", render);
    part(fig, "play").addEventListener("click", () => { const n = Number(range.value); show(0); walk(fig, n, 70, show, () => show(n)); });
    render();
  }

  // 1-2. 型の並び
  {
    const fig = figure("fig-layout");
    const types = [
      ["横と縦", ["int", "int"], ["横", "縦"]], ["時刻と番号", ["long", "int"], ["時刻", "番号"]],
      ["種類と番号", ["byte", "int"], ["種類", "番号"]], ["番号と種類と数", ["int", "byte", "int"], ["番号", "種類", "数"]]
    ];
    const text = {
      whole: [true, "丸ごと写せます", "すき間がありません。1,000 件並んでいても、1 回でまとめて写せます。"],
      prefix: [true, "前の部分を、そのまま写せます", "すき間は後ろだけです。1 件ごとに、前の部分を写して詰めます。"],
      each: [false, "分けて書きます", "途中にすき間があります。項目ごとに場所を決めて書きます。"]
    };
    const strip = (title, cells, names) => el("div", { class: "strip" }, el("div", { class: "strip-head" }, el("b", {}, title), el("span", {}, `${cells.length} バイト`)),
      el("div", { class: "bytes" }, ...cells.map((c, i) => el("span", { class: `byte wide ${c < 0 ? "k-pad" : ["k-value", "k-mark", "k-name"][c]}`, title: c < 0 ? "すき間" : names[c] }, c < 0 || cells[i - 1] === c ? "" : names[c][0]))));
    choices(part(fig, "choices"), types.map((t) => t[0]), (i) => {
      const [name, kinds, names] = types[i], r = speed.layout(kinds);
      part(fig, "code").textContent = `struct ${name} { ${kinds.map((k, j) => `${k} ${names[j]};`).join(" ")} }`;
      part(fig, "strips").replaceChildren(strip("メモリの中(斜線はすき間)", r.cells, names), strip("保存する形", r.cells.filter((c) => c >= 0), names));
      verdict(fig, ...text[r.kind]);
    });
  }

  // 2-1. 作られるコード
  {
    const fig = figure("fig-code");
    const all = [
      { type: "int", name: "番号", value: 42 }, { type: "bool", name: "動作中", value: true },
      { type: "int?", name: "温度", value: 25 }, { type: "string", name: "名前", value: "Tokyo" }
    ];
    const on = [true, true, true, true];
    let at = 0, lines = [], bytes = [];
    const build = () => {
      const members = all.filter((_, i) => on[i]);
      bytes = pack.flat(pack.apex(members));
      const has = (t) => on[all.findIndex((m) => m.type === t)];
      const fixed = has("int") ? 4 : 0, optional = has("int?") ? 4 : 0;
      const marks = ["1", has("bool") && "(動作中 ? 2 : 0)", has("int?") && `(温度あり ? ${has("bool") ? 4 : 2} : 0)`].filter(Boolean);
      lines = [[`場所 = 確保(${1 + fixed + optional});`, 0, "空きの確認は、この 1 回だけです。次の文字の行までは、もう確かめません。"],
        [`場所[0] = ${marks.join(" | ")};`, 1, marks.length > 1 ? "印を、1 つの式でまとめて作ります。" : "「データがある」の印だけです。"]];
      if (fixed) lines.push(["書く(場所 + 1, 番号);", 1 + fixed, "場所は、組み立てたときに決まっています。探しません。"]);
      if (optional) lines.push([`書く(場所 + ${1 + fixed}, 温度);`, 1 + fixed + optional, "「なし」でも、とりあえず書きます。道を分けないためです。"],
        [`進む(温度あり ? ${1 + fixed + optional} : ${1 + fixed});`, 1 + fixed + optional, "「なし」なら進みません。書いた所は、次の値で上書きされます。"]);
      else if (fixed || has("bool")) lines.push([`進む(${1 + fixed});`, 1 + fixed, "書いた分だけ、まとめて先へ進みます。"]);
      // 文字だけの型では、本物も場所をまとめて取らず、印を 1 つ書くだけになる。
      else lines = [["印を書く(1);", 1, "「データがある」の印だけです。"]];
      if (has("string")) lines.push(["文字を書く(名前);", bytes.length, "文字は長さが決まっていないので、長さを先に書き、空きをもう 1 度確かめます。"]);
      at = 0;
    };
    const render = () => {
      part(fig, "toggles").replaceChildren(...all.map((m, i) => {
        const b = el("button", { type: "button", "aria-pressed": String(on[i]), onclick: () => { on[i] = !on[i]; build(); render(); part(fig, "toggles").children[i].focus(); } }, `${m.name}(${pack.NAMES[m.type]})`);
        b.disabled = on[i] && on.filter(Boolean).length === 1;
        return b;
      }));
      part(fig, "lines").replaceChildren(...lines.map(([code], i) => el("li", { class: i === at - 1 ? "is-on" : i < at ? "is-done" : "" }, el("code", {}, code))));
      const written = at ? lines[at - 1][1] : 0;
      part(fig, "strips").replaceChildren(el("div", { class: "strip" }, el("div", { class: "strip-head" }, el("b", {}, "書いたバイト"), el("span", {}, `${written} バイト`)),
        el("div", { class: "bytes" }, ...bytes.map((b, i) => el("span", { class: `byte ${i < written ? "k-value" : "k-pad"}` }, i < written ? hex(b) : "")))));
      part(fig, "detail").textContent = at ? lines[at - 1][2] : "「1 行進む」を押してください。型を調べる行は、1 つもありません。";
      part(fig, "next").disabled = at === lines.length;
    };
    part(fig, "next").addEventListener("click", () => { at++; render(); });
    part(fig, "again").addEventListener("click", () => { at = 0; render(); });
    build();
    render();
  }

  // 2-2. 調べる回数
  {
    const fig = figure("fig-ask"), range = part(fig, "range");
    const render = () => {
      const n = log(Number(range.value), 1, 100000);
      part(fig, "value").textContent = `${num(n)} 件`;
      bars(part(fig, "bars"), [["書くたびに調べる", n * 4, `${num(n * 4)} 回`], ["先にコードを作る", 0, "0 回", true]], n * 4);
    };
    range.addEventListener("input", render);
    render();
  }

  // 3-1. 8 件を詰める
  {
    const fig = figure("fig-pack");
    const values = [21, 22, 23, 25, 24, 22, 20, 19], on = [true, false, true, true, false, false, true, true];
    const render = () => {
      part(fig, "cells").replaceChildren(...values.map((v, i) => el("button", { type: "button", class: on[i] ? "k-value" : "k-pad", "aria-pressed": String(on[i]), "aria-label": `${i + 1} 件目、${on[i] ? v : "なし"}`,
        onclick: () => { on[i] = !on[i]; render(); part(fig, "cells").children[i].focus(); } }, on[i] ? String(v) : "なし")));
      const picked = [...on.keys()].filter((i) => on[i]), mask = picked.reduce((m, i) => m + 2 ** i, 0);
      const list = values.map((v, i) => (on[i] ? v : null)), written = speed.nullable(list);
      const apex = written.head.length + written.marks.length + written.values.length;
      part(fig, "flow").replaceChildren(
        el("li", {}, "あり・なしの印を作る: ", el("b", {}, on.map(Number).join(" ")), ` → 1 バイトの ${hex(mask)}`),
        el("li", {}, `並べ替え表の ${mask} 番を引く: `, el("b", {}, picked.length ? `${picked.map((i) => i + 1).join("、")} 件目を前へ` : "詰める物はない")),
        el("li", {}, "1 つの命令で並べ替え、", el("b", {}, "いつも 32 バイト書く")),
        el("li", {}, "「ある」数だけ進む: ", el("b", {}, `${picked.length} 件 × 4 = ${picked.length * 4} バイト`)));
      part(fig, "out").replaceChildren(...values.map((_, i) => el("span", { class: i < picked.length ? "k-value" : "k-pad" }, i < picked.length ? String(values[picked[i]]) : "次へ")));
      part(fig, "detail").textContent = picked.length === 8 ? "全部あります。詰める必要はありません。" : `斜線の ${8 - picked.length} マスは、次の 8 件が上から書きつぶします。`;
      bars(part(fig, "bars"), [["MemoryPack", speed.memorySize(8), `${speed.memorySize(8)} バイト`], ["ApexPack", apex, `${apex} バイト`, true]]);
    };
    render();
  }

  // 4. 写し直し
  {
    const fig = figure("fig-grow"), range = part(fig, "range");
    const render = () => {
      const total = log(Number(range.value), 256, 4 * 1024 * 1024), r = speed.growth(total, 256);
      part(fig, "value").textContent = bytesText(total);
      bars(part(fig, "bars"), [
        ["あふれるたびに、倍の箱へ詰め替える", r.restart.moved, bytesText(r.restart.moved)],
        ["ApexPack(長さが分からない型)", r.keep.moved, bytesText(r.keep.moved), true],
        ["ApexPack(長さが分かる型)", 0, "0 バイト", true]]);
      part(fig, "detail").textContent = `詰め替える方法では、${r.restart.times} 回写します。`;
    };
    range.addEventListener("input", render);
    render();
  }

  // 5-1. 辞書
  {
    const fig = figure("fig-dict");
    const base = [[101, 5], [205, 8], [118, 3], [330, 9], [42, 7], [77, 1], [59, 6], [260, 2], [7, 4], [315, 5], [150, 8], [24, 3], [88, 9], [199, 6], [63, 2], [271, 7]];
    let at = 0, dup = false;
    const render = () => {
      const pairs = base.map((p, i) => (dup && i === 9 ? [118, 5] : p));
      const now = speed.dictionary(pairs.slice(0, at)), stopped = now.duplicate >= 0;
      const last = now.steps.length - 1, step = now.steps[last];
      part(fig, "dup").setAttribute("aria-pressed", String(dup));
      const buckets = speed.dictionary(base).size;
      const shelf = Array.from({ length: buckets }, (_, b) => now.steps.reduce((v, s, i) => (s.bucket === b ? i + 1 : v), 0));
      part(fig, "buckets").replaceChildren(...shelf.map((v, b) => el("div", { class: `shelf${step && !stopped && step.bucket === b ? " is-now" : ""}` }, el("small", {}, String(b)), el("b", {}, v ? String(v) : "—"))));
      part(fig, "entries").replaceChildren(...base.map((_, i) => {
        const e = now.entries[i];
        return el("tr", { class: i === last && !stopped ? "is-now" : "" }, el("td", {}, String(i + 1)), ...(e ? [String(e[0]), e[1] < 0 ? "いない" : `${e[1] + 1} 番`, String(e[2]), String(e[3])] : ["", "", "", ""]).map((t, k) => el("td", { class: e && k > 1 ? "k-value" : "" }, t)));
      }));
      const [key] = pairs[Math.max(0, at - 1)];
      part(fig, "detail").textContent = stopped ? `キー ${key} は、${now.entries.findIndex((e) => e[2] === key) + 1} 番にもうあります。作りかけの辞書を捨てて、ふつうの方法でやり直します。`
        : at === 0 ? "まだ空です。" : at === 16 ? "完成です。「追加」を頼んだ回数は 0 回です。"
          : `キー ${key} は、${step.bucket} の棚です。${step.looked.length ? `先にいた ${step.looked.length} 件と、同じキーでないかを確かめました。` : "先にいる人はいません。"}`;
      part(fig, "next").disabled = part(fig, "all").disabled = stopped || at === 16;
    };
    const until = () => { const r = speed.dictionary(base.map((p, i) => (dup && i === 9 ? [118, 5] : p))); return r.duplicate >= 0 ? r.duplicate + 1 : 16; };
    part(fig, "next").addEventListener("click", () => { at++; render(); });
    part(fig, "all").addEventListener("click", () => walk(fig, until() - at, 160, () => { at++; render(); }, () => { at = until(); render(); }));
    part(fig, "again").addEventListener("click", () => { walk(fig, 0, 0, () => {}, () => { at = 0; render(); }); });
    part(fig, "dup").addEventListener("click", () => { dup = !dup; walk(fig, 0, 0, () => {}, () => { at = 0; render(); }); });
    render();
    const measured = [["32 件", 435.0, 235.7], ["1,024 件", 11584.1, 5240.0]];
    part(figure("fig-dict-time"), "bars").replaceChildren(...measured.flatMap(([name, before, after]) => {
      const box = el("div", { class: "pair" });
      bars(box, [[`${name}、工夫なし`, before, time(before)], [`${name}、工夫あり`, after, time(after), true]]);
      return [box];
    }));
  }

  // 測定結果を使う図
  const load = async (name) => {
    const res = await fetch(`../data/${name}`, { cache: "no-cache" });
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    return res.json();
  };
  let arrays, main;
  try {
    [arrays, main] = await Promise.all([load("nullable-array-benchmarks.json"), load("windows-benchmarks.json")]);
  } catch (e) {
    for (const [id, role] of [["fig-null", "note"], ["fig-sparse", "note"], ["fig-quiz", "note"]]) part(figure(id), role).textContent = `測定結果を読み込めませんでした(${e.message})。`;
    return;
  }
  const words = { Faster: "ApexPack が速い", Slower: "MemoryPack が速い", Same: "差なし", Inconclusive: "判定できず" };
  const tone = { Faster: "is-good", Slower: "is-bad" };
  const where = (report, r) => `.NET ${r.runtimeVersion}、${report.environment.cpu.replace(/\((R|TM)\)/g, "")} の Windows で、${report.generatedUtc.slice(0, 10)} に測りました。`;
  const run = main.runtimes.find((r) => r.tfm === "net10.0");
  const find = (id) => run.scenarios.find((s) => s.id === id);

  // 3-2. 「なし」を含む配列
  {
    const fig = figure("fig-null"), runtime = arrays.runtimes[0];
    const key = (s) => s.id.split("_").slice(1).map(Number);
    const unique = (k) => [...new Set(runtime.scenarios.map((s) => key(s)[k]))].sort((a, b) => a - b);
    const sizes = unique(0), nulls = unique(1), size = part(fig, "size"), none = part(fig, "null");
    size.max = sizes.length - 1;
    none.max = nulls.length - 1;
    size.value = sizes.indexOf(4);
    none.value = nulls.indexOf(333);
    const render = () => {
      const [b, p] = [sizes[size.value], nulls[none.value]];
      const s = runtime.scenarios.find((x) => key(x)[0] === b && key(x)[1] === p);
      part(fig, "size-value").textContent = `${b} バイト`;
      part(fig, "null-value").textContent = `${p / 10}%`;
      size.setAttribute("aria-valuetext", `${b} バイト`);
      none.setAttribute("aria-valuetext", `${p / 10}%`);
      bars(part(fig, "bars"), [["MemoryPack", s.mpBytes, `${num(s.mpBytes)} バイト`], ["ApexPack", s.apexBytes, `${num(s.apexBytes)} バイト(${Math.round((1 - s.apexBytes / s.mpBytes) * 100)}% 小さい)`, true]]);
      const speedCard = (title, a, m, v) => card(title, words[v], `ApexPack ${time(a)}、MemoryPack ${time(m)}`, tone[v]);
      part(fig, "result").replaceChildren(speedCard("書き込み", s.apexSerializeNs, s.mpSerializeNs, s.serializeVerdict), speedCard("読み込み", s.apexDeserializeNs, s.mpDeserializeNs, s.deserializeVerdict));
    };
    size.addEventListener("input", render);
    none.addEventListener("input", render);
    render();
    const n = runtime.scenarios.length, tally = (k, v) => runtime.scenarios.filter((s) => s[k] === v).length;
    const smaller = runtime.scenarios.filter((s) => s.apexBytes < s.mpBytes).length;
    part(fig, "summary").textContent = `測った ${n} 条件のうち、${smaller} 条件で ApexPack のほうが小さくなりました。ApexPack のほうが速いのは、書き込みが ${tally("serializeVerdict", "Faster")} 条件、読み込みが ${tally("deserializeVerdict", "Faster")} 条件です。`;
    part(fig, "note").textContent = `${where(arrays, runtime)}「なし」の位置は不規則です。`;
  }

  // 3-3. 「なし」の多い型
  {
    const fig = figure("fig-sparse"), s = find("T3_01_SparseDto");
    const rows = [["大きさ", s.mpBytes, s.apexBytes, (v) => `${v} バイト`], ["書き込み", s.mpSerializeNs, s.apexSerializeNs, time], ["読み込み", s.mpDeserializeNs, s.apexDeserializeNs, time]];
    part(fig, "bars").replaceChildren(...rows.map(([name, m, a, text]) => {
      const box = el("div", { class: "pair" });
      bars(box, [[`${name} MemoryPack`, m, text(m)], [`${name} ApexPack`, a, text(a), true]]);
      return box;
    }));
    part(fig, "note").textContent = `${where(main, run)}`;
  }

  // 6. クイズ
  {
    const fig = figure("fig-quiz");
    const items = [["整数の配列", "Compare_Collection_Array_Int32_1024"], ["構造体の配列", "Compare_Shape_Struct16_Array1024"], ["クラスの配列", "Compare_Shape_Class16_Array1024"]].map(([name, id]) => ({ name, s: find(id) }));
    const same = "丸ごと写せる形です。MemoryPack も丸ごと写すので、差が付きません。";
    const answers = [[false, "差はありませんでした", same], [false, "差はありませんでした", same],
      [true, "正解です", `クラスは、1 件ずつ別の場所に置かれています。丸ごと写せないので、1 件を書く手間の差が 1,024 回分たまります。書き込みは約 ${(items[2].s.mpSerializeNs / items[2].s.apexSerializeNs).toFixed(1)} 倍の速さでした。`]];
    quiz(part(fig, "choices"), items.map((x) => x.name), (i) => {
      if (i >= 0) verdict(fig, ...answers[i]);
      hidden(part(fig, "bars"), i < 0, items.flatMap(({ name, s }, j) => [[`${name} MemoryPack`, s.mpSerializeNs, time(s.mpSerializeNs)], [`${name} ApexPack`, s.apexSerializeNs, time(s.apexSerializeNs), true]]));
      part(fig, "note").textContent = `${where(main, run)}どれも 1,024 件です。`;
    });
  }
})();
