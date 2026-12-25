// 「どうして速いのか」のページの図が使う計算。ApexPack と .NET の動きの写し。
// 正本は ApexPack の実装(BufferWriter、IntDictionaryBuilder、NullableVector)。変えたら、本物の結果と突き合わせること。
(function (root) {
  "use strict";
  const SIZE = { byte: 1, bool: 1, int: 4, long: 8 };

  /** 構造体のメモリ上の並び。cells は 1 バイトごとの項目番号で、-1 は空き。 */
  function layout(types) {
    const cells = [];
    types.forEach((t, i) => {
      while (cells.length % SIZE[t]) cells.push(-1);
      for (let k = 0; k < SIZE[t]; k++) cells.push(i);
    });
    const align = Math.max(...types.map((t) => SIZE[t]));
    while (cells.length % align) cells.push(-1);
    const wire = types.reduce((n, t) => n + SIZE[t], 0);
    // 空きが後ろだけなら、前から wire バイトを写せば保存形式になる。
    const kind = types.includes("bool") ? "each" : cells.length === wire ? "whole" : cells.indexOf(-1) === wire ? "prefix" : "each";
    return { cells, size: cells.length, wire, kind };
  }

  /** 書く場所が足りなくなるたびに、倍の場所へ移る。total バイト書くあいだに写し直すバイト数。 */
  function growth(total, first = 64) {
    let size = first, moved = 0, times = 0;
    while (size < total) { moved += size; size *= 2; times++; }
    return { restart: { moved: moved + total, times: times + 1 }, keep: { moved: total, times: 1 }, exact: { moved: 0, times: 0 } };
  }

  const PRIMES = [3, 7, 11, 17, 23, 29, 37, 47, 59, 71, 89, 107];
  /** 整数の辞書の中身を組み立てる。steps は 1 件ごとの { bucket, looked, next }。同じキーがあれば duplicate に番号が入る。 */
  function dictionary(pairs) {
    const size = PRIMES.find((p) => p >= pairs.length);
    const buckets = new Array(size).fill(0), entries = [], steps = [];
    for (let i = 0; i < pairs.length; i++) {
      const [key, value] = pairs[i], bucket = (key >>> 0) % size, next = buckets[bucket] - 1, looked = [];
      for (let j = next; j >= 0; j = entries[j][1]) {
        looked.push(j);
        if (entries[j][2] === key) return { size, buckets, entries, steps, duplicate: i };
      }
      entries.push([key, next, key, value]);
      buckets[bucket] = i + 1;
      steps.push({ bucket, looked, next });
    }
    return { size, buckets, entries, steps, duplicate: -1 };
  }

  const int32 = (v) => [v & 255, (v >> 8) & 255, (v >> 16) & 255, (v >>> 24) & 255];
  const count = (n) => (n <= 0xfc ? [n] : [0xfd, n & 255, n >> 8]);
  /** 「なし」を含む整数の並びを、ApexPack の形で書く。 */
  function nullable(values) {
    const marks = new Array((values.length + 7) >> 3).fill(0);
    values.forEach((v, i) => { if (v !== null) marks[i >> 3] |= 1 << (i & 7); });
    const present = values.filter((v) => v !== null);
    return { head: count(values.length + 1), marks, values: present.flatMap(int32) };
  }
  /** 同じ並びを MemoryPack の形で書いた大きさ。件数 4 バイトと、1 件 8 バイト。 */
  const memorySize = (n) => 4 + n * 8;

  root.ApexSpeed = { SIZE, layout, growth, dictionary, nullable, memorySize };
})(globalThis);
