// 「しくみを見る」ページの図が使う、保存形式の写し。ApexPack は書く側と読む側、MemoryPack と JSON は書く側だけ。
// 正本は ../WireFormat.md と ApexPack の実装。形式を変えたら、ここも直し、本物のバイト列と突き合わせること。
(function (root) {
  "use strict";
  const utf8 = new TextEncoder();
  const NAMES = { int: "整数", "int?": "整数(なしあり)", double: "小数", bool: "はい・いいえ", string: "文字", "string?": "文字(なしあり)" };
  const int32 = (v) => [v & 255, (v >> 8) & 255, (v >> 16) & 255, (v >>> 24) & 255];
  const float64 = (v) => [...new Uint8Array(new Float64Array([v]).buffer)];
  const seg = (kind, label, bytes, member = -1) => ({ kind, label, bytes, member });
  const show = (v) => (v === null ? "なし" : typeof v === "boolean" ? (v ? "はい" : "いいえ") : v === "" ? "空" : String(v));

  /** 件数や長さ。0～252 は 1 バイト、65,535 までは 3 バイト、それより大きいと 5 バイト。 */
  function compactUInt(n) {
    if (n <= 0xfc) return [n];
    if (n <= 0xffff) return [0xfd, n & 255, n >> 8];
    return [0xfe, ...int32(n)];
  }
  const isWide = (text) => [...text].some((c) => c.codePointAt(0) > 0xff);
  function chars(text) {
    const wide = isWide(text);
    return Array.from({ length: text.length }, (_, i) => text.charCodeAt(i)).flatMap((c) => (wide ? [c & 255, c >> 8] : [c]));
  }
  /** 1 バイトにまとめる印。1 つ目は「データがある」の印。 */
  const marksOf = (types) => types.map((t, i) => [t, i]).filter(([t]) => t === "bool" || t.endsWith("?"));

  /** 1 件を ApexPack の形で書く。members は { type, name, value } の並び。 */
  function apex(members) {
    const marks = marksOf(members.map((m) => m.type));
    const out = [];
    if (marks.length) {
      const bits = [1, ...marks.map(([t, i]) => (t === "bool" ? Number(members[i].value) : Number(members[i].value !== null)))];
      const bytes = new Array((bits.length + 7) >> 3).fill(0);
      bits.forEach((b, i) => { bytes[i >> 3] |= b << (i & 7); });
      const text = marks.map(([t, i]) => `${members[i].name}は${t === "bool" ? show(members[i].value) : members[i].value === null ? "なし" : "あり"}`);
      out.push(seg("mark", `印: データあり、${text.join("、")}`, bytes));
    } else out.push(seg("mark", "印: データあり", [1]));
    const at = (test, write) => members.forEach((m, i) => { if (test(m.type) && m.value !== null) out.push(...write(m, i)); });
    at((t) => t === "int" || t === "double", (m, i) => [seg("value", `${m.name}: ${m.value}`, m.type === "int" ? int32(m.value) : float64(m.value), i)]);
    at((t) => t === "int?", (m, i) => [seg("value", `${m.name}: ${m.value}`, int32(m.value), i)]);
    at((t) => t.startsWith("string"), (m, i) => {
      const n = m.value.length;
      const head = seg("mark", `${m.name}の長さ: ${n} 文字${n ? `、1 文字を ${isWide(m.value) ? 2 : 1} バイトで書く` : ""}`, compactUInt(((n << 1) | Number(isWide(m.value))) + 1), i);
      return n ? [head, seg("value", `${m.name}: ${m.value}`, chars(m.value), i)] : [head];
    });
    return out;
  }

  /** 同じ 1 件を MemoryPack の形で書く。 */
  function memory(members) {
    return [seg("mark", `項目の数: ${members.length}`, [members.length]), ...members.flatMap(({ type, name, value }, i) => {
      if (type === "bool") return [seg("value", `${name}: ${show(value)}`, [Number(value)], i)];
      if (type === "int") return [seg("value", `${name}: ${value}`, int32(value), i)];
      if (type === "double") return [seg("value", `${name}: ${value}`, float64(value), i)];
      if (type === "int?") return value === null
        ? [seg("mark", `${name}: なし`, [0], i), seg("pad", `${name}の値の場所(使わない)`, [0, 0, 0, 0, 0, 0, 0], i)]
        : [seg("mark", `${name}: あり`, [1], i), seg("pad", "位置をそろえるための空き", [0, 0, 0], i), seg("value", `${name}: ${value}`, int32(value), i)];
      if (value === null) return [seg("mark", `${name}: なし`, int32(-1), i)];
      if (!value) return [seg("mark", `${name}の長さ: 0`, int32(0), i)];
      const bytes = [...utf8.encode(value)];
      return [seg("mark", `${name}のバイト数`, int32(~bytes.length), i), seg("mark", `${name}の文字数`, int32(value.length), i), seg("value", `${name}: ${value}`, bytes, i)];
    })];
  }

  /** 同じ 1 件を JSON で書いた文字。 */
  const json = (members) => JSON.stringify(Object.fromEntries(members.map((m) => [m.name, m.value])));

  /**
   * ApexPack の形を読む。steps は読んだ順の { at, length, label }。
   * 途中で止まったら stop に { at, need, have } を入れる。need は必要なバイト数、have は残りのバイト数。
   */
  function read(types, names, bytes) {
    const steps = [], values = types.map(() => null);
    let at = 0;
    const take = (n, label) => {
      if (n > bytes.length - at) throw { at, need: n, have: bytes.length - at };
      const slice = bytes.slice(at, at + n);
      steps.push({ at, length: n, label });
      at += n;
      return slice;
    };
    const relabel = (text) => { steps.at(-1).label = text; };
    const u32 = (b) => b.reduce((sum, x, i) => sum + x * 2 ** (8 * i), 0);
    try {
      const marks = marksOf(types);
      const first = bytes[0];
      const mask = take(first === 0 ? 1 : (marks.length + 8) >> 3, "印");
      if (first === 0) { relabel("印: データがない"); return { steps, values: null, stop: null }; }
      const present = new Map(marks.map(([, i], n) => [i, (mask[(n + 1) >> 3] >> ((n + 1) & 7)) & 1]));
      relabel(marks.length ? `印: ${marks.map(([t, i]) => `${names[i]}は${t === "bool" ? show(!!present.get(i)) : present.get(i) ? "あり" : "なし"}`).join("、")}` : "印: データあり");
      types.forEach((t, i) => { if (t === "bool") values[i] = !!present.get(i); });
      const each = (test, go) => types.forEach((t, i) => { if (test(t) && present.get(i) !== 0) go(t, i); });
      const number = (t, i) => {
        const b = take(t === "double" ? 8 : 4, names[i]);
        values[i] = t === "double" ? new Float64Array(new Uint8Array(b).buffer)[0] : u32(b) | 0;
        relabel(`${names[i]}: ${values[i]}`);
      };
      each((t) => t === "int" || t === "double", number);
      each((t) => t === "int?", number);
      each((t) => t.startsWith("string"), (t, i) => {
        const start = at, tag = bytes[at];
        take(1, `${names[i]}の長さ`);
        let head = tag;
        if (tag >= 0xfd) {
          if (tag === 0xff) throw { at: start, bad: "FF で始まる長さは、決まりにない" };
          head = u32(take(tag === 0xfd ? 2 : 4, `${names[i]}の長さ`));
          steps.splice(-2, 2, { at: start, length: at - start, label: `${names[i]}の長さ` });
        }
        if (head === 0) { relabel(`${names[i]}: なし`); return; }
        const wide = (head - 1) % 2, n = Math.floor((head - 1) / 2);
        relabel(`${names[i]}の長さ: ${n.toLocaleString("ja-JP")} 文字、1 文字は ${wide + 1} バイト`);
        const b = n ? take(n * (wide + 1), names[i]) : [];
        values[i] = String.fromCharCode(...(wide ? Array.from({ length: n }, (_, k) => b[2 * k] | (b[2 * k + 1] << 8)) : b));
        if (n) relabel(`${names[i]}: ${values[i]}`);
      });
      return { steps, values, stop: null, rest: bytes.length - at };
    } catch (stop) {
      if (stop instanceof Error) throw stop;
      return { steps, values, stop };
    }
  }

  /** 数 1 つを、型ごとの決まった長さで書く。入らない数なら null。 */
  function number(type, v) {
    const [size, lo, hi] = { byte: [1, 0n, 255n], short: [2, -32768n, 32767n], int: [4, -(2n ** 31n), 2n ** 31n - 1n], long: [8, -(2n ** 63n), 2n ** 63n - 1n], double: [8], decimal: [16] }[type];
    if (type === "double") return float64(v);
    const big = BigInt(v), le = (x, n) => Array.from({ length: n }, (_, i) => Number((x >> BigInt(8 * i)) & 255n));
    if (type === "decimal") return [0, 0, 0, v < 0 ? 128 : 0, 0, 0, 0, 0, ...le(big < 0n ? -big : big, 8)];
    return big < lo || big > hi ? null : le(big, size);
  }
  /** 文字 1 つ分。長さの印と、文字の中身。 */
  function text(name, value) {
    const wide = isWide(value), head = seg("mark", `${name}の長さ: ${value.length} 文字、1 文字を ${wide ? 2 : 1} バイトで書く`, compactUInt(((value.length << 1) | Number(wide)) + 1));
    return value ? [head, seg("value", `${name}: ${value}`, chars(value))] : [head];
  }
  /** 並びの頭。件数 + 1 を書く。0 は「並びそのものがない」。 */
  const count = (name, n) => seg("mark", n === null ? `${name}: ない` : `${name}の件数: ${n}(1 を足して書く)`, compactUInt(n === null ? 0 : n + 1));

  /** 名前と友だちを持つ人の一覧。people は { name, friend }、friend は people の番号か -1。輪があるのに tracked でないと null。 */
  function group(people, tracked) {
    const ids = new Map(), out = [count("一覧", people.length)];
    const write = (i, depth) => {
      if (depth > people.length) return false;
      const { name, friend } = people[i];
      if (tracked) {
        if (ids.has(i)) { out.push(seg("ref", `${ids.get(i) + 1} 番目に書いた ${name} と同じ物`, compactUInt(ids.get(i) + 2))); return true; }
        ids.set(i, ids.size);
        out.push(seg("mark", `新しい物(${ids.size} 番目)`, [1]));
      }
      out.push(seg("mark", `印: データあり、友だちは${friend < 0 ? "なし" : "あり"}`, [friend < 0 ? 1 : 3]), ...text("名前", name));
      return friend < 0 || write(friend, depth + 1);
    };
    return people.every((_, i) => write(i, 0)) ? out : null;
  }

  const flat = (segments) => segments.flatMap((s) => s.bytes);
  root.ApexLesson = { NAMES, seg, compactUInt, number, text, count, group, apex, memory, json, read, flat, show, utf8 };
})(globalThis);
