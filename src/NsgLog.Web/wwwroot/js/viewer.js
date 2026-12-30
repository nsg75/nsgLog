// nsgLog – the view of one log: channels to choose, the chart (uPlot), zoom, runs, the statistics of the visible range, saving a range.
// The values come from /data/logs/{id}/series?ch=…, only for the channels shown, and are kept while the page is open.
(function () {
  'use strict';

  const meta = JSON.parse(document.getElementById('nsg-meta').textContent);
  const root = document.querySelector('[data-viewer]');
  if (!root || !window.uPlot) return;

  const $ = (sel) => root.querySelector(sel);
  const nf = (digits) => new Intl.NumberFormat('de-DE', { maximumFractionDigits: digits, minimumFractionDigits: 0 });
  const fmtS = nf(1);
  const COLORS = ['#2563eb', '#dc2626', '#16a34a', '#d97706', '#7c3aed', '#0891b2', '#db2777', '#65a30d', '#ea580c', '#4f46e5', '#0d9488', '#9333ea'];
  const STORE = 'nsglog.channels';
  const STATS = ['Min', 'Max', 'Ø', 'Anfang', 'Ende', 'Differenz']; // the columns of the statistics, as in the head of the table
  const touch = window.NsgChartTouch;

  const channels = meta.channels;
  const byIndex = new Map(channels.map((c) => [c.i, c]));
  const cache = new Map(); // channel index -> Float array (null = no value)
  let time = null;
  let selected = [];
  let plot = null;
  let range = null; // [min, max] of the x axis, null = everything
  let mark = null; // the time a finger touched last: the zoom buttons zoom around it

  // ---- which channels: the last choice (by name, so it carries over to the next log), else a guess, else the first ones -------------
  function initialSelection() {
    let names = [];
    try { names = JSON.parse(localStorage.getItem(STORE) || '[]'); } catch { names = []; }
    let pick = channels.filter((c) => names.includes(c.name)).map((c) => c.i);
    if (pick.length) return pick;
    const usable = channels.filter((c) => !c.constant);
    const find = (re) => usable.find((c) => re.test(c.name));
    pick = [find(/accel.*ped|pedal|\bped\b/i), find(/\brpm\b|drehzahl/i), find(/^boost(?!.*(target|dev|set))/i), find(/^(gps[ _]?)?speed\b|geschwindigkeit|\bvss\b/i)]
      .filter(Boolean).slice(0, 3).map((c) => c.i);
    // Never the position (latitude, longitude) by itself: it says little as a line and much about where someone was.
    const position = /^((gps[ _-]?)?(latitude|longitude)|lat|lon|lng)\b/i;
    return pick.length ? pick : usable.filter((c) => !position.test(c.name)).slice(0, 3).map((c) => c.i);
  }

  function remember() {
    try { localStorage.setItem(STORE, JSON.stringify(selected.map((i) => byIndex.get(i).name))); } catch { /* private mode */ }
  }

  const colorOf = (i) => COLORS[selected.indexOf(i) % COLORS.length];

  // ---- the list of channels ------------------------------------------------------------------------------------------------------------
  const list = $('[data-channel-list]');
  const search = $('[data-channel-search]');
  const showConstant = $('[data-show-constant]');

  function renderList() {
    const q = search.value.trim().toLowerCase();
    list.textContent = '';
    for (const c of channels) {
      const on = selected.includes(c.i);
      if (c.constant && !showConstant.checked && !on) continue;
      if (q && !c.name.toLowerCase().includes(q) && !(c.unit || '').toLowerCase().includes(q)) continue;
      const li = document.createElement('li');
      const label = document.createElement('label');
      label.className = 'mat-check nsg-channel';
      const box = document.createElement('input');
      box.type = 'checkbox';
      box.checked = on;
      box.addEventListener('change', () => toggle(c.i, box.checked));
      const swatch = document.createElement('span');
      swatch.className = 'nsg-swatch';
      if (on) swatch.style.background = colorOf(c.i);
      const text = document.createElement('span');
      text.className = 'mat-check__text';
      text.textContent = c.name;
      if (c.unit) {
        const unit = document.createElement('span');
        unit.className = 'mat-muted nsg-unit';
        unit.textContent = c.unit;
        text.append(' ', unit);
      }
      label.append(box, swatch, text);
      li.append(label);
      list.append(li);
    }
    $('[data-channel-count]').textContent = `${selected.length} von ${channels.length}`;
  }

  search.addEventListener('input', renderList);
  showConstant.addEventListener('change', renderList);
  $('[data-channel-none]').addEventListener('click', () => { selected = []; remember(); renderList(); draw(); });

  async function toggle(i, on) {
    selected = on ? [...selected, i] : selected.filter((x) => x !== i);
    remember();
    renderList();
    await draw();
  }

  // ---- data ----------------------------------------------------------------------------------------------------------------------------
  async function load(indexes) {
    const missing = indexes.filter((i) => !cache.has(i));
    if (!missing.length && time) return;
    const res = await fetch(`/data/logs/${encodeURIComponent(meta.publicId)}/series?ch=${missing.join(',')}`, { credentials: 'same-origin' });
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const data = await res.json();
    time = time || data.time;
    for (const [k, v] of Object.entries(data.values)) cache.set(Number(k), v);
  }

  // The rows for uPlot, with an empty row inside every gap of the recording (so no line is drawn across it).
  function aligned() {
    const gap = Math.max((meta.interval || 0.1) * 5, 0.5);
    const xs = [];
    const ys = selected.map(() => []);
    for (let r = 0; r < time.length; r++) {
      if (r > 0 && time[r] - time[r - 1] > gap) {
        xs.push(time[r - 1] + (meta.interval || 0.1));
        ys.forEach((y) => y.push(null));
      }
      xs.push(time[r]);
      selected.forEach((i, s) => ys[s].push(cache.get(i)[r]));
    }
    return [xs, ...ys];
  }

  // ---- the chart -----------------------------------------------------------------------------------------------------------------------
  const plotEl = $('[data-plot]');
  const emptyEl = $('[data-plot-empty]');

  function css(name, fallback) {
    return getComputedStyle(document.documentElement).getPropertyValue(name).trim() || fallback;
  }

  function valueText(c, v) {
    if (v == null) return '–';
    if (c.text) return (c.labels && c.labels[v]) || String(v);
    const abs = Math.abs(v);
    return nf(abs >= 1000 ? 0 : abs >= 100 ? 1 : abs >= 1 ? 2 : 3).format(v);
  }

  function options(width) {
    const text = css('--mat-text-muted', '#6b7280');
    const grid = css('--mat-border', '#e5e7eb');
    const scales = { x: { time: false } };
    const axes = [{ stroke: text, grid: { stroke: grid, width: 1 }, ticks: { stroke: grid }, values: (u, vals) => vals.map((v) => fmtS.format(v) + ' s') }];
    const series = [{ label: 'Zeit', value: (u, v) => (v == null ? '–' : fmtS.format(v) + ' s') }];
    const seen = new Map(); // scale key -> axis index
    selected.forEach((i) => {
      const c = byIndex.get(i);
      const key = c.text ? `t${i}` : `u:${c.unit || c.name}`;
      if (!seen.has(key)) {
        scales[key] = c.text ? { range: (u, min, max) => [-0.5, Math.max(max, 1) + 0.5] } : {};
        const narrow = width < 560;
        const shown = seen.size < (narrow ? 2 : 4);
        const same = selected.filter((j) => { const d = byIndex.get(j); return (d.text ? `t${j}` : `u:${d.unit || d.name}`) === key; });
        axes.push({
          scale: key,
          show: shown,
          side: seen.size % 2 === 0 ? 3 : 1,
          stroke: same.length === 1 ? colorOf(i) : text,
          label: c.text ? c.name : (c.unit || c.name),
          labelSize: narrow ? 14 : 18,
          size: narrow ? 42 : 56,
          grid: { show: false },
          ticks: { stroke: grid },
          values: c.text ? (u, vals) => vals.map((v) => (Number.isInteger(v) && c.labels && c.labels[v]) || '') : undefined,
        });
        seen.set(key, axes.length - 1);
      }
      series.push({
        label: c.unit ? `${c.name} (${c.unit})` : c.name,
        scale: key,
        stroke: colorOf(i),
        width: 1.5,
        spanGaps: false,
        points: { show: false },
        paths: c.text ? uPlot.paths.stepped({ align: 1 }) : undefined,
        value: (u, v) => valueText(c, v),
      });
    });

    return {
      width,
      height: Math.max(260, Math.min(520, Math.round(window.innerHeight * 0.5))),
      scales,
      axes,
      series,
      legend: { live: true },
      cursor: { drag: { x: true, y: false, setScale: true }, sync: { key: 'nsglog' } },
      hooks: { setScale: [(u, key) => { if (key === 'x') onRange(u); }] },
    };
  }

  async function draw() {
    if (!selected.length) {
      if (plot) { plot.destroy(); plot = null; }
      emptyEl.hidden = false;
      renderStats();
      return;
    }
    emptyEl.hidden = true;
    try {
      await load(selected);
    } catch (e) {
      emptyEl.hidden = false;
      emptyEl.textContent = 'Die Werte konnten nicht geladen werden.';
      return;
    }
    const keep = range;
    if (plot) plot.destroy();
    plot = new uPlot(options(plotEl.clientWidth || 600), aligned(), plotEl);
    touch.attach(plot, { bounds: full, minSpan: () => (meta.interval || 0.1) * 4, onMark: (x) => { mark = x; } });
    if (keep) plot.setScale('x', { min: keep[0], max: keep[1] });
    else onRange(plot);
  }

  // ---- zoom and range ------------------------------------------------------------------------------------------------------------------
  function full() { return [0, meta.duration || (time ? time[time.length - 1] : 1)]; }

  function setRange(min, max) {
    const [a, b] = full();
    min = Math.max(a, min); max = Math.min(b, max);
    if (!plot || !(max > min)) return;
    plot.setScale('x', { min, max });
  }

  function onRange(u) {
    const [a, b] = full();
    const min = u.scales.x.min ?? a, max = u.scales.x.max ?? b;
    const zoomed = min > a + 1e-6 || max < b - 1e-6;
    range = zoomed ? [min, max] : null;
    $('[data-range]').textContent = zoomed ? `Bereich ${fmtS.format(min)}–${fmtS.format(max)} s (${fmtS.format(max - min)} s)` : `Ganzes Log (${fmtS.format(b - a)} s)`;
    const cut = $('[data-cut]');
    if (cut) {
      cut.disabled = !zoomed;
      $('[data-cut-start]').value = String(min);
      $('[data-cut-end]').value = String(max);
    }
    renderStats();
  }

  root.querySelectorAll('[data-zoom]').forEach((b) => b.addEventListener('click', () => {
    if (!plot) return;
    if (b.dataset.zoom === 'reset') { range = null; mark = null; const [min, max] = full(); plot.setScale('x', { min, max }); return; }
    setRange(...touch.step(plot, b.dataset.zoom, full(), mark));
    const u = plot;
    requestAnimationFrame(() => { if (u === plot) touch.show(u, mark); });
  }));

  // ---- runs ----------------------------------------------------------------------------------------------------------------------------
  const runsEl = $('[data-runs]');
  $('[data-run-detect]').addEventListener('click', () => {
    runsEl.textContent = '';
    if (!meta.runs.length) {
      runsEl.textContent = 'Kein Lauf erkannt (kein Pedal-Kanal, oder nie Vollgas).';
      return;
    }
    const longest = meta.runs.reduce((a, b) => (b.end - b.start > a.end - a.start ? b : a));
    meta.runs.forEach((r, n) => {
      const chip = document.createElement('button');
      chip.type = 'button';
      chip.className = 'mat-btn mat-btn--ghost mat-btn--sm nsg-run';
      chip.textContent = `Lauf ${n + 1}: ${fmtS.format(r.start)}–${fmtS.format(r.end)} s`;
      chip.addEventListener('click', () => setRange(r.start - 0.5, r.end + 0.5));
      runsEl.append(chip);
    });
    setRange(longest.start - 0.5, longest.end + 0.5);
  });

  // ---- statistics of the visible range -------------------------------------------------------------------------------------------------
  function renderStats() {
    const body = $('[data-stats]');
    body.textContent = '';
    if (!time || !selected.length) return;
    const [a, b] = range || full();
    let lo = 0; while (lo < time.length && time[lo] < a) lo++;
    let hi = time.length - 1; while (hi > lo && time[hi] > b) hi--;
    for (const i of selected) {
      const c = byIndex.get(i);
      const v = cache.get(i);
      if (!v) continue;
      let min = Infinity, max = -Infinity, sum = 0, n = 0, first = null, last = null;
      for (let r = lo; r <= hi; r++) {
        const x = v[r];
        if (x == null) continue;
        if (first == null) first = x;
        last = x; n++; sum += x;
        if (x < min) min = x;
        if (x > max) max = x;
      }
      const tr = document.createElement('tr');
      // A text channel (or one without values here) has no minimum or mean: only what it shows at the start and at the end.
      const cells = c.text || !n
        ? ['–', '–', '–', valueText(c, first), valueText(c, last), '–']
        : [valueText(c, min), valueText(c, max), valueText(c, sum / n), valueText(c, first), valueText(c, last), valueText(c, last - first)];
      const name = document.createElement('td');
      name.className = 'mat-table__primary';
      const sw = document.createElement('span');
      sw.className = 'nsg-swatch';
      sw.style.background = colorOf(i);
      name.append(sw, ' ', c.unit ? `${c.name} (${c.unit})` : c.name);
      tr.append(name);
      // On a phone a row is a card without the head of the table: every value says itself what it is.
      cells.forEach((t, k) => {
        const td = document.createElement('td');
        td.className = 'mat-num mat-table__keep-label';
        td.dataset.label = STATS[k];
        td.textContent = t;
        tr.append(td);
      });
      body.append(tr);
    }
  }

  // ---- size and theme ------------------------------------------------------------------------------------------------------------------
  new ResizeObserver(() => { if (plot) plot.setSize({ width: plotEl.clientWidth, height: plot.height }); }).observe(plotEl);
  new MutationObserver(() => draw()).observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] });
  window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => draw());

  if (touch.coarse) $('[data-hint]').textContent = touch.HINT;
  selected = initialSelection();
  renderList();
  draw();
})();
