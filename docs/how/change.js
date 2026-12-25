// 「型を変えたいとき」の図の動き。読んだ結果は、pack.js の read で実際に読んだ物。
(() => {
  "use strict";
  const { part, el, choices } = window.GuideKit;
  const { verdict, quiz, strip, hex } = window.LessonKit;
  const { NAMES, apex, read, flat, seg, number, text } = window.ApexLesson;
  const figure = (id) => document.getElementById(id);
  const saved = [{ type: "int", name: "番号", value: 42 }, { type: "int?", name: "温度", value: 25 }, { type: "string", name: "名前", value: "Tokyo" }], bytes = apex(saved);
  /** 読めた値の表示。文字に出せない物は □ にする。 */
  const show = (v) => { if (v === null) return "なし"; if (typeof v === "boolean") return v ? "はい" : "いいえ"; if (typeof v !== "string") return String(v); const t = [...v].map((c) => (/[\p{L}\p{N}\p{P}\p{S} ]/u.test(c) ? c : "□")).join(""); return `「${t.slice(0, 16)}${t.length > 16 ? "…" : ""}」`; };

  // 1. 型を変えて読む
  {
    const fig = figure("fig-try");
    let members, used;
    const render = () => {
      const result = read(members.map((m) => m.type), members.map((m) => m.name), flat(bytes));
      const rows = members.map((m, i) => {
        const v = result.values?.[i] ?? null, was = saved[m.from], got = !result.stop, ok = got && !!was && v === was.value;
        const select = el("select", { "aria-label": `${m.name}の型`, onchange: () => { m.type = select.value; render(); } }, ...Object.keys(NAMES).map((t) => el("option", { value: t }, t)));
        select.value = m.type;
        const move = (d, label, mark) => { const b = el("button", { type: "button", "aria-label": `${m.name}を${label}へ`, onclick: () => { [members[i], members[i + d]] = [members[i + d], members[i]]; render(); } }, mark); b.disabled = !members[i + d]; return b; };
        const remove = el("button", { type: "button", "aria-label": `${m.name}を消す`, onclick: () => { members.splice(i, 1); render(); } }, "×");
        remove.disabled = members.length === 1;
        return { ok, row: el("tr", {}, el("td", { class: "nw" }, m.name), el("td", {}, select), el("td", {}, el("div", { class: "seg-buttons" }, move(-1, "上", "↑"), move(1, "下", "↓"), remove)), el("td", { class: ok ? "is-ok" : "is-ng" }, got ? show(v) : "読めない")) };
      });
      part(fig, "rows").replaceChildren(...rows.map((r) => r.row));
      const lost = saved.filter((_, i) => !members.some((m) => m.from === i)).map((m) => m.name), ok = rows.every((r) => r.ok);
      if (result.stop) verdict(fig, false, "例外で止まります", "データが足りないか、決まりに合わない所がありました。気づけるので、まだ安全です。");
      else if (!ok) verdict(fig, false, "止まらずに、違う値になります", "例外が出ません。いちばん気づきにくい間違いです。");
      else if (lost.length) verdict(fig, false, `読めますが、${lost.join("と")}が消えます`, "余ったバイトは、知らせずに捨てます。");
      else verdict(fig, true, "正しく読めます", members.every((m, i) => m.name === saved[i].name) ? "保存したときと同じ型です。" : "名前は保存していないので、変えても困りません。");
      part(fig, "add").disabled = members.length > 5;
    };
    const reset = () => { members = saved.map((m, i) => ({ type: m.type, name: m.name, from: i })); used = 0; render(); };
    part(fig, "strips").append(strip("保存してあるバイト", bytes));
    part(fig, "add").addEventListener("click", () => { members.push({ type: "int", name: `新しい項目${++used}` }); render(); });
    part(fig, "rename").addEventListener("click", () => { members.forEach((m) => { if (m.from !== undefined) m.name = { 番号: "ID", 温度: "気温", 名前: "場所" }[m.name] ?? m.name; }); render(); });
    part(fig, "again").addEventListener("click", reset);
    reset();
  }

  const files = [["版 1", "音量", [seg("ref", "版の番号: 1", [2]), seg("value", "音量: 70", number("int", 70))]],
    ["版 2", "音量、言語", [seg("ref", "版の番号: 2", [3]), seg("value", "音量: 40", number("int", 40)), ...text("言語", "en")]],
    ["版 3", "音量、言語、文字の大きさ", [seg("ref", "版の番号: 3", [4]), seg("value", "音量: 40", number("int", 40)), seg("value", "文字の大きさ: 12", number("int", 12)), ...text("言語", "en")]]];
  // 2. 版の番号
  {
    const fig = figure("fig-version");
    let file = 0, app = 2;
    const render = () => {
      const [, , segments] = files[file];
      part(fig, "strips").replaceChildren(strip(`${files[file][0]} のデータ`, segments, undefined, (s, i) => i === 0));
      part(fig, "code").textContent = ["Serializer.Deserialize<ISettings>(bytes) switch", "{", ...(app > 1 ? ["    SettingsV3 x => x,"] : []), ...(app > 0 ? [app > 1 ? '    SettingsV2 x => new SettingsV3 { Volume = x.Volume, Language = x.Language, Size = 10 },' : "    SettingsV2 x => x,"] : []),
        app ? `    SettingsV1 x => new SettingsV${app + 1} { Volume = x.Volume, Language = "ja"${app > 1 ? ", Size = 10" : ""} },` : "    SettingsV1 x => x,", "}"].join("\n");
      if (file > app) verdict(fig, false, `例外で止まります`, `先頭の ${hex(segments[0].bytes[0])} は、版 ${file + 1} の印です。このプログラムは、その番号を知りません。違う値として読むことはありません。`);
      else {
        const values = [file ? "音量 40" : "音量 70", ...(app > 0 ? [file ? "言語 en" : "言語 ja(足した値)"] : []), ...(app > 1 ? [file > 1 ? "文字の大きさ 12" : "文字の大きさ 10(足した値)"] : [])];
        verdict(fig, true, "正しく読めます", `${values.join("、")}。${file < app ? "古い型で読んでから、足りない所を自分で決めた値で埋めます。" : ""}`);
      }
    };
    choices(part(fig, "file"), files.map((f) => f[0]), (i) => { file = i; render(); });
    choices(part(fig, "app"), files.map((f) => `${f[0]} まで`), (i) => { app = i; render(); }, 2);
  }

  // 3. 更新の順番
  {
    const fig = figure("fig-roll"), names = ["お店 A", "お店 B", "本部"], ready = [false, false, false], writer = part(fig, "writer");
    const boxes = names.map((_, i) => part(fig, `r${i}`));
    const render = () => {
      const bad = names.filter((_, i) => writer.checked && !ready[i]);
      part(fig, "stage").replaceChildren(el("div", { class: "thing" }, el("small", {}, "データを書くプログラム"), el("b", {}, writer.checked ? "版 2 で書く" : "版 1 で書く")),
        ...names.map((n, i) => el("div", { class: `thing${writer.checked && !ready[i] ? " is-bad" : " is-new"}` }, el("small", {}, `${n}(${ready[i] ? "版 1 と 2 を読める" : "版 1 だけ読める"})`), el("b", {}, writer.checked && !ready[i] ? "× 読めない" : "○ 読める"))));
      const all = ready.every(Boolean);
      if (bad.length) verdict(fig, false, "読めない所があります", `${bad.join("と")}は、版 2 を知りません。書く側を先に変えたからです。`);
      else verdict(fig, true, writer.checked ? "終わりました" : all ? "準備ができました" : "まだ全員が読めます", writer.checked ? "どこも止まらずに、版 2 へ移れました。古いデータも、版 1 として読めます。" : all ? "全員が版 2 を読めます。ここで初めて、書く側を変えます。" : "書く側が版 1 のままなので、読む側はいつ更新しても困りません。");
    };
    boxes.forEach((b, i) => b.addEventListener("change", () => { ready[i] = b.checked; render(); }));
    writer.addEventListener("change", render);
    render();
  }

  // 4. 版を付けずに保存してしまったデータ
  {
    const fig = figure("fig-quiz");
    const items = [["Union を付けた型で、そのまま読む", false, "例外で止まります", "先頭の 01 は「データがある」の印です。版の番号ではありません。番号として読むと、ない番号になります。"],
      ["古い型で読んで、版付きで書き直す", true, "そのとおりです", "保存したときと同じ型なら、必ず正しく読めます。一度だけ書き直せば、次からは版で見分けられます。"],
      ["項目を最後に足すだけなら、そのまま読める", false, "例外で止まります", "足した項目の分のバイトがありません。空の値を補うこともしません。"]];
    quiz(part(fig, "choices"), items.map((x) => x[0]), (i) => { if (i >= 0) verdict(fig, ...items[i].slice(1)); part(fig, "bars").replaceChildren(); });
  }
})();
