// 説明ページの図が使う、保存形式の写し。図に必要な型だけを扱う。
// 正本は WireFormat.md と ApexPack の実装。形式を変えたら、ここも直し、実物のバイト列と突き合わせること。
(function (root) {
  "use strict";

  const utf8 = new TextEncoder();
  const int32 = (v) => [v & 255, (v >> 8) & 255, (v >> 16) & 255, (v >>> 24) & 255];
  const seg = (kind, label, bytes) => ({ kind, label, bytes });

  /** 件数や長さの書き方。0～252 は 1 バイト、65,535 までは 3 バイト、それより大きいと 5 バイト。 */
  function compactUInt(n) {
    if (n <= 0xfc) return [n];
    if (n <= 0xffff) return [0xfd, n & 255, n >> 8];
    return [0xfe, ...int32(n)];
  }

  function apexString(text, name) {
    const wide = [...text].some((c) => c.codePointAt(0) > 0xff);
    const bytes = [];
    for (let i = 0; i < text.length; i++) {
      const c = text.charCodeAt(i);
      bytes.push(c & 255);
      if (wide) bytes.push(c >> 8);
    }
    if (!text.length) return [seg("mark", `${name}の長さ: 0 文字`, [1])];
    const how = wide ? "1 文字を 2 バイトで書く" : "1 文字を 1 バイトで書く";
    return [
      seg("mark", `${name}の長さ: ${text.length} 文字、${how}`, compactUInt(((text.length << 1) | (wide ? 1 : 0)) + 1)),
      seg("value", `${name}: ${text}`, bytes)
    ];
  }

  function mpString(text, name) {
    if (!text.length) return [seg("mark", `${name}の長さ: 0`, int32(0))];
    const bytes = [...utf8.encode(text)];
    return [
      seg("mark", `${name}のバイト数（${bytes.length}）を、印を兼ねた形で書く`, int32(~bytes.length)),
      seg("mark", `${name}の文字数: ${text.length}`, int32(text.length)),
      seg("value", `${name}: ${text}`, bytes)
    ];
  }

  /** 記録 1 件: { id, active, temperature(null 可), name } */
  function apexSensor(s) {
    const mask = 1 | (s.active ? 2 : 0) | (s.temperature === null ? 0 : 4);
    const out = [
      seg("mark", `印: データあり、動作中は${s.active ? "はい" : "いいえ"}、温度は${s.temperature === null ? "なし" : "あり"}`, [mask]),
      seg("value", `番号: ${s.id}`, int32(s.id))
    ];
    if (s.temperature !== null) out.push(seg("value", `温度: ${s.temperature}`, int32(s.temperature)));
    return out.concat(apexString(s.name, "名前"));
  }

  function mpSensor(s) {
    return [
      seg("mark", "項目の数: 4", [4]),
      seg("value", `番号: ${s.id}`, int32(s.id)),
      seg("value", `動作中: ${s.active ? "はい" : "いいえ"}`, [s.active ? 1 : 0]),
      ...mpNullable(s.temperature, "温度"),
      ...mpString(s.name, "名前")
    ];
  }

  function mpNullable(v, name) {
    return v === null
      ? [seg("mark", `${name}: なし`, [0]), seg("pad", `${name}の値の場所（使わない）`, [0, 0, 0, 0, 0, 0, 0])]
      : [seg("mark", `${name}: あり`, [1]), seg("pad", "位置をそろえるための空き", [0, 0, 0]), seg("value", `${name}: ${v}`, int32(v))];
  }

  function jsonSensor(s) {
    const text = (kind, label, t) => seg(kind, label, [...utf8.encode(t)]);
    return [
      text("name", "項目の名前と記号", '{"Id":'),
      text("value", `番号: ${s.id}`, String(s.id)),
      text("name", "項目の名前と記号", ',"Active":'),
      text("value", `動作中: ${s.active ? "はい" : "いいえ"}`, String(s.active)),
      text("name", "項目の名前と記号", ',"Temperature":'),
      text("value", `温度: ${s.temperature === null ? "なし" : s.temperature}`, String(s.temperature)),
      text("name", "項目の名前と記号", ',"Name":"'),
      ...(s.name ? [text("value", `名前: ${s.name}`, s.name)] : []),
      text("name", "記号", '"}')
    ];
  }

  function apexNullableInts(values) {
    const bits = new Array((values.length + 7) >> 3).fill(0);
    values.forEach((v, i) => { if (v !== null) bits[i >> 3] |= 1 << (i & 7); });
    const out = [seg("mark", `件数: ${values.length}（1 を足して書く）`, compactUInt(values.length + 1))];
    if (bits.length) out.push(seg("mark", "あり・なしの印。1 件が 1 ビット", bits));
    values.forEach((v, i) => { if (v !== null) out.push(seg("value", `${i + 1} 番目の値: ${v}`, int32(v))); });
    return out;
  }

  function mpNullableInts(values) {
    const out = [seg("mark", `件数: ${values.length}`, int32(values.length))];
    values.forEach((v, i) => out.push(...mpNullable(v, `${i + 1} 番目`)));
    return out;
  }

  const flat = (segments) => segments.flatMap((s) => s.bytes);

  const api = {
    compactUInt, apexString, mpString, apexSensor, mpSensor, jsonSensor,
    apexNullableInts, mpNullableInts, flat
  };
  if (typeof module === "object" && module.exports) module.exports = api;
  else root.ApexGuideCodec = api;
})(typeof window === "undefined" ? globalThis : window);
