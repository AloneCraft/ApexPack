// 「1 バイトずつ作って、読んでみる」のページの図。バイトは pack.js で作る。
(() => {
  "use strict";
  const { part, num, el, choices, stepper } = window.GuideKit;
  const { bars, hidden, verdict, quiz, hex, size, strip } = window.LessonKit;
  const pack = window.ApexLesson;
  const figure = (id) => document.getElementById(id);
  const sensor = (temperature, name) => [
    { type: "int", name: "番号", value: 42 }, { type: "bool", name: "動作中", value: true },
    { type: "int?", name: "温度", value: temperature }, { type: "string", name: "名前", value: name }
  ];

  // 1. 要らない所を消す
  {
    const fig = figure("fig-erase");
    const name = (field) => `「${field}」は型に書いてあります。順番も決まっているので、書かなくても分かります。`;
    const items = [
      ['{"番号":', 0, name("番号")],
      ["42", 4, "この数は、読む側が知りません。残します。どんな整数でも入るように、4 バイトで書きます。"],
      [',"動作中":', 0, name("動作中")],
      ["true", 0, "4 文字も要りません。はいか、いいえか、だけです。次の章の「印」に入れます。"],
      [',"温度":', 0, name("温度")],
      ["null", 0, "「ない」と分かれば十分です。これも「印」に入れます。値の場所は作りません。"],
      [',"名前":"', 0, `${name("名前")} 代わりに、名前の長さを 1 バイトで書きます。`],
      ["Tokyo", 5, "この文字は、読む側が知りません。残します。英字は 1 文字 1 バイトです。"],
      ['"}', 0, "終わりの記号です。最後の項目を読み終えれば、終わりだと分かります。"]
    ];
    const length = (text) => pack.utf8.encode(text).length;
    let open = new Set();
    const render = (picked = -1) => {
      part(fig, "pieces").replaceChildren(...items.map(([text, keep], i) =>
        el("button", { type: "button", class: `piece${open.has(i) ? (keep ? " is-kept" : " is-gone") : ""}`, onclick: () => { open.add(i); render(i); } }, text)));
      const left = items.reduce((sum, [text, keep], i) => sum + (open.has(i) ? keep : length(text)), 0);
      const done = open.size === items.length;
      part(fig, "total").replaceChildren(`${done ? left + 2 : left} バイト `, el("small", {}, done ? "番号 4、文字 5、印 1、名前の長さ 1" : `はじめは ${items.reduce((n, x) => n + length(x[0]), 0)} バイト`));
      part(fig, "detail").textContent = done && picked < 0 ? "灰色の所が消えました。青い所だけを、そのまま書きます。" : picked < 0 ? "まだ何も消していません。" : items[picked][2];
      part(fig, "all").disabled = done;
    };
    part(fig, "all").addEventListener("click", () => { open = new Set(items.keys()); render(); });
    part(fig, "again").addEventListener("click", () => { open = new Set(); render(); });
    render();
  }

  // 2. ランプ 8 個で 1 バイト
  {
    const fig = figure("fig-lamps");
    const names = ["データがある", "動作中", "温度がある", "電池がある", "屋外", "警告", "停止中", "予備"];
    const on = [true, true, false, true, false, false, false, false];
    const render = () => {
      part(fig, "lamps").replaceChildren(...names.map((n, i) => {
        const b = el("button", { type: "button", class: "lamp", "aria-pressed": String(on[i]), onclick: () => { on[i] = !on[i]; render(); part(fig, "lamps").children[i].focus(); } },
          el("i", {}), el("b", {}, String(2 ** i)), el("span", {}, n));
        b.disabled = i === 0;
        return b;
      }));
      const value = on.reduce((sum, x, i) => sum + (x ? 2 ** i : 0), 0);
      part(fig, "total").replaceChildren(`${on.map((x, i) => (x ? 2 ** i : 0)).filter(Boolean).join(" + ")} = ${value} `, el("small", {}, `バイトで書くと ${hex(value)}`));
    };
    bars(part(fig, "bars"), [["1 つの印に 1 バイトずつ使う", 8, "8 バイト"], ["ランプのように詰める", 1, "1 バイト", true]]);
    render();
  }

  // 3. 自分の型
  {
    const fig = figure("fig-build");
    const fresh = { int: 10, "int?": null, double: 1.5, bool: true, string: "Tokyo", "string?": null };
    const cs = { int: "int", "int?": "int?", double: "double", bool: "bool", string: "string", "string?": "string?" };
    const samples = [
      ["温度計", () => sensor(null, "Tokyo")],
      ["会員", () => [
        { type: "int", name: "番号", value: 1024 }, { type: "string", name: "名前", value: "山田" }, { type: "string?", name: "会社", value: null },
        { type: "int?", name: "年齢", value: null }, { type: "bool", name: "有料", value: false }, { type: "bool", name: "通知", value: true }]],
      ["座標", () => ["x", "y", "z"].map((n, i) => ({ type: "double", name: n, value: i + 0.5 }))],
      ["設定の印", () => ["音", "振動", "字幕", "暗い色", "自動保存", "通知", "位置"].map((n, i) => ({ type: "bool", name: n, value: i % 2 === 0 }))]
    ];
    let members = [], used = 0;
    const renderBytes = () => {
      const lists = [["ApexPack", pack.apex(members)], ["MemoryPack", pack.memory(members)]];
      const draw = (picked) => part(fig, "strips").replaceChildren(...lists.map(([title, segments]) =>
        strip(title, segments, (s) => { draw(s); part(fig, "detail").textContent = `${s.label}(${s.bytes.length} バイト)`; }, (s) => s === picked)));
      draw(null);
      part(fig, "detail").textContent = "マスを押すと、意味が出ます。";
      part(fig, "code").textContent = `[Packable]\npublic partial record 記録(${members.map((m) => `${cs[m.type]} ${m.name}`).join(", ")});`;
      const [a, m, j] = [size(lists[0][1]), size(lists[1][1]), pack.utf8.encode(pack.json(members)).length];
      part(fig, "sizes").textContent = `ApexPack は ${num(a)} バイト、MemoryPack は ${num(m)} バイト`;
      bars(part(fig, "bars"), [["JSON", j, `${num(j)} バイト`], ["MemoryPack", m, `${num(m)} バイト`], ["ApexPack", a, `${num(a)} バイト`, true]]);
    };
    const field = (m) => {
      const change = (v) => { m.value = v; renderBytes(); };
      if (m.type === "bool") {
        const box = el("input", { type: "checkbox", "aria-label": m.name, onchange: () => change(box.checked) });
        box.checked = m.value;
        return [box];
      }
      const text = m.type.startsWith("string"), nullable = m.type.endsWith("?");
      let last = m.value ?? (text ? "メモ" : 25);
      const input = el("input", { type: text ? "text" : "number", value: last, maxlength: 60, step: m.type === "double" ? "any" : 1, "aria-label": `${m.name}の値` });
      input.disabled = m.value === null;
      input.addEventListener("input", () => {
        const v = Number(input.value);
        last = text ? input.value : m.type === "double" ? (Number.isFinite(v) ? v : 0) : Math.max(-(2 ** 31), Math.min(2 ** 31 - 1, Math.trunc(v) || 0));
        change(last);
      });
      input.addEventListener("change", () => { input.value = last; });
      if (!nullable) return [input];
      const none = el("input", { type: "checkbox", onchange: () => { input.disabled = none.checked; change(none.checked ? null : last); } });
      none.checked = m.value === null;
      return [input, el("label", {}, none, " なし")];
    };
    const render = () => {
      part(fig, "members").replaceChildren(...members.map((m, i) => {
        const remove = el("button", { type: "button", "aria-label": `${m.name}を消す`, onclick: () => { members.splice(i, 1); render(); } }, "消す");
        remove.disabled = members.length === 1;
        return el("div", { class: "member" }, el("b", {}, m.name), el("span", {}, pack.NAMES[m.type]), el("div", {}, ...field(m)), remove);
      }));
      [...part(fig, "add").children].forEach((b) => { b.disabled = members.length >= 12; });
      renderBytes();
    };
    part(fig, "add").replaceChildren(...Object.keys(fresh).map((type) =>
      el("button", { type: "button", onclick: () => { members.push({ type, name: `項目${++used}`, value: fresh[type] }); render(); } }, `+ ${pack.NAMES[type]}`)));
    choices(part(fig, "samples"), samples.map((s) => s[0]), (i) => { members = samples[i][1](); used = 0; render(); });
  }

  // 4-1. 前から順に読む
  const good = sensor(25, "東京");
  const types = good.map((m) => m.type), names = good.map((m) => m.name);
  const written = pack.flat(pack.apex(good));
  {
    const fig = figure("fig-read");
    const { steps } = pack.read(types, names, written);
    const why = [
      "まず 1 バイト読みます。ランプから「温度がある」と分かりました。だから、このあと温度を読みます。",
      "番号は、いつも 4 バイトです。",
      "「温度がある」の印がついていたので、4 バイト読みます。印が消えていたら、ここは飛ばします。",
      "名前は長さが決まっていません。だから、先に長さを読みます。",
      "2 文字 × 2 バイトで、4 バイト読みます。残りは 0 バイトです。これで終わりです。"
    ];
    stepper(fig, steps.length + 1, (at) => {
      const segments = steps.map((s, i) => ({ kind: i < at ? (i === 0 || i === 3 ? "mark" : "value") : "pad", label: s.label, bytes: written.slice(s.at, s.at + s.length) }));
      part(fig, "strips").replaceChildren(strip("届いたバイト", segments, null, (_, i) => i === at - 1));
      part(fig, "explain").replaceChildren(...(at ? [el("b", {}, steps[at - 1].label), el("br"), why[at - 1]] : ["まだ何も読んでいません。灰色は、中身が分からないバイトです。"]));
    });
  }

  // 4-2. 1 バイト壊す
  {
    const fig = figure("fig-break");
    const range = part(fig, "range");
    const LENGTH_AT = 9;
    let at = 5, bytes = written.slice();
    const render = () => {
      const r = pack.read(types, names, bytes);
      const broken = bytes[at] !== written[at];
      const segments = bytes.map((b, i) => ({ kind: i === at && broken ? "mark" : "value", label: `${i + 1} バイト目`, bytes: [b] }));
      part(fig, "strips").replaceChildren(strip("届いたバイト", segments, (_, i) => { bytes = written.slice(); at = i; render(); }, (_, i) => i === at));
      part(fig, "which").textContent = `${at + 1} バイト目(元は ${written[at]})`;
      part(fig, "value").textContent = String(bytes[at]);
      range.value = bytes[at];
      const cell = (v, i) => (types[i] === "string" && v !== null ? `「${v}」` : pack.show(v));
      part(fig, "table").replaceChildren(...good.map((m, i) => el("tr", {}, el("td", {}, m.name), el("td", {}, cell(m.value, i)),
        el("td", {}, r.stop || !r.values ? "—" : cell(r.values[i], i)))));
      const same = !r.stop && r.values && good.every((m, i) => m.value === r.values[i]);
      if (r.stop) verdict(fig, true, "止まりました", r.stop.bad ? `${r.stop.bad}からです。` : `${num(r.stop.need)} バイト読みたいのに、残りは ${num(r.stop.have)} バイトだからです。エラーになり、おかしな値は渡りません。`);
      else if (!r.values) verdict(fig, false, "「データがない」と読みました", "1 バイト目が 0 だと、なし(null)という意味になります。");
      else if (same) verdict(fig, true, broken ? "同じ値が読めました" : "正しく読めました", broken ? "使っていない所が変わっただけでした。" : "まだ何も壊していません。");
      else verdict(fig, false, "気づかずに、違う値を読みました", `形は正しいので、止まりません。${r.rest ? `${r.rest} バイト読み残しました。` : ""}`);
    };
    range.addEventListener("input", () => { bytes = written.slice(); bytes[at] = Number(range.value); render(); });
    part(fig, "huge").addEventListener("click", () => { bytes = written.slice(); at = LENGTH_AT; bytes[at] = 251; render(); });
    part(fig, "again").addEventListener("click", () => { bytes = written.slice(); render(); });
    render();

    const count = { stop: 0, wrong: 0, same: 0 };
    for (let i = 0; i < written.length; i++) for (let v = 0; v < 256; v++) {
      if (v === written[i]) continue;
      const copy = written.slice();
      copy[i] = v;
      const r = pack.read(types, names, copy);
      count[r.stop ? "stop" : r.values && good.every((m, k) => m.value === r.values[k]) ? "same" : "wrong"]++;
    }
    const total = count.stop + count.wrong + count.same, every = figure("fig-break-all");
    part(every, "summary").textContent = `${written.length} バイトを 1 つずつ、ほかの 255 通りの数に変えました。全部で ${num(total)} 通りです。`;
    bars(part(every, "bars"), [["止まった", count.stop, `${num(count.stop)} 通り`, true], ["違う値を読んだ", count.wrong, `${num(count.wrong)} 通り`], ["同じ値が読めた", count.same, `${num(count.same)} 通り`]], total);
  }

  // 5. クイズ
  {
    const fig = figure("fig-quiz");
    const items = ["Tokyo Tower", "東京タワー", "Tokyo タワー"].map((text) => {
      const apex = size(pack.apex([{ type: "string", name: "名前", value: text }])) - 1;
      return { text, apex, utf8: pack.utf8.encode(text).length + 1 };
    });
    const answers = [
      [false, "惜しい。12 バイトです", "11 文字を 1 バイトずつで書き、長さの 1 バイトを足します。もう 1 つ、短い物があります。"],
      [true, "正解です。11 バイトです", "5 文字を 2 バイトずつで書き、長さの 1 バイトを足します。文字数が少ないので、英字より短くなりました。"],
      [false, "いちばん長くなりました", "日本語が 1 文字でも入ると、英字も 2 バイトずつになります。9 文字で 18 バイト、長さを足して 19 バイトです。"]
    ];
    quiz(part(fig, "choices"), items.map((x) => x.text), (i) => {
      if (i >= 0) verdict(fig, ...answers[i]);
      part(fig, "note").hidden = i < 0;
      hidden(part(fig, "bars"), i < 0, items.flatMap((x, j) => [[x.text, x.apex, `ApexPack ${x.apex} バイト`, i === j], ["", x.utf8, `UTF-8 なら ${x.utf8} バイト`]]));
    });
  }
})();
