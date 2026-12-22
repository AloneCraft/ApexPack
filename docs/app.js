(function () {
  "use strict";

  const DATA_URL = "data/windows-benchmarks.json";
  const NULLABLE_URL = "data/nullable-array-benchmarks.json";
  const CATEGORIES = ["All", "Tier 1", "Tier 2", "Tier 3", "Shape", "Collection", "Graph", "Nullability"];
  const CATEGORY_LABELS = {
    "All": "すべて",
    "Tier 1": "Tier 1: 基本型・文字列",
    "Tier 2": "Tier 2: 継承・入子",
    "Tier 3": "Tier 3: 大規模/.NET 11",
    "Shape": "値型・参照型",
    "Collection": "配列・リスト・辞書",
    "Graph": "木・共有・循環参照",
    "Nullability": "Null 許容参照"
  };

  // 判定は収集時に tools/BenchmarkStatistics.ps1 が決める。ここでは表示だけを受け持つ。
  const VERDICTS = {
    Faster: { label: "速い", color: "var(--apex)" },
    Same: { label: "差なし", color: "var(--parity)" },
    Inconclusive: { label: "判定できず", color: "var(--undecided)" },
    Slower: { label: "遅い", color: "var(--mp)" }
  };

  const state = {
    data: null,
    nullable: null,
    nullableMetric: "bytesSaved",
    runtimeKey: "net11.0",
    metric: "write",
    mode: "advantage",
    logScale: true,
    category: "All",
    search: "",
    sort: "default",
    demoLoaded: false
  };

  const $ = (id) => document.getElementById(id);
  const tooltip = $("tooltip");

  function fmtNs(v) {
    if (v >= 1_000_000) return (v / 1_000_000).toFixed(2) + " ms";
    if (v >= 1_000) return (v / 1_000).toFixed(2) + " µs";
    if (v >= 100) return v.toFixed(1) + " ns";
    return v.toFixed(2) + " ns";
  }

  function fmtBytes(v) {
    if (v >= 1024 * 1024) return (v / (1024 * 1024)).toFixed(2) + " MiB";
    if (v >= 1024) return (v / 1024).toFixed(1) + " KiB";
    return Math.round(v).toLocaleString("en-US") + " B";
  }

  function fmtMetric(metric, v) {
    return (metric === "write" || metric === "read") ? fmtNs(v) : fmtBytes(v);
  }

  function getMetricPair(s, metric) {
    switch (metric) {
      case "write": return { apex: s.apexSerializeNs, mp: s.mpSerializeNs, label: "書き込み時間" };
      case "read": return { apex: s.apexDeserializeNs, mp: s.mpDeserializeNs, label: "読み込み時間" };
      case "size": return { apex: s.apexBytes, mp: s.mpBytes, label: "出力サイズ" };
      case "writeAlloc": return { apex: s.apexSerializeAllocBytes, mp: s.mpSerializeAllocBytes, label: "書込メモリ割当" };
      case "readAlloc": return { apex: s.apexDeserializeAllocBytes, mp: s.mpDeserializeAllocBytes, label: "読込メモリ割当" };
      default: return { apex: s.apexSerializeNs, mp: s.mpSerializeNs, label: "書き込み時間" };
    }
  }

  function advantagePct(apex, mp) {
    if (mp <= 0 && apex <= 0) return 0;
    if (mp <= 0) return -100;
    return ((mp - apex) / mp) * 100;
  }

  // 選択中の指標の改善率と判定。処理時間は判定と同じ比(同じプロセス内の比の中央値)から求める。
  function getComparison(s, metric) {
    const pair = getMetricPair(s, metric);
    const timed = {
      write: [s.serializeSpeedup, s.serializeSpeedupLow, s.serializeSpeedupHigh, s.serializeVerdict],
      read: [s.deserializeSpeedup, s.deserializeSpeedupLow, s.deserializeSpeedupHigh, s.deserializeVerdict]
    }[metric];
    if (!timed) {
      const adv = advantagePct(pair.apex, pair.mp);
      return { pair, adv, interval: "", color: adv === 0 ? "var(--parity)" : adv > 0 ? "var(--apex)" : "var(--mp)" };
    }
    const [mid, low, high, verdict] = timed;
    const pct = (speedup) => (1 - 1 / speedup) * 100;
    return {
      pair,
      adv: pct(mid),
      interval: `${fmtPct(pct(low))}～${fmtPct(pct(high))}`,
      verdict: VERDICTS[verdict],
      color: VERDICTS[verdict].color
    };
  }

  function fmtPct(value) {
    const text = value.toFixed(1);
    return `${Number(text) > 0 ? "+" : ""}${Number(text) === 0 ? "0.0" : text}%`;
  }

  function verdictLegendHtml() {
    return Object.values(VERDICTS).map((v) =>
      `<span class="legend-item"><i class="swatch" style="background:${v.color}"></i>${v.label}</span>`
    ).join("");
  }

  function speedupRatio(apex, mp) {
    if (apex <= 0 && mp <= 0) return 1;
    if (apex <= 0) return 1;
    return mp / apex;
  }

  function escHtml(str) {
    return String(str)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function showTooltip(ev, html) {
    tooltip.innerHTML = html;
    tooltip.hidden = false;
    const pad = 14;
    const rect = tooltip.getBoundingClientRect();
    let x = ev.clientX + pad;
    let y = ev.clientY + pad;
    if (x + rect.width > window.innerWidth - 8) x = ev.clientX - rect.width - pad;
    if (y + rect.height > window.innerHeight - 8) y = ev.clientY - rect.height - pad;
    tooltip.style.left = Math.max(8, x) + "px";
    tooltip.style.top = Math.max(8, y) + "px";
  }

  function hideTooltip() {
    tooltip.hidden = true;
  }

  function scenarioOverlayHtml(s, titlePrefix) {
    const title = titlePrefix ? `${titlePrefix}: ${s.name}` : s.name;
    const sizeSave = ((s.mpBytes - s.apexBytes) / Math.max(1, s.mpBytes)) * 100;
    const write = getComparison(s, "write");
    const read = getComparison(s, "read");
    return `
      <div class="tooltip-title">${escHtml(title)}</div>
      <div class="tooltip-grid">
        <span class="tooltip-k">書き込み (Apex / MP):</span>
        <span class="tooltip-v">${escHtml(fmtNs(s.apexSerializeNs))} / ${escHtml(fmtNs(s.mpSerializeNs))} (${s.serializeSpeedup.toFixed(2)}×)</span>
        <span class="tooltip-k">書き込みの判定 / 95%区間:</span>
        <span class="tooltip-v">${write.verdict.label} / ${write.interval}</span>
        <span class="tooltip-k">読み込み (Apex / MP):</span>
        <span class="tooltip-v">${escHtml(fmtNs(s.apexDeserializeNs))} / ${escHtml(fmtNs(s.mpDeserializeNs))} (${s.deserializeSpeedup.toFixed(2)}×)</span>
        <span class="tooltip-k">読み込みの判定 / 95%区間:</span>
        <span class="tooltip-v">${read.verdict.label} / ${read.interval}</span>
        <span class="tooltip-k">出力サイズ (Apex / MP):</span>
        <span class="tooltip-v">${s.apexBytes.toLocaleString("en-US")} B / ${s.mpBytes.toLocaleString("en-US")} B (${sizeSave >= 0 ? "-" : "+"}${Math.abs(sizeSave).toFixed(1)}%)</span>
        <span class="tooltip-k">書込割当 (Apex / MP):</span>
        <span class="tooltip-v">${escHtml(fmtBytes(s.apexSerializeAllocBytes))} / ${escHtml(fmtBytes(s.mpSerializeAllocBytes))}</span>
        <span class="tooltip-k">読込割当 (Apex / MP):</span>
        <span class="tooltip-v">${escHtml(fmtBytes(s.apexDeserializeAllocBytes))} / ${escHtml(fmtBytes(s.mpDeserializeAllocBytes))}</span>
        <span class="tooltip-k">測定回数 / 検証:</span>
        <span class="tooltip-v">${s.processes} プロセス / ${s.verified ? "往復一致" : "不一致"}</span>
      </div>
    `;
  }

  function getActiveRuntime() {
    const runtimes = state.data.runtimes || [];
    return runtimes.find((r) => r.tfm === state.runtimeKey) || runtimes[runtimes.length - 1];
  }

  function renderBadges() {
    const env = state.data.environment || {};
    const dt = state.data.generatedUtc ? state.data.generatedUtc.replace("T", " ").replace("Z", " UTC") : "";
    const badges = [
      env.os ? `OS: ${env.os}` : null,
      env.cpu ? `CPU: ${env.cpu}` : null,
      env.memoryPackVersion ? `対照: MemoryPack ${env.memoryPackVersion}` : null,
      env.profile ? `プロファイル: ${env.profile}` : null,
      dt ? `計測: ${dt}` : null
    ].filter(Boolean);
    $("env-badges").innerHTML = badges.map((b) => `<span class="badge">${escHtml(b)}</span>`).join("");
    const dataUpdatedEl = $("data-updated");
    if (dataUpdatedEl && dt) dataUpdatedEl.textContent = dt;
    const pageUpdatedEl = $("page-updated");
    if (pageUpdatedEl && pageUpdatedEl.textContent.includes("__PAGE_UPDATED_AT__")) {
      pageUpdatedEl.textContent = document.lastModified || dt || "--";
    }
  }

  function renderRuntimeTabs() {
    const runtimes = state.data.runtimes || [];
    const btns = runtimes.map((r) =>
      `<button type="button" class="seg-btn ${state.runtimeKey === r.tfm ? "active" : ""}" data-tfm="${escHtml(r.tfm)}">.NET ${escHtml(r.runtimeVersion.split(".")[0])} (${escHtml(r.runtimeVersion)})</button>`
    );
    if (runtimes.length > 1) {
      btns.push(`<button type="button" class="seg-btn ${state.runtimeKey === "compare" ? "active" : ""}" data-tfm="compare">3 ランタイム比較</button>`);
    }
    const host = $("runtime-tabs");
    host.innerHTML = btns.join("");
    host.querySelectorAll(".seg-btn").forEach((b) => {
      b.addEventListener("click", () => {
        state.runtimeKey = b.dataset.tfm;
        renderAll();
      });
    });
  }

  function renderCategoryChips() {
    const host = $("category-chips");
    host.innerHTML = CATEGORIES.map((c) =>
      `<button type="button" class="chip ${state.category === c ? "active" : ""}" data-cat="${escHtml(c)}">${escHtml(CATEGORY_LABELS[c] || c)}</button>`
    ).join("");
    host.querySelectorAll(".chip").forEach((b) => {
      b.addEventListener("click", () => {
        state.category = b.dataset.cat;
        renderScenarioSection();
        renderCategoryChips();
      });
    });
  }

  function renderKpis(rt) {
    const ser = rt.geoMeanSerializeSpeedup;
    const des = rt.geoMeanDeserializeSpeedup;
    const sizePct = (1 - rt.totalSizeRatio) * 100;
    const totalApexB = rt.scenarios.reduce((a, s) => a + s.apexBytes, 0);
    const totalMpB = rt.scenarios.reduce((a, s) => a + s.mpBytes, 0);

    $("kpi-write").textContent = `${ser.toFixed(2)}×`;
    $("kpi-write").style.color = ser >= 1 ? "var(--apex)" : "var(--mp)";
    $("kpi-write-note").textContent = ser >= 1
      ? `MemoryPack より平均 ${((1 - 1 / ser) * 100).toFixed(1)}% 短時間`
      : `MemoryPack より平均 ${((1 / ser - 1) * 100).toFixed(1)}% 長時間`;

    $("kpi-read").textContent = `${des.toFixed(2)}×`;
    $("kpi-read").style.color = des >= 1 ? "var(--read)" : "var(--mp)";
    $("kpi-read-note").textContent = des >= 1
      ? `MemoryPack より平均 ${((1 - 1 / des) * 100).toFixed(1)}% 短時間`
      : `MemoryPack より平均 ${((1 / des - 1) * 100).toFixed(1)}% 長時間`;

    $("kpi-size").textContent = `${sizePct >= 0 ? "-" : "+"}${Math.abs(sizePct).toFixed(1)}%`;
    $("kpi-size").style.color = sizePct >= 0 ? "#4f46e5" : "var(--mp)";
    $("kpi-size-note").textContent = `${fmtBytes(totalApexB)} / ${fmtBytes(totalMpB)}`;

    $("kpi-verified").textContent = `${rt.verifiedCount} / ${rt.scenarioCount} 合格`;
    const total = Object.values(rt.verdicts).reduce((a, n) => a + n, 0);
    $("outcome-bar").innerHTML = Object.entries(VERDICTS).map(([key, v]) =>
      `<div style="width:${(rt.verdicts[key] / total) * 100}%;background:${v.color}" title="${v.label}: ${rt.verdicts[key]}"></div>`
    ).join("");
    $("kpi-outcome-note").textContent =
      `書込・読込の計 ${total} 件: ` + Object.entries(VERDICTS).map(([key, v]) => `${v.label} ${rt.verdicts[key]}`).join(" / ");
  }

  function renderCategorySummaryChart(rt) {
    const groups = [];
    for (const cat of CATEGORIES.slice(1)) {
      const items = rt.scenarios.filter((s) => s.category === cat);
      if (!items.length) continue;
      let logW = 0, logR = 0, apexB = 0, mpB = 0, apexW = 0, mpW = 0, apexD = 0, mpD = 0;
      for (const s of items) {
        logW += Math.log(Math.max(0.01, s.serializeSpeedup));
        logR += Math.log(Math.max(0.01, s.deserializeSpeedup));
        apexB += s.apexBytes;
        mpB += s.mpBytes;
        apexW += s.apexSerializeNs;
        mpW += s.mpSerializeNs;
        apexD += s.apexDeserializeNs;
        mpD += s.mpDeserializeNs;
      }
      groups.push({
        cat,
        label: CATEGORY_LABELS[cat] || cat,
        count: items.length,
        writeX: Math.exp(logW / items.length),
        readX: Math.exp(logR / items.length),
        sizeSavingRatio: mpB > 0 ? mpB / Math.max(1, apexB) : 1,
        apexB, mpB,
        avgApexW: apexW / items.length, avgMpW: mpW / items.length,
        avgApexD: apexD / items.length, avgMpD: mpD / items.length
      });
    }

    const rowH = 44;
    const width = 1040;
    const leftW = 220;
    const rightPad = 90;
    const plotW = width - leftW - rightPad;
    const topPad = 20;
    const height = topPad + groups.length * rowH + 28;
    const maxVal = Math.max(2.5, ...groups.flatMap((g) => [g.writeX, g.readX, g.sizeSavingRatio])) * 1.1;
    const minLog = Math.log10(0.75);
    const maxLog = Math.log10(maxVal);
    const xOf = (v) => leftW + ((Math.log10(Math.max(0.75, v)) - minLog) / (maxLog - minLog)) * plotW;

    let svg = `<svg viewBox="0 0 ${width} ${height}" role="img" aria-label="計測部類別サマリー（対数スケール）">`;
    [0.8, 1, 2, 5, 10, 20, 30].forEach((tick) => {
      if (tick > maxVal) return;
      const x = xOf(tick);
      const isOne = tick === 1;
      svg += `<line x1="${x}" y1="${topPad - 6}" x2="${x}" y2="${height - 22}" stroke="${isOne ? "#0f172a" : "#e2e8f0"}" stroke-width="${isOne ? 1.5 : 1}" ${isOne ? 'stroke-dasharray="4 3"' : ""} />`;
      svg += `<text x="${x}" y="${height - 6}" text-anchor="middle" font-size="11" fill="#475569">${tick === 0.8 ? "0.8" : tick}×</text>`;
    });

    groups.forEach((g, idx) => {
      const y = topPad + idx * rowH;
      if (idx % 2 === 1) {
        svg += `<rect x="0" y="${y}" width="${width}" height="${rowH}" fill="#f8fafc" />`;
      }
      svg += `<text x="${leftW - 12}" y="${y + 20}" text-anchor="end" font-size="12" font-weight="600" fill="#0f172a">${escHtml(g.label)}</text>`;
      svg += `<text x="${leftW - 12}" y="${y + 34}" text-anchor="end" font-size="11" fill="#64748b">${g.count} 件 · ${escHtml(fmtBytes(g.apexB))} / ${escHtml(fmtBytes(g.mpB))}</text>`;

      const bars = [
        { val: g.writeX, color: "var(--apex)", dy: 7 },
        { val: g.readX, color: "var(--read)", dy: 18 },
        { val: g.sizeSavingRatio, color: "var(--size)", dy: 29 }
      ];
      for (const b of bars) {
        const w = Math.max(2, xOf(b.val) - leftW);
        svg += `<rect class="cat-bar" data-idx="${idx}" x="${leftW}" y="${y + b.dy}" width="${w}" height="9" rx="2" fill="${b.color}" />`;
        svg += `<text x="${leftW + w + 6}" y="${y + b.dy + 8}" font-size="10" font-weight="600" fill="#334155">${b.val.toFixed(2)}×</text>`;
      }
    });

    svg += `<text x="${xOf(1)}" y="${topPad - 9}" text-anchor="middle" font-size="10" font-weight="700" fill="#0f172a">MemoryPack (1.0×)</text>`;
    svg += `</svg>`;

    const host = $("category-chart");
    host.innerHTML = svg;
    host.querySelectorAll(".cat-bar").forEach((el) => {
      const g = groups[Number(el.dataset.idx)];
      el.addEventListener("mousemove", (ev) => {
        const sizePct = ((g.mpB - g.apexB) / Math.max(1, g.mpB)) * 100;
        showTooltip(ev, `
          <div class="tooltip-title">${escHtml(g.label)} (${g.count} 項目)</div>
          <div class="tooltip-grid">
            <span class="tooltip-k">書込倍率 / 平均時間:</span>
            <span class="tooltip-v">${g.writeX.toFixed(2)}× (${escHtml(fmtNs(g.avgApexW))} / ${escHtml(fmtNs(g.avgMpW))})</span>
            <span class="tooltip-k">読込倍率 / 平均時間:</span>
            <span class="tooltip-v">${g.readX.toFixed(2)}× (${escHtml(fmtNs(g.avgApexD))} / ${escHtml(fmtNs(g.avgMpD))})</span>
            <span class="tooltip-k">合計サイズ (Apex / MP):</span>
            <span class="tooltip-v">${escHtml(fmtBytes(g.apexB))} / ${escHtml(fmtBytes(g.mpB))} (${sizePct >= 0 ? "-" : "+"}${Math.abs(sizePct).toFixed(1)}%)</span>
          </div>
        `);
      });
      el.addEventListener("mouseleave", hideTooltip);
    });
  }

  function getFilteredScenarios(rt) {
    const q = state.search.trim().toLowerCase();
    let list = rt.scenarios.filter((s) => {
      if (state.category !== "All" && s.category !== state.category) return false;
      if (q && !s.name.toLowerCase().includes(q) && !s.id.toLowerCase().includes(q)) return false;
      return true;
    });

    if (state.sort === "apex-best") {
      list = [...list].sort((a, b) => getComparison(b, state.metric).adv - getComparison(a, state.metric).adv);
    } else if (state.sort === "mp-best") {
      list = [...list].sort((a, b) => getComparison(a, state.metric).adv - getComparison(b, state.metric).adv);
    } else if (state.sort === "size-best") {
      list = [...list].sort((a, b) => a.sizeRatio - b.sizeRatio);
    }
    return list;
  }

  function renderSummaryStrip(items) {
    if (!items.length) {
      $("scenario-summary-strip").innerHTML = "";
      return;
    }
    let sumApexM = 0, sumMpM = 0, sumApexB = 0, sumMpB = 0, sumApexW = 0, sumMpW = 0, sumApexD = 0, sumMpD = 0;
    for (const s of items) {
      const p = getMetricPair(s, state.metric);
      sumApexM += p.apex;
      sumMpM += p.mp;
      sumApexB += s.apexBytes;
      sumMpB += s.mpBytes;
      sumApexW += s.apexSerializeNs;
      sumMpW += s.mpSerializeNs;
      sumApexD += s.apexDeserializeNs;
      sumMpD += s.mpDeserializeNs;
    }
    const pLabel = getMetricPair(items[0], state.metric).label;
    $("scenario-summary-strip").innerHTML = `
      <span>表示件数: <strong>${items.length} 件</strong></span>
      <span>選択指標 (${escHtml(pLabel)} 合計): <strong>ApexPack ${escHtml(fmtMetric(state.metric, sumApexM))}</strong> / <strong>MemoryPack ${escHtml(fmtMetric(state.metric, sumMpM))}</strong></span>
      <span>合計出力サイズ: <strong>${escHtml(fmtBytes(sumApexB))}</strong> / ${escHtml(fmtBytes(sumMpB))}</span>
      <span>合計時間 (書込+読込): <strong>${escHtml(fmtNs(sumApexW + sumApexD))}</strong> / ${escHtml(fmtNs(sumMpW + sumMpD))}</span>
    `;
  }

  function renderScenarioChartSingle(rt, items) {
    const host = $("scenario-chart");
    if (!items.length) {
      host.innerHTML = `<div class="empty-state">条件に合う項目がありません。</div>`;
      return;
    }

    const width = 1040;
    const leftW = 320;
    const rightPad = 175;
    const plotW = width - leftW - rightPad;

    if (state.mode === "advantage") {
      $("scenario-legend").innerHTML = getComparison(items[0], state.metric).verdict
        ? verdictLegendHtml()
        : `
        <span class="legend-item"><i class="swatch swatch-apex"></i>正 (+%): ApexPack 優位</span>
        <span class="legend-item"><i class="swatch swatch-mp"></i>負 (-%): MemoryPack 優位</span>
      `;
      const rowH = 26;
      const topPad = 24;
      const height = topPad + items.length * rowH + 26;
      const midX = leftW + plotW / 2;
      const halfW = plotW / 2;
      const xOf = (pct) => midX + (Math.max(-100, Math.min(100, pct)) / 100) * halfW;

      let svg = `<svg viewBox="0 0 ${width} ${height}">`;
      [-100, -50, 0, 50, 100].forEach((t) => {
        const x = xOf(t);
        svg += `<line x1="${x}" y1="${topPad - 6}" x2="${x}" y2="${height - 20}" stroke="${t === 0 ? "#0f172a" : "#e2e8f0"}" stroke-width="${t === 0 ? 1.5 : 1}" />`;
        svg += `<text x="${x}" y="${height - 5}" text-anchor="middle" font-size="11" fill="#475569">${t > 0 ? "+" + t : t}%</text>`;
      });

      items.forEach((s, idx) => {
        const y = topPad + idx * rowH;
        const { pair: p, adv, verdict, color: fill } = getComparison(s, state.metric);
        if (idx % 2 === 1) svg += `<rect x="0" y="${y}" width="${width}" height="${rowH}" fill="#f8fafc" />`;
        svg += `<text x="${leftW - 10}" y="${y + 17}" text-anchor="end" font-size="12" fill="#0f172a">${escHtml(s.name)}</text>`;

        const xVal = xOf(adv);
        const bx = Math.min(midX, xVal);
        const bw = Math.max(1.5, Math.abs(xVal - midX));
        const pctStr = fmtPct(adv) + (verdict ? ` ${verdict.label}` : "");
        const valStr = `${fmtMetric(state.metric, p.apex)} / ${fmtMetric(state.metric, p.mp)}`;
        const labelText = `${pctStr} (${valStr})`;
        const estLabelW = labelText.length * 6.5;
        const placeRightOfZero = adv < 0 && (midX - bw - 6 - estLabelW) < (leftW + 4);
        const lx = adv >= 0 ? midX + bw + 6 : (placeRightOfZero ? midX + 6 : midX - bw - 6);
        const anchor = (adv >= 0 || placeRightOfZero) ? "start" : "end";

        svg += `<rect class="tip-bar" data-idx="${idx}" x="${bx}" y="${y + 5}" width="${bw}" height="15" rx="3" fill="${fill}" />`;
        svg += `<text x="${lx}" y="${y + 17}" text-anchor="${anchor}" font-size="10.5" font-weight="600" fill="${fill}">${escHtml(labelText)}</text>`;
      });
      svg += `</svg>`;
      host.innerHTML = svg;
    } else {
      $("scenario-legend").innerHTML = `
        <span class="legend-item"><i class="swatch swatch-apex"></i>ApexPack (上バー)</span>
        <span class="legend-item"><i class="swatch swatch-mp"></i>MemoryPack (下バー)</span>
      `;
      const rowH = 34;
      const topPad = 20;
      const height = topPad + items.length * rowH + 26;
      const maxRaw = Math.max(1, ...items.flatMap((s) => {
        const p = getMetricPair(s, state.metric);
        return [p.apex, p.mp];
      }));
      const xOf = (v) => {
        if (v <= 0) return leftW;
        if (state.logScale) {
          const logMax = Math.log10(maxRaw + 1);
          return leftW + (Math.log10(v + 1) / logMax) * plotW;
        }
        return leftW + (v / maxRaw) * plotW;
      };

      let svg = `<svg viewBox="0 0 ${width} ${height}">`;
      svg += `<line x1="${leftW}" y1="${topPad - 4}" x2="${leftW}" y2="${height - 20}" stroke="#94a3b8" stroke-width="1" />`;

      items.forEach((s, idx) => {
        const y = topPad + idx * rowH;
        const p = getMetricPair(s, state.metric);
        if (idx % 2 === 1) svg += `<rect x="0" y="${y}" width="${width}" height="${rowH}" fill="#f8fafc" />`;
        svg += `<text x="${leftW - 10}" y="${y + 21}" text-anchor="end" font-size="12" fill="#0f172a">${escHtml(s.name)}</text>`;

        const wa = Math.max(2, xOf(p.apex) - leftW);
        const wm = Math.max(2, xOf(p.mp) - leftW);

        svg += `<rect class="tip-bar" data-idx="${idx}" x="${leftW}" y="${y + 5}" width="${wa}" height="10" rx="2" fill="var(--apex)" />`;
        svg += `<text x="${leftW + wa + 6}" y="${y + 14}" font-size="10" fill="#0369a1">${escHtml(fmtMetric(state.metric, p.apex))}</text>`;

        svg += `<rect class="tip-bar" data-idx="${idx}" x="${leftW}" y="${y + 18}" width="${wm}" height="10" rx="2" fill="var(--mp)" />`;
        svg += `<text x="${leftW + wm + 6}" y="${y + 27}" font-size="10" fill="#c2410c">${escHtml(fmtMetric(state.metric, p.mp))}</text>`;
      });
      svg += `</svg>`;
      host.innerHTML = svg;
    }

    host.querySelectorAll(".tip-bar").forEach((el) => {
      const s = items[Number(el.dataset.idx)];
      el.addEventListener("mousemove", (ev) => showTooltip(ev, scenarioOverlayHtml(s)));
      el.addEventListener("mouseleave", hideTooltip);
    });
  }

  function renderScenarioChartCompare(items) {
    const host = $("scenario-chart");
    const runtimes = state.data.runtimes || [];
    const maps = runtimes.map((r) => new Map(r.scenarios.map((s) => [s.id, s])));
    const colors = ["#6366f1", "#0284c7", "#0d9488"];

    $("scenario-legend").innerHTML = runtimes.map((r, i) =>
      `<span class="legend-item"><i class="swatch" style="background:${colors[i % colors.length]}"></i>.NET ${escHtml(r.runtimeVersion.split(".")[0])}</span>`
    ).join("") + `
      <span class="legend-item"><i class="swatch" style="background:var(--parity)"></i>差なし</span>
      <span class="legend-item"><i class="swatch" style="background:var(--undecided)"></i>判定できず</span>
      <span class="legend-item"><i class="swatch swatch-mp"></i>MemoryPack 優位</span>`;

    if (!items.length) {
      host.innerHTML = `<div class="empty-state">条件に合う項目がありません。</div>`;
      return;
    }

    const width = 1040;
    const leftW = 320;
    const rightPad = 90;
    const plotW = width - leftW - rightPad;
    const rowH = 38;
    const topPad = 22;
    const height = topPad + items.length * rowH + 24;
    const midX = leftW + plotW / 2;
    const halfW = plotW / 2;
    const xOf = (pct) => midX + (Math.max(-100, Math.min(100, pct)) / 100) * halfW;

    let svg = `<svg viewBox="0 0 ${width} ${height}">`;
    [-100, -50, 0, 50, 100].forEach((t) => {
      const x = xOf(t);
      svg += `<line x1="${x}" y1="${topPad - 6}" x2="${x}" y2="${height - 20}" stroke="${t === 0 ? "#0f172a" : "#e2e8f0"}" stroke-width="${t === 0 ? 1.5 : 1}" />`;
      svg += `<text x="${x}" y="${height - 5}" text-anchor="middle" font-size="11" fill="#475569">${t > 0 ? "+" + t : t}%</text>`;
    });

    items.forEach((base, idx) => {
      const y = topPad + idx * rowH;
      if (idx % 2 === 1) svg += `<rect x="0" y="${y}" width="${width}" height="${rowH}" fill="#f8fafc" />`;
      svg += `<text x="${leftW - 10}" y="${y + 23}" text-anchor="end" font-size="12" fill="#0f172a">${escHtml(base.name)}</text>`;

      runtimes.forEach((r, ri) => {
        const s = maps[ri].get(base.id);
        if (!s) return;
        const { adv, verdict, color } = getComparison(s, state.metric);
        const xVal = xOf(adv);
        const bx = Math.min(midX, xVal);
        const bw = Math.max(1.5, Math.abs(xVal - midX));
        const dy = 5 + ri * 10;
        const ahead = verdict ? verdict === VERDICTS.Faster : adv > 0;
        const col = ahead ? colors[ri % colors.length] : color;
        svg += `<rect class="tip-cmp" data-ri="${ri}" data-id="${escHtml(s.id)}" x="${bx}" y="${y + dy}" width="${bw}" height="8" rx="2" fill="${col}" />`;
      });
    });
    svg += `</svg>`;
    host.innerHTML = svg;

    host.querySelectorAll(".tip-cmp").forEach((el) => {
      const ri = Number(el.dataset.ri);
      const r = runtimes[ri];
      const s = maps[ri].get(el.dataset.id);
      if (!s) return;
      el.addEventListener("mousemove", (ev) => showTooltip(ev, scenarioOverlayHtml(s, `.NET ${r.runtimeVersion.split(".")[0]}`)));
      el.addEventListener("mouseleave", hideTooltip);
    });
  }

  function renderScenarioSection() {
    const rt = getActiveRuntime();
    const items = getFilteredScenarios(rt);
    $("log-scale-wrap").hidden = state.mode !== "absolute" || state.runtimeKey === "compare";
    renderSummaryStrip(items);
    if (state.runtimeKey === "compare") {
      renderScenarioChartCompare(items);
    } else {
      renderScenarioChartSingle(rt, items);
    }
  }

  function renderNullableHeatmap() {
    const host = $("nullable-chart");
    if (!state.nullable) {
      host.innerHTML = `<div class="empty-state">測定データを読み込めませんでした。</div>`;
      return;
    }

    // 識別子は NullableArray_{1 件のバイト数}_{1,000 件中の null の件数}。
    const rt = state.nullable.runtimes[0];
    const env = state.nullable.environment;
    const byKey = new Map(rt.scenarios.map((s) => [s.id.replace("NullableArray_", ""), s]));
    const parts = rt.scenarios.map((s) => s.id.split("_").map(Number));
    const sizes = [...new Set(parts.map((x) => x[1]))].sort((a, b) => a - b);
    const nullCounts = [...new Set(parts.map((x) => x[2]))].sort((a, b) => a - b);
    $("nullable-condition").textContent =
      `1,000 件の配列を、.NET ${rt.runtimeVersion} の Windows で ${env.initialRuns}～${env.closeRuns} 回測った中央値です（${state.nullable.generatedUtc.slice(0, 10)}）。`;

    const mode = state.nullableMetric;
    if (mode === "bytesSaved") {
      $("nullable-legend").innerHTML = `
        <span class="legend-item"><i class="swatch" style="background:#bae6fd"></i>少し小さい（30% まで）</span>
        <span class="legend-item"><i class="swatch" style="background:#0284c7"></i>大幅に小さい（30% より上）</span>
        <span>数が大きいほど ApexPack の出力が小さい</span>
      `;
    } else {
      $("nullable-legend").innerHTML = `
        <span class="legend-item"><i class="swatch swatch-apex"></i>1.0× より上: ApexPack が速い</span>
        <span class="legend-item"><i class="swatch swatch-mp"></i>1.0× より下: MemoryPack が速い</span>
        <span>速度比 = MemoryPack 時間 ÷ ApexPack 時間</span>
      `;
    }

    const cellW = 104;
    const cellH = 40;
    const leftW = 110;
    const topPad = 30;
    const width = leftW + sizes.length * cellW + 20;
    const height = topPad + nullCounts.length * cellH + 14;

    let svg = `<svg viewBox="0 0 ${width} ${height}">`;
    sizes.forEach((sz, ci) => {
      svg += `<text x="${leftW + ci * cellW + cellW / 2}" y="18" text-anchor="middle" font-size="12" font-weight="700" fill="#0f172a">${sz} B</text>`;
    });

    nullCounts.forEach((np, ri) => {
      const y = topPad + ri * cellH;
      svg += `<text x="${leftW - 10}" y="${y + 24}" text-anchor="end" font-size="12" font-weight="600" fill="#0f172a">null ${np / 10}%</text>`;

      sizes.forEach((sz, ci) => {
        const x = leftW + ci * cellW;
        const r = byKey.get(`${sz}_${np}`);
        if (!r) return;

        let val, text, bg, fg;
        if (mode === "bytesSaved") {
          val = (1 - r.apexBytes / r.mpBytes) * 100;
          text = `${val.toFixed(0)}%`;
          const t = Math.max(0, Math.min(1, val / 90));
          const rCol = Math.round(224 - t * 222);
          const gCol = Math.round(242 - t * 110);
          const bCol = Math.round(254 - t * 55);
          bg = `rgb(${rCol},${gCol},${bCol})`;
          fg = t > 0.45 ? "#ffffff" : "#0f172a";
        } else {
          val = r[`${mode}Speedup`];
          text = `${val.toFixed(2)}×`;
          if (val >= 1.0) {
            const t = Math.min(1, Math.log2(val) / 2.8);
            bg = `rgba(2, 132, 199, ${0.2 + t * 0.75})`;
            fg = t > 0.45 ? "#ffffff" : "#0c4a6e";
          } else {
            const t = Math.min(1, (1 - val) / 0.85);
            bg = `rgba(234, 88, 12, ${0.15 + t * 0.65})`;
            fg = t > 0.55 ? "#ffffff" : "#7c2d12";
          }
        }

        svg += `<g class="nh-cell" data-sz="${sz}" data-np="${np}">
          <rect x="${x + 2}" y="${y + 2}" width="${cellW - 4}" height="${cellH - 4}" rx="6" fill="${bg}" />
          <text x="${x + cellW / 2}" y="${y + 24}" text-anchor="middle" font-size="12" font-weight="700" fill="${fg}">${text}</text>
        </g>`;
      });
    });
    svg += `</svg>`;
    host.innerHTML = svg;

    host.querySelectorAll(".nh-cell").forEach((el) => {
      const r = byKey.get(`${el.dataset.sz}_${el.dataset.np}`);
      if (!r) return;
      el.addEventListener("mousemove", (ev) => {
        showTooltip(ev, `
          <div class="tooltip-title">1 件 ${el.dataset.sz} バイト、null ${el.dataset.np / 10}%</div>
          <div class="tooltip-grid">
            <span class="tooltip-k">大きさ (Apex / MP):</span>
            <span class="tooltip-v">${r.apexBytes.toLocaleString("en-US")} B / ${r.mpBytes.toLocaleString("en-US")} B</span>
            <span class="tooltip-k">書き込み (Apex / MP):</span>
            <span class="tooltip-v">${escHtml(fmtNs(r.apexSerializeNs))} / ${escHtml(fmtNs(r.mpSerializeNs))}（${VERDICTS[r.serializeVerdict].label}）</span>
            <span class="tooltip-k">読み込み (Apex / MP):</span>
            <span class="tooltip-v">${escHtml(fmtNs(r.apexDeserializeNs))} / ${escHtml(fmtNs(r.mpDeserializeNs))}（${VERDICTS[r.deserializeVerdict].label}）</span>
          </div>
        `);
      });
      el.addEventListener("mouseleave", hideTooltip);
    });
  }

  function renderAll() {
    renderRuntimeTabs();
    const rt = getActiveRuntime();
    renderKpis(rt);
    renderCategorySummaryChart(rt);
    renderScenarioSection();
  }

  function switchTab(tabName) {
    document.querySelectorAll(".tab-btn").forEach((b) => {
      const active = b.dataset.tab === tabName;
      b.classList.toggle("active", active);
      b.setAttribute("aria-selected", active ? "true" : "false");
    });
    document.querySelectorAll(".tab-panel").forEach((p) => {
      p.hidden = p.id !== `panel-${tabName}`;
    });
    if (tabName === "demo" && !state.demoLoaded) {
      $("demo-frame").src = "demo/";
      state.demoLoaded = true;
    }
    if (location.hash !== `#${tabName}`) {
      history.replaceState(null, "", `#${tabName}`);
    }
  }

  function wireControls() {
    document.querySelectorAll(".tab-btn").forEach((b) => {
      b.addEventListener("click", () => switchTab(b.dataset.tab));
    });

    const navDemo = $("nav-demo-link");
    if (navDemo) {
      navDemo.addEventListener("click", (e) => {
        e.preventDefault();
        switchTab("demo");
      });
    }

    window.addEventListener("hashchange", () => {
      const h = location.hash.replace("#", "");
      if (h === "quickstart" || h === "demo" || h === "charts") {
        switchTab(h);
      }
    });

    $("metric-tabs").querySelectorAll(".seg-btn").forEach((b) => {
      b.addEventListener("click", () => {
        $("metric-tabs").querySelectorAll(".seg-btn").forEach((x) => x.classList.remove("active"));
        b.classList.add("active");
        state.metric = b.dataset.metric;
        renderScenarioSection();
      });
    });

    $("mode-tabs").querySelectorAll(".seg-btn").forEach((b) => {
      b.addEventListener("click", () => {
        $("mode-tabs").querySelectorAll(".seg-btn").forEach((x) => x.classList.remove("active"));
        b.classList.add("active");
        state.mode = b.dataset.mode;
        renderScenarioSection();
      });
    });

    $("nullable-metric-tabs").querySelectorAll(".seg-btn").forEach((b) => {
      b.addEventListener("click", () => {
        $("nullable-metric-tabs").querySelectorAll(".seg-btn").forEach((x) => x.classList.remove("active"));
        b.classList.add("active");
        state.nullableMetric = b.dataset.nm;
        renderNullableHeatmap();
      });
    });

    $("log-scale").addEventListener("change", (e) => {
      state.logScale = e.target.checked;
      renderScenarioSection();
    });

    $("search-input").addEventListener("input", (e) => {
      state.search = e.target.value;
      renderScenarioSection();
    });

    $("sort-select").addEventListener("change", (e) => {
      state.sort = e.target.value;
      renderScenarioSection();
    });
  }

  /** サンプルは examples/*.cs が正本。ここでは読み込んで見せるだけにして、コードを二重に持たない。 */
  function wireExamples() {
    const links = [...document.querySelectorAll("#example-list a")];
    const places = [...document.querySelectorAll("#example-places button")];
    const example = { link: null, source: "", place: "repository" };

    function render() {
      const file = example.link.getAttribute("href").split("/").pop();
      const inRepository = example.place === "repository";
      const [body, output] = example.source.replace(/\r\n/g, "\n").split("/* 出力\n");
      const code = inRepository ? body : body
        .replace(/#:project .*ApexPack\.Core\.csproj/, "#:property RestoreAdditionalProjectSources=.\n#:package ApexPack.Core@*")
        .replace(/#:project .*ApexPack\.Generator\.csproj/, "#:package ApexPack.Generator@*");
      links.forEach((a) => {
        a.classList.toggle("active", a === example.link);
        if (a === example.link) a.setAttribute("aria-current", "true"); else a.removeAttribute("aria-current");
      });
      places.forEach((b) => {
        b.classList.toggle("active", b.dataset.place === example.place);
        b.setAttribute("aria-pressed", String(b.dataset.place === example.place));
      });
      $("example-note").textContent = inRepository
        ? "リポジトリを手元に取り込み、そのフォルダーで次の 1 行を実行します。"
        : `配布ページの .nupkg を 2 つとも、下のコードを保存した ${file} と同じフォルダーに置きます。そのフォルダーで次の 1 行を実行します。`;
      $("example-command").textContent = inRepository ? `dotnet run --file docs/examples/${file}` : `dotnet run --file ${file}`;
      $("example-title").textContent = file;
      $("example-code").textContent = code.trim();
      $("example-output").textContent = output.replace(/\n\*\/\s*$/, "");
      $("example-view").hidden = false;
    }

    async function show(link) {
      const response = await fetch(link.href, { cache: "no-cache" });
      if (!response.ok) throw new Error(`HTTP ${response.status}`);
      example.source = await response.text();
      example.link = link;
      render();
    }

    links.forEach((a) => a.addEventListener("click", (e) => {
      if (e.ctrlKey || e.metaKey || e.shiftKey) return;
      e.preventDefault();
      // 読み込めないときは、ふつうのリンクとしてファイルを開く。
      show(a).catch(() => { location.href = a.href; });
    }));
    places.forEach((b) => b.addEventListener("click", () => { example.place = b.dataset.place; render(); }));
    $("example-copy").addEventListener("click", async (e) => {
      const button = e.currentTarget;
      try {
        await navigator.clipboard.writeText($("example-code").textContent);
        button.textContent = "コピーしました";
      } catch {
        button.textContent = "コピーできませんでした";
      }
      setTimeout(() => { button.textContent = "コードをコピー"; }, 2000);
    });
    show(links[0]).catch((error) => console.warn("サンプルを読み込めませんでした。", error));
  }

  async function init() {
    wireControls();
    wireExamples();
    renderCategoryChips();

    const hash = location.hash.replace("#", "");
    if (hash === "quickstart" || hash === "demo" || hash === "charts") {
      switchTab(hash);
    }

    try {
      const [benchRes, nullRes] = await Promise.all([
        fetch(DATA_URL, { cache: "no-cache" }),
        fetch(NULLABLE_URL, { cache: "no-cache" })
      ]);
      if (!benchRes.ok) throw new Error(`HTTP ${benchRes.status}`);
      state.data = await benchRes.json();
      if (nullRes.ok) {
        state.nullable = await nullRes.json();
      }
      const runtimes = state.data.runtimes || [];
      if (runtimes.length) {
        state.runtimeKey = runtimes[runtimes.length - 1].tfm;
      }
      renderBadges();
      renderAll();
      renderNullableHeatmap();
    } catch (err) {
      $("scenario-chart").innerHTML = `<div class="empty-state">測定データ (${escHtml(DATA_URL)}) を読み込めませんでした: ${escHtml(err.message)}</div>`;
    }
  }

  init();
})();
