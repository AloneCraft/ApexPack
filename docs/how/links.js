// 「つながりのあるデータ」の図の動き。バイトは pack.js の group と同じ決まりで作る。
(() => {
  "use strict";
  const { part, num, el, choices, stepper } = window.GuideKit;
  const { svg, hidden, verdict, quiz, strip, size, tapStrip } = window.LessonKit;
  const { seg, text, count, group } = window.ApexLesson;
  const figure = (id) => document.getElementById(id);

  // 1. 同じ物を何度も使う
  {
    const fig = figure("fig-share"), range = part(fig, "range"), fix = part(fig, "fix"), name = "北町の倉庫";
    let tracked = false;
    const bytes = (n, on) => [count("一覧", n), ...Array.from({ length: n }, (_, i) => (on && i ? [seg("ref", "1 番目に書いた物と同じ", [2])] : [seg("mark", on ? "新しい物" : "データがある印", [1]), ...text("名前", name)])).flat()];
    const render = () => {
      const n = Number(range.value);
      part(fig, "value").textContent = `${n} か所`;
      tapStrip(fig, "書いたバイト", bytes(n, tracked), `追跡しないと ${size(bytes(n, false))} バイト、追跡すると ${size(bytes(n, true))} バイト。`);
      part(fig, "objects").replaceChildren(...Array.from({ length: n }, (_, i) => el("div", { class: `thing${fix.checked && (tracked || i === 0) ? " is-new" : ""}` }, el("small", {}, `${i + 1} か所目 → ${tracked ? 1 : i + 1} 個目の物`), el("b", {}, fix.checked && (tracked || i === 0) ? "南町の倉庫" : name))));
      part(fig, "note").textContent = tracked ? `${n} か所とも、同じ 1 個を指しています。1 か所で直せば、全部に効きます。` : `別々の物が ${n} 個できました。1 か所で直しても、ほかは古いままです。`;
    };
    choices(part(fig, "way"), ["追跡しない", "追跡する"], (i) => { tracked = i === 1; render(); });
    range.addEventListener("input", render); fix.addEventListener("change", render);
    render();
  }

  // 2. 輪を書く手順
  {
    // 一覧の件数と、2 件目の参照を除くと、A 1 人を書いた並びになる。
    const fig = figure("fig-loop"), segments = group([{ name: "A", friend: 1 }, { name: "B", friend: 0 }], true).slice(1, 10);
    const steps = [
      [0, "まだ何も書いていません。A の友だちは B、B の友だちは A です。", []],
      [1, "A に会いました。表にないので「新しい物」の 1 を書き、表に入れます。", ["A"]],
      [4, "A の中身を書きます。印と名前です。印には「友だちがいる」も入っています。", ["A"]],
      [5, "友だちの B へ進みます。B も表にないので、1 を書いて表に入れます。", ["A", "B"]],
      [8, "B の中身を書きます。", ["A", "B"]],
      [9, "B の友だちは A です。表の 1 番目にあります。中身は書かず、2 を書いて終わります。", ["A", "B"]]
    ];
    stepper(fig, steps.length, (i) => {
      const [n, message, table] = steps[i], w = 300;
      part(fig, "stage").replaceChildren(svg(w, 110, "A と B が、お互いを指している図",
        ["path", { d: "M85 42 Q150 5 215 42", fill: "none", stroke: "var(--muted)", "stroke-width": 2 }], ["path", { d: "M208 32 L217 43 L203 44 Z", fill: "var(--muted)" }],
        ["path", { d: "M215 74 Q150 110 85 74", fill: "none", stroke: i === 5 ? "var(--bad)" : "var(--muted)", "stroke-width": i === 5 ? 4 : 2 }], ["path", { d: "M92 84 L83 73 L97 72 Z", fill: i === 5 ? "var(--bad)" : "var(--muted)" }],
        ...[["A", 65], ["B", 235]].flatMap(([t, x]) => { const now = (t === "A" ? [1, 2, 5] : [3, 4]).includes(i); return [["circle", { cx: x, cy: 58, r: 26, fill: table.includes(t) ? "var(--value)" : "var(--bg)", stroke: now ? "var(--bad)" : "var(--accent)", "stroke-width": now ? 4 : 2 }], ["text", { x, y: 65, style: "font-size:20px;font-weight:700;text-anchor:middle" }, t]]; })));
      part(fig, "table").textContent = table.length ? table.map((t, k) => `${k + 1} 番目 = ${t}`).join("、") : "空";
      part(fig, "strips").replaceChildren(strip("書いたバイト", segments.slice(0, n)));
      part(fig, "detail").textContent = message;
    });
  }

  // 3. 自分でつなぐ
  {
    const fig = figure("fig-own"), names = ["A", "B", "C", "D"], friend = [1, 2, 0, 0], at = [[80, 45], [260, 45], [260, 155], [80, 155]];
    let tracked = true;
    const selects = names.map((n, i) => part(fig, `f${i}`));
    selects.forEach((s, i) => { s.append(el("option", { value: -1 }, "なし"), ...names.map((n, k) => el("option", { value: k }, k === i ? `${n}(自分)` : n))); s.value = friend[i]; s.addEventListener("change", () => { friend[i] = Number(s.value); render(); }); });
    function render() {
      const lines = friend.flatMap((to, i) => {
        const [x, y] = at[i];
        if (to < 0) return [];
        if (to === i) { const s = x < 170 ? -1 : 1; return [["path", { d: `M${x + 14 * s} ${y - 18} C${x + 60 * s} ${y - 50} ${x + 60 * s} ${y + 50} ${x + 14 * s} ${y + 18}`, fill: "none", stroke: "var(--accent)", "stroke-width": 2 }]]; }
        const [u, v] = at[to], len = Math.hypot(u - x, v - y), dx = (u - x) / len, dy = (v - y) / len, off = 6;   // 往復の線が重ならないよう、少しずらす
        const a = [x + 24 * dx - off * dy, y + 24 * dy + off * dx], b = [u - 27 * dx - off * dy, v - 27 * dy + off * dx];
        return [["path", { d: `M${a} L${b}`, stroke: "var(--accent)", "stroke-width": 2 }], ["path", { d: `M${b} L${[b[0] - 11 * dx - 5 * dy, b[1] - 11 * dy + 5 * dx]} L${[b[0] - 11 * dx + 5 * dy, b[1] - 11 * dy - 5 * dx]} Z`, fill: "var(--accent)" }]];
      });
      part(fig, "stage").replaceChildren(svg(340, 200, `つながり: ${friend.map((t, i) => `${names[i]}の友だちは${t < 0 ? "なし" : names[t]}`).join("、")}`, ...lines,
        ...names.flatMap((n, i) => [["circle", { cx: at[i][0], cy: at[i][1], r: 21, fill: "var(--value)", stroke: "var(--accent)", "stroke-width": 2 }], ["text", { x: at[i][0], y: at[i][1] + 6, style: "font-size:17px;font-weight:700;text-anchor:middle" }, n]])));
      const people = names.map((name, i) => ({ name, friend: friend[i] })), bytes = group(people, tracked), other = group(people, !tracked);
      if (bytes) {
        tapStrip(fig, "List<Person>", bytes);
        verdict(fig, true, `${size(bytes)} バイト`, tracked ? (other ? `追跡しないと ${size(other)} バイトです。` : "輪があります。追跡しないと、書けません。") : `4 人の一覧ですが、読むと ${bytes.filter((s) => s.label.startsWith("印")).length} 人分の物ができます。`);
      } else {
        part(fig, "strips").replaceChildren();
        part(fig, "detail").textContent = "輪をたどると、いつまでも終わりません。";
        verdict(fig, false, "例外で止まります", "ぐるぐる回り続けるので、深すぎる所で止めます。輪をなくすか、追跡してください。");
      }
    }
    choices(part(fig, "way"), ["追跡しない", "追跡する"], (i) => { tracked = i === 1; render(); }, 1);
    render();
  }

  // 4. 追跡の費用。大きさは ApexPack 1.0.1 で書いた結果(group でも同じになる)
  {
    const fig = figure("fig-quiz"), people = Array.from({ length: 1000 }, (_, i) => ({ name: String(i).padStart(4, "0"), friend: -1 }));
    const rows = [["追跡しない", size(group(people, false))], ["追跡する", size(group(people, true))]];
    const items = [["小さくなる", false, "いいえ、大きくなります"], ["変わらない", false, "少しだけ大きくなります"], ["少し大きくなる", true, "そのとおりです"]];
    quiz(part(fig, "choices"), items.map((x) => x[0]), (i) => {
      if (i >= 0) verdict(fig, items[i][1], items[i][2], "同じ人が 2 度出ないので、番号で済む所がありません。「新しい物」の印だけが、1 人に 1 バイトずつ増えます。");
      hidden(part(fig, "bars"), i < 0, rows.map(([n, v]) => [n, v, `${num(v)} バイト`, n === "追跡する"]));
    });
  }
})();
