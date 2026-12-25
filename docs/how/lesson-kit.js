// 「しくみを見る」ページの図が使う小さな部品。guide-kit.js の後に読み込む。
window.LessonKit = (() => {
  "use strict";
  const { part, num, el, choices } = window.GuideKit;
  /** 図の横幅。スマートフォンでは狭く描き、文字が小さくならないようにする。 */
  const WIDE = matchMedia("(max-width: 40rem)").matches ? 340 : 640;

  /** 線と点の図。children は [要素名, 属性, 文字]。 */
  function svg(width, height, label, ...children) {
    const make = (tag, props, ...inner) => {
      const node = document.createElementNS("http://www.w3.org/2000/svg", tag);
      for (const [k, v] of Object.entries(props)) node.setAttribute(k, v);
      node.append(...inner);
      return node;
    };
    return make("svg", { viewBox: `0 0 ${width} ${height}`, class: "draw", role: "img", "aria-label": label },
      ...children.map(([tag, props, text]) => make(tag, props, ...(text === undefined ? [] : [text]))));
  }
  /** 棒の一覧。rows は [名前, 値, 表示する文字, 目立たせるか]。 */
  function bars(host, rows, max = Math.max(...rows.map((r) => r[1]))) {
    host.replaceChildren(...rows.map(([name, value, text, main]) => el("div", { class: "bar-row" },
      el("div", { class: "bar-label" }, el("span", {}, name), el("span", {}, text)),
      el("div", { class: "bar-track" }, el("div", { class: main ? "bar" : "bar is-before", style: `width:${100 * value / max}%` })))));
  }
  /** 答えを選ぶ前は、名前だけを見せる。棒の場所は先に取り、選んだときに下の板が動かないようにする。 */
  function hidden(host, isHidden, rows) {
    bars(host, isHidden ? rows.map(([name]) => [name, 0, "？"]) : rows, isHidden ? 1 : undefined);
  }
  function verdict(fig, good, title, text) {
    const box = part(fig, "verdict");
    box.className = `verdict ${good ? "is-good" : "is-bad"}`;
    box.replaceChildren(el("b", {}, title), text);
  }
  /** どれかを選ぶまで答えを見せない choices。onPick に -1 が来たら、まだ選んでいない。 */
  function quiz(host, items, onPick) {
    const box = part(host.closest(".fig"), "verdict");
    box.className = "verdict";
    box.textContent = "まだ選んでいません。";
    let ready = false;
    choices(host, items, (i) => { if (ready) onPick(i); });
    host.querySelector("[aria-pressed=true]").setAttribute("aria-pressed", "false");
    onPick(-1);
    ready = true;
  }
  const hex = (b) => b.toString(16).toUpperCase().padStart(2, "0");
  const size = (segments) => segments.reduce((n, s) => n + s.bytes.length, 0);
  /** 1 マス 1 バイトの帯。onPick があれば、かたまりを押せる。 */
  function strip(title, segments, onPick, isOn = () => false) {
    return el("div", { class: "strip" },
      el("div", { class: "strip-head" }, el("b", {}, title), el("span", {}, `${num(size(segments))} バイト`)),
      el("div", { class: "bytes" }, ...segments.map((s, i) => {
        const bytes = s.bytes.map((b) => el("span", { class: `byte k-${s.kind}` }, hex(b)));
        return onPick
          ? el("button", { type: "button", class: `seg${isOn(s, i) ? " is-on" : ""}`, "aria-label": `${s.label}、${s.bytes.length} バイト`, onclick: () => onPick(s, i) }, ...bytes)
          : el("span", { class: `seg${isOn(s, i) ? " is-on" : ""}` }, ...bytes);
      })));
  }

  /** 押すと意味が出る帯。説明は板の detail に出す。 */
  function tapStrip(fig, title, segments, first = "マスを押すと、意味が出ます。") {
    const draw = (picked) => part(fig, "strips").replaceChildren(strip(title, segments, (s) => { draw(s); part(fig, "detail").textContent = `${s.label}(${s.bytes.length} バイト)`; }, (s) => s === picked));
    draw(null);
    part(fig, "detail").textContent = first;
  }
  return { WIDE, svg, bars, hidden, verdict, quiz, hex, size, strip, tapStrip };
})();
