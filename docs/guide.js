// 説明ページの図の動き。バイト列は guide-codec.js、null 許容配列の測定値は data/nullable-array-benchmarks.json から取る。
(() => {
  "use strict";
  const codec = window.ApexGuideCodec;
  const part = (fig, role) => fig.querySelector(`[data-role="${role}"]`);
  const hex = (b) => b.toString(16).toUpperCase().padStart(2, "0");
  const num = (n) => n.toLocaleString("ja-JP");

  function el(tag, props = {}, ...children) {
    const node = document.createElement(tag);
    for (const [k, v] of Object.entries(props)) {
      if (k === "class") node.className = v;
      else if (k.startsWith("on")) node.addEventListener(k.slice(2), v);
      else node.setAttribute(k, v);
    }
    node.append(...children);
    return node;
  }

  /** 1 マス 1 バイトの帯。かたまりを選ぶと、その意味を detail に出す。 */
  function strip(title, segments, detail, total = codec.flat(segments).length) {
    const bytes = el("div", { class: "bytes" });
    for (const s of segments) {
      const show = () => {
        if (!detail) return;
        detail.closest(".fig").querySelectorAll(".seg.is-on").forEach((x) => x.classList.remove("is-on"));
        button.classList.add("is-on");
        detail.textContent = `${s.label}（${s.bytes.length} バイト）`;
      };
      const button = el("button", { type: "button", class: "seg", "aria-label": `${s.label}、${s.bytes.length} バイト`, onclick: show, onmouseenter: show, onfocus: show },
        ...s.bytes.map((b) => el("span", { class: `byte k-${s.kind}` }, hex(b))));
      bytes.append(button);
    }
    return el("div", { class: "strip" },
      el("div", { class: "strip-head" }, el("b", {}, title), el("span", {}, `${num(total)} バイト`)), bytes);
  }

  /** どれか 1 つを選ぶボタンの並び。 */
  function choices(host, items, onPick, initial = 0) {
    const buttons = items.map((item, i) => el("button", { type: "button", onclick: () => pick(i) }, item));
    const pick = (i) => {
      buttons.forEach((b, j) => b.setAttribute("aria-pressed", String(i === j)));
      onPick(i);
    };
    host.replaceChildren(...buttons);
    pick(initial);
  }

  const sensors = [
    { id: 42, active: true, temperature: null, name: "Tokyo" },
    { id: 42, active: false, temperature: 25, name: "東京" }
  ];
  const sensorText = (s) => `番号 ${s.id} ／ 動作中 ${s.active ? "はい" : "いいえ"} ／ 温度 ${s.temperature ?? "なし"} ／ 名前 ${s.name}`;

  // 1. 大きさの比較
  {
    const fig = document.getElementById("fig-size");
    const detail = part(fig, "detail");
    choices(part(fig, "samples"), ["温度なし・英字の名前", "温度あり・日本語の名前"], (i) => {
      const s = sensors[i];
      part(fig, "record").textContent = sensorText(s);
      detail.textContent = "かたまりを選んでください。";
      part(fig, "strips").replaceChildren(
        strip("JSON", codec.jsonSensor(s), detail),
        strip("MemoryPack", codec.mpSensor(s), detail),
        strip("ApexPack", codec.apexSensor(s), detail));
    });
  }

  // 2. 自分の値で試す
  {
    const fig = document.getElementById("fig-first");
    const detail = part(fig, "detail");
    const values = [{ v: 10, none: false }, { v: 20, none: true }, { v: 30, none: false }, { v: 40, none: false }];
    const current = () => values.map((x) => (x.none ? null : x.v));
    const renderBytes = () => {
      const list = current();
      part(fig, "code").textContent = `int?[] data = [${list.map((v) => v ?? "null").join(", ")}];\nbyte[] bytes = Serializer.Serialize(data);`;
      part(fig, "strips").replaceChildren(
        strip("ApexPack", codec.apexNullableInts(list), detail),
        strip("MemoryPack", codec.mpNullableInts(list), detail));
      detail.textContent = "かたまりを選ぶと、意味が出ます。";
      part(fig, "add").disabled = values.length >= 9;
      part(fig, "remove").disabled = values.length <= 1;
    };
    const renderInputs = () => {
      part(fig, "inputs").replaceChildren(...values.map((x, i) => {
        const input = el("input", { type: "number", value: x.v, min: -2147483648, max: 2147483647, step: 1, "aria-label": `${i + 1} 番目の値` });
        input.disabled = x.none;
        input.addEventListener("input", () => {
          const v = Math.trunc(Number(input.value));
          x.v = Math.max(-2147483648, Math.min(2147483647, Number.isFinite(v) ? v : 0));
          renderBytes();
        });
        input.addEventListener("change", () => { input.value = x.v; });
        const none = el("input", { type: "checkbox" });
        none.checked = x.none;
        none.addEventListener("change", () => { x.none = none.checked; input.disabled = x.none; renderBytes(); });
        return el("div", { class: "cell" }, input, el("label", {}, none, " なし"));
      }));
    };
    part(fig, "add").addEventListener("click", () => { values.push({ v: (values.length + 1) * 10, none: false }); renderInputs(); renderBytes(); });
    part(fig, "remove").addEventListener("click", () => { values.pop(); renderInputs(); renderBytes(); });
    renderInputs();
    renderBytes();
  }

  // 3-1. 1 段ずつ書く
  {
    const fig = document.getElementById("fig-steps");
    const s = sensors[1];
    const segs = codec.apexSensor(s);
    const bitTable = () => {
      const rows = [["1 番目", "データがあるか", "1（ある）"], ["2 番目", "動作中か", "0（いいえ）"], ["3 番目", "温度があるか", "1（ある）"]];
      return el("table", { class: "bits" }, el("thead", {}, el("tr", {}, ...["ビット", "意味", "今の値"].map((t) => el("th", { scope: "col" }, t)))),
        el("tbody", {}, ...rows.map((r) => el("tr", {}, ...r.map((t) => el("td", {}, t))))));
    };
    const steps = [
      { n: 0, text: `これから書くデータです。${sensorText(s)}` },
      { n: 1, text: "はい・いいえ、あり・なしの印を、1 バイトにまとめます。1 バイトには 8 個の印が入ります。", extra: bitTable },
      { n: 2, text: "番号を 4 バイトで書きます。項目の名前は書きません。" },
      { n: 3, text: "温度があるので 4 バイトで書きます。「なし」なら、この場所は要りません。" },
      { n: 4, text: "名前の長さを書きます。日本語なので「1 文字を 2 バイトで書く」という印も入れます。" },
      { n: 5, text: "名前の文字を書いて完成です。読むときは、同じ順に取り出します。" }
    ];
    let at = 0;
    const render = () => {
      const step = steps[at];
      part(fig, "count").textContent = `${at + 1} / ${steps.length}`;
      part(fig, "prev").disabled = at === 0;
      part(fig, "next").disabled = at === steps.length - 1;
      part(fig, "strips").replaceChildren(strip("ここまでに書いたバイト", segs.slice(0, step.n), null));
      part(fig, "explain").replaceChildren(el("p", { class: "detail" }, step.text), ...(step.extra ? [step.extra()] : []));
    };
    part(fig, "prev").addEventListener("click", () => { at--; render(); });
    part(fig, "next").addEventListener("click", () => { at++; render(); });
    render();
  }

  // 3-2. 件数の書き方
  {
    const fig = document.getElementById("fig-header");
    const range = part(fig, "range");
    const render = () => {
      const count = range.value === "0" ? 0 : Math.round(Math.pow(100000, range.value / 100));
      const bytes = codec.compactUInt(count + 1);
      part(fig, "value").textContent = `${num(count)} 件`;
      range.setAttribute("aria-valuetext", `${num(count)} 件`);
      part(fig, "strips").replaceChildren(strip("件数の部分", [{ kind: "mark", label: `件数 ${num(count)}`, bytes }], null));
      part(fig, "detail").textContent = bytes.length === 1
        ? "251 件までは、1 バイトで済みます。"
        : bytes.length === 3 ? "252 件からは 3 バイトです。先頭の FD は「続く 2 バイトが数」という印です。"
          : "65,535 件からは 5 バイトです。先頭の FE は「続く 4 バイトが数」という印です。";
    };
    range.addEventListener("input", render);
    render();
  }

  // 4-1. 辞書の読み込み
  {
    const fig = document.getElementById("fig-dict");
    const range = part(fig, "range");
    const slots = part(fig, "slots");
    const buttons = [...fig.querySelectorAll("[data-mode]")];
    let mode = "on";
    let timer = 0;
    const bulk = () => mode === "on" && Number(range.value) >= 16;
    const render = () => {
      clearInterval(timer);
      const n = Number(range.value);
      part(fig, "value").textContent = `${n} 件`;
      buttons.forEach((b) => b.setAttribute("aria-pressed", String(b.dataset.mode === mode)));
      slots.replaceChildren(...Array.from({ length: n }, () => el("div", { class: "slot is-full" })));
      part(fig, "detail").textContent = bulk()
        ? `追加の命令は 0 回です。重複がないかを確かめながら、${n} 件を配列へ直接並べます。`
        : mode === "on"
          ? `16 件より少ないので、ふつうの方法に戻ります。追加の命令を ${n} 回呼びます。準備の手間のほうが大きいためです。`
          : `追加の命令を ${n} 回呼びます。`;
    };
    const play = () => {
      render();
      if (matchMedia("(prefers-reduced-motion: reduce)").matches) return;
      const cells = [...slots.children];
      cells.forEach((c) => c.classList.remove("is-full"));
      const step = bulk() ? 8 : 1;
      let i = 0;
      timer = setInterval(() => {
        for (let k = 0; k < step && i < cells.length; k++) cells[i++].classList.add("is-full");
        if (i >= cells.length) clearInterval(timer);
      }, 70);
    };
    buttons.forEach((b) => b.addEventListener("click", () => { mode = b.dataset.mode; render(); }));
    range.addEventListener("input", render);
    part(fig, "play").addEventListener("click", play);
    render();
  }

  // 4-2. 実測値（ナノ秒。工夫の前後を交互に 10 回ずつ測った中央値）
  {
    const fig = document.getElementById("fig-dict-time");
    const data = {
      32: [[".NET 9", 433.0, 240.8], [".NET 10", 435.0, 235.7], [".NET 11", 406.4, 224.7]],
      1024: [[".NET 9", 11224.4, 5451.0], [".NET 10", 11584.1, 5240.0], [".NET 11", 11178.5, 5412.6]]
    };
    const time = (ns) => (ns >= 1000 ? `${(ns / 1000).toFixed(2)} マイクロ秒` : `${ns.toFixed(0)} ナノ秒`);
    const bar = (label, ns, max, before) => el("div", { class: "bar-row" },
      el("div", { class: "bar-label" }, el("span", {}, label), el("span", {}, time(ns))),
      el("div", { class: "bar-track" }, el("div", { class: before ? "bar is-before" : "bar", style: `width:${(ns / max) * 100}%` })));
    const keys = [32, 1024];
    choices(part(fig, "counts"), keys.map((k) => `${num(k)} 件`), (i) => {
      const rows = data[keys[i]];
      const max = Math.max(...rows.flatMap((r) => [r[1], r[2]]));
      part(fig, "bars").replaceChildren(...rows.flatMap(([tfm, before, after]) => [
        bar(`${tfm} 工夫なし`, before, max, true), bar(`${tfm} 工夫あり`, after, max, false)]));
    }, 1);
  }

  // 5. 型を変えたとき。結果は ApexPack を実際に動かして確かめた物。
  {
    const fig = document.getElementById("fig-change");
    const bytes = [
      { kind: "mark", label: "データがある印", bytes: [1] },
      { kind: "value", label: "1 つ目の整数", bytes: [1, 0, 0, 0] },
      { kind: "value", label: "2 つ目の整数", bytes: [2, 0, 0, 0] }
    ];
    const cases = [
      ["変えない", "int A\nint B", true, "正しく読めます。", "A = 1、B = 2"],
      ["名前だけ変える", "int First\nint Second", true, "正しく読めます。名前は保存していないので、影響がありません。", "First = 1、Second = 2"],
      ["項目を増やす", "int A\nint B\nint C", false, "例外で止まります。C の分のバイトがありません。", "読み込みは失敗します"],
      ["最後の項目を消す", "int A", false, "エラーになりません。B の値は、知らせずに捨てます。", "A = 1（B は消える）"],
      ["順番を入れ替える", "int B\nint A", false, "エラーになりません。値が、黙って入れ替わります。いちばん危険な変え方です。", "B = 1、A = 2（本当は A = 1、B = 2）"]
    ];
    part(fig, "strips").append(strip("保存されているバイト", bytes, null));
    choices(part(fig, "changes"), cases.map((c) => c[0]), (i) => {
      const [, type, good, text, result] = cases[i];
      part(fig, "newtype").textContent = type;
      const verdict = part(fig, "verdict");
      verdict.className = `verdict ${good ? "is-good" : "is-bad"}`;
      verdict.replaceChildren(el("b", {}, `${good ? "○" : "×"} ${result}`), text);
    }, 4);
  }

  // 6. null 許容配列の条件表
  (async () => {
    const fig = document.getElementById("fig-nullable");
    const result = part(fig, "result");
    let report;
    try {
      const res = await fetch("data/nullable-array-benchmarks.json", { cache: "no-cache" });
      if (!res.ok) throw new Error(`HTTP ${res.status}`);
      report = await res.json();
    } catch (e) {
      result.textContent = `測定データを読み込めませんでした（${e.message}）。`;
      return;
    }
    const runtime = report.runtimes[0];
    const byKey = new Map(runtime.scenarios.map((s) => [s.id.replace("NullableArray_", ""), s]));
    const sizes = [...new Set(runtime.scenarios.map((s) => Number(s.id.split("_")[1])))].sort((a, b) => a - b);
    const nulls = [...new Set(runtime.scenarios.map((s) => Number(s.id.split("_")[2])))].sort((a, b) => a - b);
    const sizeRange = part(fig, "size");
    const nullRange = part(fig, "null");
    const words = { Faster: "ApexPack が速い", Slower: "MemoryPack が速い", Same: "差なし", Inconclusive: "判定できず" };
    const tone = (v) => (v === "Faster" ? "is-good" : v === "Slower" ? "is-bad" : "");
    const pct = (n) => `${n / 10}%`;

    const speedCard = (label, ratio, verdict) => el("div", { class: `result ${tone(verdict)}` },
      el("span", {}, label), el("b", {}, words[verdict]),
      el("span", {}, `ApexPack の速さは、MemoryPack の ${ratio.toFixed(2)} 倍`));

    const heat = part(fig, "map");
    const cells = [];
    const table = el("table", { class: "heat" },
      el("caption", {}, "書き込みの速さの倍率。1 より大きいと ApexPack が速い。マスを選べます。"),
      el("thead", {}, el("tr", {}, el("th", { scope: "col" }, "null"), ...sizes.map((b) => el("th", { scope: "col" }, `${b} B`)))),
      el("tbody", {}, ...nulls.map((n, ri) => el("tr", {}, el("th", { scope: "row" }, pct(n)), ...sizes.map((b, ci) => {
        const s = byKey.get(`${b}_${n}`);
        const button = el("button", { type: "button", class: tone(s.serializeVerdict), "aria-label": `${b} バイト、null ${pct(n)}、${s.serializeSpeedup.toFixed(2)} 倍、${words[s.serializeVerdict]}`,
          onclick: () => { sizeRange.value = ci; nullRange.value = ri; render(); } }, s.serializeSpeedup.toFixed(1));
        cells.push({ ri, ci, button });
        return el("td", {}, button);
      })))));
    heat.replaceChildren(table);

    function render() {
      const ci = Number(sizeRange.value);
      const ri = Number(nullRange.value);
      const s = byKey.get(`${sizes[ci]}_${nulls[ri]}`);
      part(fig, "size-value").textContent = `${sizes[ci]} バイト`;
      part(fig, "null-value").textContent = pct(nulls[ri]);
      sizeRange.setAttribute("aria-valuetext", `${sizes[ci]} バイト`);
      nullRange.setAttribute("aria-valuetext", pct(nulls[ri]));
      cells.forEach((c) => c.button.classList.toggle("is-on", c.ri === ri && c.ci === ci));
      const saved = (1 - s.apexBytes / s.mpBytes) * 100;
      result.replaceChildren(el("div", { class: "result-grid" },
        el("div", { class: "result is-good" }, el("span", {}, "大きさ"), el("b", {}, `${saved.toFixed(0)}% 小さい`), el("span", {}, `${num(s.apexBytes)} バイト。MemoryPack は ${num(s.mpBytes)} バイト`)),
        speedCard("書き込み", s.serializeSpeedup, s.serializeVerdict),
        speedCard("読み込み", s.deserializeSpeedup, s.deserializeVerdict)));
    }
    sizeRange.max = sizes.length - 1;
    nullRange.max = nulls.length - 1;
    sizeRange.addEventListener("input", render);
    nullRange.addEventListener("input", render);
    render();
    const slow = (key) => runtime.scenarios.filter((s) => s[key] === "Slower").length;
    part(fig, "note").textContent = `全 ${runtime.scenarios.length} 条件のうち、MemoryPack のほうが速いのは、書き込みが ${slow("serializeVerdict")} 条件、読み込みが ${slow("deserializeVerdict")} 条件です。`
      + `1,000 件の配列を、.NET ${runtime.runtimeVersion}、${report.environment.cpu} の Windows で測りました（${report.generatedUtc.slice(0, 10)}、${report.environment.initialRuns}～${report.environment.closeRuns} 回の中央値）。null の位置は不規則です。`;
  })();

  // 7. いまの立ち位置
  {
    const fig = document.getElementById("fig-map");
    const states = { done: "確認済み", untested: "未検証", idea: "検討中", no: "対応していない" };
    const items = [
      ["done", ".NET 9・10・11", "Windows と Linux で、自動テストに通しています。"],
      ["done", "ブラウザー（WebAssembly）", "体験版で動きます。速さの比較には使えません。"],
      ["done", "NativeAOT の一部", ".NET 10・11 の Windows で、登録した配列と辞書を往復させました。"],
      ["untested", "macOS と ARM の機械", "確かめた記録がありません。"],
      ["untested", "数の並び順が逆の機械", "逆順の動きは、模擬した試験だけで確かめています。"],
      ["idea", "分かれて届くデータの読み込み", "途中の余分な写しを減らす案があります。効果はまだ測っていません。"],
      ["idea", "圧縮と、ファイルの目次", "設計の案があります。作ると決めた物ではありません。"],
      ["no", "項目を増やしても読める形式", "型を変えるときは、データの書き直しが必要です。"],
      ["no", "MemoryPack のデータの読み込み", "使い方は似ていますが、保存の形式が違います。"]
    ];
    const keys = [null, ...Object.keys(states)];
    choices(part(fig, "filters"), keys.map((k) => (k ? states[k] : "すべて")), (i) => {
      part(fig, "items").replaceChildren(...items.filter((x) => !keys[i] || x[0] === keys[i]).map(([state, title, text]) =>
        el("li", {}, el("span", { class: `tag s-${state}` }, states[state]), el("b", {}, title), text)));
    });
  }
})();
