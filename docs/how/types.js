// 「いろいろな値の書き方」の図の動き。バイトは pack.js で作る。
(() => {
  "use strict";
  const { part, num, el, choices } = window.GuideKit;
  const { hidden, verdict, quiz, hex, tapStrip } = window.LessonKit;
  const { seg, text, count, number } = window.ApexLesson;
  const figure = (id) => document.getElementById(id);
  const int = (name, v) => seg("value", `${name}: ${v}`, number("int", v));

  // 1. 同じ数を、違う型で持つ
  {
    const fig = figure("fig-width"), range = part(fig, "range"), values = [0, 1, 255, 256, 1000, 32767, 32768, 100000, 2147483647, 2147483648, 10000000000];
    range.max = values.length - 1;
    const render = () => {
      const v = values[range.value];
      part(fig, "value").textContent = v < 1e8 ? num(v) : `約 ${Math.round(v / 1e8)} 億`;
      part(fig, "exact").textContent = num(v);
      part(fig, "table").replaceChildren(...["byte", "short", "int", "long", "double", "decimal"].map((type) => {
        const bytes = number(type, v);
        return el("tr", {}, el("td", {}, el("code", {}, type)), el("td", { class: "nw" }, bytes ? `${bytes.length} バイト` : "—"),
          el("td", {}, bytes ? el("div", { class: "bytes" }, ...bytes.map((b) => el("span", { class: `byte ${b ? "k-value" : "k-pad"}` }, hex(b)))) : "この型には入りません"));
      }));
    };
    range.addEventListener("input", render);
    render();
  }

  // 2. 並び
  {
    const fig = figure("fig-list"), range = part(fig, "range");
    const words = ["りんご", "みかん", "tea", "ぶどう", "メロン"], prices = [120, 80, 300, 450, 2800];
    const kinds = [
      ["数の並び", "List<int>", (n) => [count("並び", n), ...prices.slice(0, n).map((v, i) => int(`${i + 1} 件目`, v))]],
      ["文字の並び", "List<string>", (n) => [count("並び", n), ...words.slice(0, n).flatMap((w, i) => text(`${i + 1} 件目`, w))]],
      ["辞書", "Dictionary<string, int>", (n) => [count("辞書", n), ...words.slice(0, n).flatMap((w, i) => [...text("見出し", w), int("中身", prices[i])])]],
      ["並びの並び", "List<List<int>>", (n) => [count("外側", n), ...prices.slice(0, n).flatMap((_, i) => [count(`${i + 1} 番目の並び`, i), ...prices.slice(0, i).map((v) => int("値", v))])]]
    ];
    let kind = 0;
    const render = () => {
      const n = Number(range.value), none = n < 0;
      part(fig, "value").textContent = none ? "null(ない)" : n ? `${n} 件` : "0 件(空)";
      part(fig, "type").textContent = `${kinds[kind][1]}${none ? "?" : ""}`;
      tapStrip(fig, kinds[kind][0], none ? [count("並び", null)] : kinds[kind][2](n), none ? "「ない」は 00 の 1 バイトです。" : n ? "マスを押すと、意味が出ます。" : "「空」は 01 です。「ない」の 00 と見分けられます。");
    };
    range.addEventListener("input", render);
    choices(part(fig, "kind"), kinds.map((k) => k[0]), (i) => { kind = i; render(); });
  }

  // 3. 種類の違う物
  {
    const fig = figure("fig-shapes"), double = (name, v) => seg("value", `${name}: ${v}`, number("double", v));
    const make = {
      circle: () => [seg("ref", "種類の番号: 0(丸)。1 を足して書く", [1]), double("半径", 2), ...text("名前", "丸")],
      box: () => [seg("ref", "種類の番号: 1(箱)。1 を足して書く", [2]), double("幅", 3), double("高さ", 4), ...text("名前", "箱")]
    };
    let list = ["circle", "box"];
    const render = () => {
      part(fig, "shapes").replaceChildren(...(list.length ? list.map((x) => el("span", { class: "chip" }, x === "circle" ? "● 丸" : "■ 箱")) : ["まだ何もありません。"]));
      tapStrip(fig, "List<Shape>", [count("一覧", list.length), ...list.flatMap((x) => make[x]())]);
      for (const k in make) part(fig, k).disabled = list.length >= 6;
    };
    for (const k in make) part(fig, k).addEventListener("click", () => { list.push(k); render(); });
    part(fig, "again").addEventListener("click", () => { list = []; render(); });
    render();
  }

  // 4. 日付。大きさは ApexPack 1.0.1 で書いた結果
  {
    const fig = figure("fig-quiz");
    const rows = [["文字「2026-01-01」", 11003], ["DateTime(日付と時刻)", 8003], ["DateOnly(日付だけ)", 4003]];
    quiz(part(fig, "choices"), rows.map((r) => r[0]), (i) => {
      if (i >= 0) verdict(fig, i === 2, i === 2 ? "そのとおりです" : "もっと小さくできます", i === 0 ? "10 文字なので、1 件に 10 バイトと長さの 1 バイトがかかります。" : i === 1 ? "時刻の分まで場所を取ります。1 件 8 バイトです。" : "1 件 4 バイトで済みます。間違った文字が入る心配もありません。");
      hidden(part(fig, "bars"), i < 0, rows.map(([n, v], k) => [n, v, `${num(v)} バイト`, k === 2]));
    });
  }
})();
