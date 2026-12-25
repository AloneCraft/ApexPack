// 「知らない相手のデータを読む」の図の動き。上限の調べ方は、ApexPack の DeserializeSafe と同じ順番と数え方にする。
(() => {
  "use strict";
  const { part, num, el, choices } = window.GuideKit;
  const { svg, bars, verdict, quiz, strip } = window.LessonKit;
  const { seg, compactUInt, number } = window.ApexLesson;
  const figure = (id) => document.getElementById(id);
  const amount = (b) => { for (const [u, n] of [["GB", 1e9], ["MB", 1e6], ["KB", 1e3]]) if (b >= n) return `${(b / n).toLocaleString("ja-JP", { maximumFractionDigits: 1 })} ${u}`; return `${b} バイト`; };

  // 1. 件数のうそ
  {
    const fig = figure("fig-lie"), range = part(fig, "range"), claims = [1, 2, 3, 4, 100, 10000, 1000000, 100000000, 1000000000];
    range.max = claims.length - 1;
    const render = () => {
      const n = claims[range.value], need = 4 * n;
      part(fig, "value").textContent = `${num(n)} 件`;
      part(fig, "strips").replaceChildren(strip("届いたデータ(整数の並び)", [seg("mark", "件数", compactUInt(n + 1)), ...[5, 6, 7].map((v) => seg("value", "値", number("int", v)))], undefined, (s, i) => i === 0));
      bars(part(fig, "bars"), [["件数を信じると、先に用意する場所", need, amount(need), need <= 12], ["実際に残っている中身", 12, "12 バイト", true]]);
      const ok = need <= 12;
      verdict(fig, ok, ok ? "読みます" : "断ります", ok ? `${n} 件で ${need} バイトです。残りの 12 バイトに収まります。${n < 3 ? "余った分は、読まずに終わります。" : ""}` : `${num(n)} 件には ${amount(need)} が要ります。残りは 12 バイトなので、うそだと分かります。場所は用意しません。`);
    };
    range.addEventListener("input", render);
    render();
  }

  // 2. 深さ
  {
    const fig = figure("fig-depth"), range = part(fig, "range"), limits = [8, 64];
    let limit = 8;
    const render = () => {
      const n = Number(range.value), drawn = Math.min(n, 24), shown = Math.min(limit, drawn);
      part(fig, "value").textContent = `${n} 段`;
      part(fig, "stage").replaceChildren(svg(340, 180, `${n} 段の入れ子。${n > limit ? `${limit} 段を超えた所で止まる` : "最後まで読める"}`,
        ...Array.from({ length: drawn }, (_, i) => ["rect", { x: 6 + 6.6 * i, y: 6 + 3.5 * i, width: 328 - 13.2 * i, height: 168 - 7 * i, rx: 5, fill: i < shown ? "var(--value)" : "var(--soft)", stroke: i < shown ? "var(--accent)" : "var(--bad)", "stroke-width": 1.5, ...(i < shown ? {} : { "stroke-dasharray": "4 3" }) }])));
      verdict(fig, n <= limit, n <= limit ? "読みます" : "断ります", n <= limit ? `${n} 段なので、上限の ${limit} 段に収まります。データは、たったの ${n} バイトです。` : `${limit + 1} 段目に入る所で止まります。データは ${n} バイトしかありません。小さなデータでも、深い入れ子は作れます。`);
      part(fig, "note").textContent = n > drawn ? `絵は、外側の ${drawn} 段だけです。` : "四角 1 つが、入れ子の 1 段です。";
    };
    choices(part(fig, "limit"), limits.map((x) => `${x} 段${x === 64 ? "(はじめの設定)" : ""}`), (i) => { limit = limits[i]; render(); });
    range.addEventListener("input", render);
    render();
  }

  // 3. 1 つの件数と、全部の件数
  {
    const fig = figure("fig-total"), outer = part(fig, "outer"), inner = part(fig, "inner"), MAX = 100, TOTAL = 1000;
    const render = () => {
      const o = Number(outer.value), n = Number(inner.value);
      part(fig, "outer-value").textContent = `${o} 個`; part(fig, "inner-value").textContent = `${n} 件`;
      const fail = n > MAX ? 0 : Math.floor((TOTAL - o) / Math.max(n, 1)), stop = n > MAX || (n > 0 && fail < o) ? fail : -1;
      const read = stop < 0 ? o * n + o : o + stop * n;
      part(fig, "slots").replaceChildren(...Array.from({ length: o }, (_, i) => el("span", { class: `slot${stop < 0 || i < stop ? " is-full" : i === stop ? " is-now" : ""}` })));
      bars(part(fig, "bars"), [["いちばん長い並び", Math.min(1, Math.max(o, n) / MAX), `${num(Math.max(o, n))} / 上限 ${MAX}`, Math.max(o, n) <= MAX], ["読んだ件数の合計", read / TOTAL, `${num(read)} / 上限 ${num(TOTAL)}`, stop < 0]], 1);
      verdict(fig, stop < 0, stop < 0 ? "読みます" : "断ります", stop < 0 ? `合計 ${num(read)} 件です。外側の ${o} 個も数えます。` : n > MAX ? `1 つの並びが ${n} 件あります。上限の ${MAX} 件を超えています。` : `${stop + 1} 個目の並びに入る所で、合計が ${num(TOTAL)} 件を超えます。1 つずつは短くても、集まると大きくなります。`);
    };
    outer.addEventListener("input", render); inner.addEventListener("input", render);
    render();
  }

  // 4. 気づけないこと
  {
    const fig = figure("fig-quiz");
    const items = [["途中で切れたデータ", false, "これは断ります", "残りのバイトが足りないので、必ず気づきます。"], ["10 億件だと言う、短いデータ", false, "これは断ります", "図 1 のとおり、場所を用意する前に気づきます。"],
      ["年齢が -5 の、形の正しいデータ", true, "そのとおりです", "整数としては正しいので、そのまま読めます。年齢として正しいかは、あなたのプログラムだけが知っています。"],
      ["別の型で保存したデータ", true, "これも、気づけないことがあります", "型の名前は、保存していません。並びが同じなら、値段の 120 円が年齢の 120 歳になります。"]];
    quiz(part(fig, "choices"), items.map((x) => x[0]), (i) => { if (i >= 0) verdict(fig, ...items[i].slice(1)); part(fig, "bars").replaceChildren(); });
  }
})();
