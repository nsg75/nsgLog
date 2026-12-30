// nsgLog – a comparison: several logs in one chart. Each log is drawn from its start point (seconds of the log) and shifted by its offset,
// x = time − start + offset; or over a channel (e.g. the RPM) from the start until the first shift. One colour per log, one line style per channel.
(function () {
  'use strict';

  const meta = JSON.parse(document.getElementById('nsg-meta').textContent);
  const root = document.querySelector('[data-compare]');
  if (!root || !window.uPlot) return;

  const $ = (sel) => document.querySelector(sel);
  const nf = (digits) => new Intl.NumberFormat('de-DE', { maximumFractionDigits: digits, minimumFractionDigits: 0 });
  const fmtS = nf(2);
  const COLORS = ['#2563eb', '#dc2626', '#16a34a', '#d97706', '#7c3aed', '#0891b2', '#db2777', '#65a30d'];
  const DASHES = [[], [7, 4], [2, 3], [10, 3, 2, 3]];
  const STORE = 'nsglog.compare.channels';
  const MAX_LOGS = 8;
  const touch = window.NsgChartTouch;

  // ---- state ---------------------------------------------------------------------------------------------------------------------------
  const items = meta.items.map(prepare);
  let names = meta.channels.length ? meta.channels.slice() : initialChannels();
  let xAxis = meta.xAxis || '';
  let active = Math.max(0, items.length - 1);
  let moving = false;
  let dirty = false;
  let edits = 0; // counts the changes, so a save knows whether something changed while it ran
  let plot = null;
  let range = null;
  let mark = null; // the x a finger touched last: the zoom buttons zoom around it
  let built = null; // the data of the chart and, per log, its own x and values (for the values at the cursor)

  function prepare(it) {
    return { ...it, byName: new Map(it.channels.map((c) => [c.name, c])), cache: new Map(), time: null };
  }

  function initialChannels() {
    let stored = [];
    try { stored = JSON.parse(localStorage.getItem(STORE) || localStorage.getItem('nsglog.channels') || '[]'); } catch { stored = []; }
    const all = union();
    const pick = all.filter((c) => stored.includes(c.name)).map((c) => c.name).slice(0, 3);
    if (pick.length) return pick;
    const usable = all.filter((c) => !c.constant);
    const find = (re) => usable.find((c) => re.test(c.name));
    const guess = [find(/^boost(?!.*(target|dev|set|mani))/i), find(/\brpm\b|drehzahl/i)].filter(Boolean).map((c) => c.name);
    return guess.length ? guess : usable.slice(0, 2).map((c) => c.name);
  }

  // All channels of all logs, by name: unit and kind of the first log that has it, in how many logs it is.
  function union() {
    const map = new Map();
    for (const it of items) {
      for (const c of it.channels) {
        const u = map.get(c.name);
        if (u) { u.count++; u.constant = u.constant && c.constant; }
        else map.set(c.name, { name: c.name, unit: c.unit, text: c.text, constant: c.constant, labels: c.labels, count: 1 });
      }
    }
    return [...map.values()];
  }

  const colorOf = (n) => COLORS[n % COLORS.length];
  const unitOf = (name) => union().find((c) => c.name === name)?.unit || '';

  function markDirty() {
    if (!meta.owner) return;
    dirty = true;
    edits++;
    const button = $('[data-save]');
    if (button) button.disabled = false;
    const label = $('[data-save-state]');
    if (label) label.textContent = 'Nicht gespeichert';
  }

  // ---- data ----------------------------------------------------------------------------------------------------------------------------
  function url(it, indexes) {
    const ch = indexes.join(',');
    return meta.owner
      ? `/data/logs/${encodeURIComponent(it.publicId)}/series?ch=${ch}`
      : `/data/compare/${encodeURIComponent(meta.publicId)}/series/${encodeURIComponent(it.publicId)}?ch=${ch}`;
  }

  async function load(it, wanted) {
    const indexes = wanted.map((n) => it.byName.get(n)?.i).filter((i) => i != null && !it.cache.has(i));
    if (!indexes.length && it.time) return;
    const res = await fetch(url(it, indexes), { credentials: 'same-origin' });
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    const data = await res.json();
    it.time = it.time || data.time;
    for (const [k, v] of Object.entries(data.values)) it.cache.set(Number(k), v);
  }

  const values = (it, name) => { const c = it.byName.get(name); return c ? it.cache.get(c.i) : null; };
  // The chosen channels this log has: a log without one draws no line and has no entry in the legend for it.
  const colsOf = (it) => names.filter((n) => it.byName.has(n));
  // The gear channel of a log (by its name), to end a line over the RPM at the first shift.
  const gearOf = (it) => it.channels.find((c) => /\bgear\b|\bgang\b/i.test(c.name) && !c.text)?.name ?? null;

  function firstIndex(t, start) {
    let lo = 0, hi = t.length;
    while (lo < hi) { const m = (lo + hi) >> 1; if (t[m] < start) lo = m + 1; else hi = m; }
    return lo;
  }

  // One table per log for uPlot.join: [x, values of each channel]. Over the time: with an empty row in every gap of the recording.
  // Over a channel: from the start while it rises (the first drop of more than 5 % is a shift and ends the line).
  function tableOf(it) {
    const t = it.time;
    const cols = colsOf(it);
    const ys = cols.map(() => []);
    const xs = [];
    const from = firstIndex(t, it.start);
    if (!xAxis) {
      const step = it.interval || 0.1;
      const gap = Math.max(step * 5, 0.5);
      for (let r = from; r < t.length; r++) {
        if (r > from && t[r] - t[r - 1] > gap) { xs.push(t[r - 1] - it.start + it.offset + step); ys.forEach((y) => y.push(null)); }
        xs.push(t[r] - it.start + it.offset);
        cols.forEach((n, k) => { const v = values(it, n); ys[k].push(v ? v[r] : null); });
      }
    } else {
      const xv = values(it, xAxis);
      const gear = gearOf(it) ? values(it, gearOf(it)) : null;
      if (xv) {
        let max = -Infinity, last = -Infinity, firstGear = null;
        for (let r = from; r < t.length; r++) {
          const x = xv[r];
          if (x == null) continue;
          // The line ends at the first shift: where the gear changes, or (without a gear channel) where the value falls by more than 15 %.
          if (gear && gear[r] != null) {
            firstGear ??= gear[r];
            if (gear[r] !== firstGear) break;
          } else if (max > 0 && x < max * 0.85) break;
          if (x > max) max = x;
          // A short dip (wheel spin) is left out: the x axis only rises.
          if (x <= last) continue;
          last = x;
          xs.push(x);
          cols.forEach((n, k) => { const v = values(it, n); ys[k].push(v ? v[r] : null); });
        }
      }
    }
    return [xs, ...ys];
  }

  // ---- the chart -----------------------------------------------------------------------------------------------------------------------
  const plotEl = $('[data-plot]');
  const emptyEl = $('[data-plot-empty]');
  const css = (name, fallback) => getComputedStyle(document.documentElement).getPropertyValue(name).trim() || fallback;

  function valueText(name, v) {
    if (v == null) return '–';
    const c = union().find((u) => u.name === name);
    if (c?.text) return (c.labels && c.labels[v]) || String(v);
    const abs = Math.abs(v);
    return nf(abs >= 1000 ? 0 : abs >= 100 ? 1 : abs >= 1 ? 2 : 3).format(v);
  }

  const xText = (v) => (v == null ? '–' : xAxis ? `${valueText(xAxis, v)} ${unitOf(xAxis)}`.trim() : `${fmtS.format(v)} s`);

  function options(width) {
    const text = css('--mat-text-muted', '#6b7280');
    const grid = css('--mat-border', '#e5e7eb');
    const narrow = width < 560;
    const scales = { x: { time: false } };
    const axes = [{
      stroke: text, grid: { stroke: grid, width: 1 }, ticks: { stroke: grid },
      label: xAxis ? `${xAxis}${unitOf(xAxis) ? ` (${unitOf(xAxis)})` : ''}` : 'Zeit ab Start (s)', labelSize: narrow ? 14 : 20,
      values: (u, vals) => vals.map((v) => (xAxis ? valueText(xAxis, v) : fmtS.format(v))),
    }];
    const series = [{ label: xAxis || 'Zeit', value: (u, v) => xText(v) }];
    const seen = new Set();
    names.forEach((name) => {
      const unit = unitOf(name);
      const key = `u:${unit || name}`;
      if (!seen.has(key)) {
        scales[key] = {};
        axes.push({
          scale: key, show: seen.size < (narrow ? 2 : 4), side: seen.size % 2 === 0 ? 3 : 1, stroke: text,
          label: unit || name, labelSize: narrow ? 14 : 18, size: narrow ? 42 : 56, grid: { show: false }, ticks: { stroke: grid },
        });
        seen.add(key);
      }
    });
    items.forEach((it, n) => colsOf(it).forEach((name) => series.push({
      label: names.length > 1 ? `${it.title} · ${name}` : it.title,
      scale: `u:${unitOf(name) || name}`,
      stroke: colorOf(n),
      dash: DASHES[names.indexOf(name) % DASHES.length],
      width: n === active && moving ? 2.5 : 1.5,
      spanGaps: false,
      points: { show: false },
      value: (u, v) => valueText(name, v),
    })));
    return {
      width, height: Math.max(280, Math.min(560, Math.round(window.innerHeight * 0.55))),
      scales, axes, series,
      legend: { live: false },
      cursor: { drag: { x: !moving, y: false, setScale: !moving } },
      hooks: {
        setScale: [(u, key) => { if (key === 'x') onRange(u); }],
        setCursor: [(u) => renderValues(u.cursor.idx == null ? null : u.data[0][u.cursor.idx])],
      },
    };
  }

  // All logs on one x axis (uPlot.join: a row for every x of any log; a log without a value there has none, a gap of its own stays a gap).
  function build() {
    const tables = items.map(tableOf);
    const data = tables.some((t) => t[0].length)
      ? uPlot.join(tables)
      : [[0], ...items.flatMap((it) => colsOf(it).map(() => [null]))];
    return { data, tables };
  }

  // Draws everything from the state: the list of logs and of channels at once (so a click shows at once), then the chart once the
  // values are there.
  async function draw(keepRange = true) {
    renderLogs();
    renderList();
    const merge = $('[data-merge]');
    if (merge) merge.hidden = items.length < 2;
    for (const el of document.querySelectorAll('[data-auto-align], [data-auto-hint]')) el.hidden = items.length < 2;
    if (!names.length || !items.length) {
      if (plot) { plot.destroy(); plot = null; }
      emptyEl.hidden = false;
      emptyEl.textContent = items.length ? 'Wähle mindestens einen Kanal.' : 'Füge mindestens ein Log hinzu.';
      renderValues(null);
      return;
    }
    emptyEl.hidden = true;
    try {
      await Promise.all(items.map((it) => load(it, [...names, ...(xAxis ? [xAxis, gearOf(it)].filter(Boolean) : [])])));
    } catch {
      emptyEl.hidden = false;
      emptyEl.textContent = 'Die Werte konnten nicht geladen werden.';
      return;
    }
    built = build();
    const keep = keepRange ? range : null;
    if (plot) plot.destroy();
    plot = new uPlot(options(plotEl.clientWidth || 600), built.data, plotEl);
    if (keep) plot.setScale('x', { min: keep[0], max: keep[1] });
    else onRange(plot);
    if (moving) attachMove(plot);
    else touch.attach(plot, { bounds: wholeAxis, minSpan: narrowest, onMark: (x) => { mark = x; } });
    renderValues(null);
  }

  // Only the values change (start, offset): the same chart, new data, the same zoom. While a log is dragged the axis stays where it was,
  // so the pointer and the line move together.
  let frozen = null;
  function redraw() {
    if (!plot) return draw();
    built = build();
    plot.setData(built.data, false);
    const keep = range || frozen;
    if (keep) plot.setScale('x', { min: keep[0], max: keep[1] });
    else plot.setScale('x', { min: built.data[0][0], max: built.data[0][built.data[0].length - 1] });
  }

  function onRange(u) {
    const xs = u.data[0];
    const a = xs[0], b = xs[xs.length - 1];
    const min = u.scales.x.min ?? a, max = u.scales.x.max ?? b;
    const zoomed = min > a + 1e-9 || max < b - 1e-9;
    range = zoomed ? [min, max] : null;
    $('[data-range]').textContent = zoomed ? `${xText(min)} – ${xText(max)}` : '';
  }

  const wholeAxis = () => { const xs = plot.data[0]; return [xs[0], xs[xs.length - 1]]; };
  // The narrowest range two fingers zoom to: a few values of the fastest log, or a piece of the channel the logs are drawn over.
  function narrowest() {
    const [a, z] = wholeAxis();
    return xAxis ? (z - a) / 100 : Math.min(...items.map((it) => it.interval || 0.1)) * 4;
  }

  root.querySelectorAll('[data-zoom]').forEach((b) => b.addEventListener('click', () => {
    if (!plot) return;
    const [a, z] = wholeAxis();
    if (b.dataset.zoom === 'reset') { range = null; mark = null; plot.setScale('x', { min: a, max: z }); return; }
    const [min, max] = touch.step(plot, b.dataset.zoom, [a, z], mark);
    if (max > min) plot.setScale('x', { min, max });
    const u = plot;
    requestAnimationFrame(() => { if (u === plot) touch.show(u, mark); });
  }));

  // ---- shifting a log with the mouse or a finger ---------------------------------------------------------------------------------------
  const moveBtn = $('[data-move]');
  const HINT = touch.coarse ? touch.HINT : 'Ziehen markiert einen Bereich zum Hineinzoomen, Doppelklick zeigt wieder alles.';
  $('[data-hint]').textContent = HINT;
  function setMoving(on) {
    moving = on && !xAxis;
    moveBtn.setAttribute('aria-pressed', String(moving));
    moveBtn.classList.toggle('mat-btn--primary', moving);
    moveBtn.classList.toggle('mat-btn--ghost', !moving);
    $('[data-hint]').textContent = moving
      ? `Ziehen in der Grafik verschiebt „${items[active]?.title ?? ''}“ (unter „Logs“ auswählen, welches Log).`
      : HINT;
    draw();
  }
  moveBtn.addEventListener('click', () => setMoving(!moving));

  function attachMove(u) {
    const over = u.over;
    over.style.cursor = 'ew-resize';
    over.style.touchAction = 'none';
    let startPx = null, startOffset = 0, frame = 0;
    over.addEventListener('pointerdown', (e) => {
      const it = items[active];
      if (!it) return;
      startPx = e.clientX; startOffset = it.offset;
      frozen = [u.scales.x.min, u.scales.x.max];
      over.setPointerCapture(e.pointerId);
      e.preventDefault();
    });
    over.addEventListener('pointermove', (e) => {
      if (startPx == null) return;
      const rect = over.getBoundingClientRect();
      const delta = u.posToVal(e.clientX - rect.left, 'x') - u.posToVal(startPx - rect.left, 'x');
      items[active].offset = Math.round((startOffset + delta) * 1000) / 1000;
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(() => { redraw(); renderLogs(); markDirty(); });
    });
    const end = () => { if (startPx == null) return; startPx = null; frozen = null; redraw(); };
    over.addEventListener('pointerup', end);
    over.addEventListener('pointercancel', end);
  }

  // ---- the values at the cursor --------------------------------------------------------------------------------------------------------
  function nearest(xs, x) {
    if (!xs.length) return -1;
    let lo = 0, hi = xs.length - 1;
    while (lo < hi) { const m = (lo + hi) >> 1; if (xs[m] < x) lo = m + 1; else hi = m; }
    if (lo > 0 && Math.abs(xs[lo - 1] - x) < Math.abs(xs[lo] - x)) lo--;
    return lo;
  }

  const swatchOf = (n, cls = '') => {
    const sw = document.createElement('span');
    sw.className = `nsg-swatch ${cls}`.trim();
    sw.style.background = colorOf(n);
    return sw;
  };

  function renderValues(x) {
    const head = $('[data-values-head]');
    const body = $('[data-values]');
    $('[data-cursor-x]').textContent = x == null ? (touch.coarse ? 'Tippe in die Grafik' : 'Zeige mit der Maus in die Grafik') : `bei ${xText(x)}`;
    head.textContent = '';
    body.textContent = '';
    const tr = document.createElement('tr');
    const th0 = document.createElement('th');
    th0.scope = 'col';
    th0.textContent = 'Kanal';
    tr.append(th0);
    items.forEach((it, n) => {
      const th = document.createElement('th');
      th.scope = 'col';
      th.className = 'mat-num';
      th.append(swatchOf(n), it.title);
      tr.append(th);
    });
    head.append(tr);
    if (!built) return;
    names.forEach((name, k) => {
      const row = document.createElement('tr');
      const td0 = document.createElement('td');
      td0.textContent = unitOf(name) ? `${name} (${unitOf(name)})` : name;
      row.append(td0);
      let ref = null;
      items.forEach((it, n) => {
        const table = built.tables[n];
        let v = null;
        if (x != null && table[0].length) {
          const i = nearest(table[0], x);
          // Only a row close to the cursor counts (not the end of a log that stopped earlier).
          const tol = xAxis ? Math.max(50, Math.abs(x) * 0.02) : Math.max((it.interval || 0.1) * 2, 0.2);
          const col = colsOf(it).indexOf(name);
          if (col >= 0 && i >= 0 && Math.abs(table[0][i] - x) <= tol) v = table[col + 1]?.[i]; // not there yet while a new channel loads
        }
        if (n === 0) ref = v;
        // On a phone a row is a card without the head of the table: every value names its log, with its colour.
        const td = document.createElement('td');
        td.className = 'mat-num';
        td.dataset.label = it.title;
        const value = document.createElement('span');
        value.textContent = valueText(name, v);
        td.append(swatchOf(n, 'nsg-values__swatch'), value);
        if (n > 0 && v != null && ref != null && !union().find((u) => u.name === name)?.text) {
          const d = document.createElement('span');
          d.className = 'mat-muted nsg-delta';
          d.textContent = `${v - ref >= 0 ? '+' : ''}${valueText(name, v - ref)}`;
          value.append(d);
        }
        row.append(td);
      });
      body.append(row);
    });
  }

  // ---- the list of logs ----------------------------------------------------------------------------------------------------------------
  const logsEl = $('[data-logs]');

  function numberInput(value, step, label, onChange) {
    const input = document.createElement('input');
    input.type = 'number';
    input.step = String(step);
    input.className = 'mat-input mat-input--sm nsg-cmp-num';
    input.value = String(Math.round(value * 1000) / 1000);
    input.setAttribute('aria-label', label);
    input.addEventListener('change', () => { const v = parseFloat(input.value.replace(',', '.')); if (Number.isFinite(v)) onChange(v); });
    return input;
  }

  function button(icon, label, onClick, cls = 'mat-btn--ghost') {
    const b = document.createElement('button');
    b.type = 'button';
    b.className = `mat-btn ${cls} mat-btn--icon mat-btn--sm`;
    b.setAttribute('aria-label', label);
    b.dataset.tip = label;
    b.innerHTML = `<svg class="mat-icon" aria-hidden="true"><use href="#mat-i-${icon}"></use></svg>`;
    b.addEventListener('click', onClick);
    return b;
  }

  function renderLogs() {
    logsEl.textContent = '';
    items.forEach((it, n) => {
      const li = document.createElement('li');
      li.className = 'nsg-cmp-log' + (n === active ? ' is-active' : '');
      const top = document.createElement('div');
      top.className = 'nsg-cmp-log__top';
      const pick = document.createElement('input');
      pick.type = 'radio';
      pick.name = 'nsg-active';
      pick.checked = n === active;
      pick.setAttribute('aria-label', `„${it.title}“ verschieben`);
      pick.addEventListener('change', () => { active = n; renderLogs(); if (moving) setMoving(true); });
      const sw = document.createElement('span');
      sw.className = 'nsg-swatch nsg-swatch--lg';
      sw.style.background = colorOf(n);
      const a = document.createElement('a');
      a.href = meta.owner ? `/l/${it.publicId}` : '#';
      a.textContent = it.title;
      a.className = 'nsg-cmp-log__title';
      if (!meta.owner) a.removeAttribute('href');
      top.append(pick, sw, a);
      if (meta.owner) top.append(button('x', `„${it.title}“ aus dem Vergleich nehmen`, () => removeItem(it)));
      const row = document.createElement('div');
      row.className = 'nsg-cmp-log__row';
      const start = document.createElement('label');
      start.className = 'nsg-cmp-field';
      start.append(Object.assign(document.createElement('span'), { className: 'mat-muted', textContent: 'Start' }),
        numberInput(it.start, 0.1, 'Start in Sekunden des Logs', (v) => { it.start = Math.max(0, v); markDirty(); redraw(); renderLogs(); }));
      const offset = document.createElement('label');
      offset.className = 'nsg-cmp-field';
      offset.append(Object.assign(document.createElement('span'), { className: 'mat-muted', textContent: 'Versatz' }),
        numberInput(it.offset, 0.05, 'Versatz in Sekunden', (v) => { it.offset = v; markDirty(); redraw(); renderLogs(); }));
      const nudge = (d) => () => { it.offset = Math.round((it.offset + d) * 1000) / 1000; markDirty(); redraw(); renderLogs(); };
      row.append(start, offset, button('chevron-left', '0,1 s früher', nudge(-0.1)), button('chevron-right', '0,1 s später', nudge(0.1)));
      li.append(top, row);
      logsEl.append(li);
    });
  }

  // ---- adding a log (owner) ------------------------------------------------------------------------------------------------------------
  const addSelect = $('[data-add-select]');
  function fillAdd() {
    if (!addSelect) return;
    const used = new Set(items.map((i) => i.publicId));
    addSelect.length = 1;
    for (const c of meta.candidates) {
      if (used.has(c.publicId)) continue;
      addSelect.append(new Option(c.title, c.publicId));
    }
    $('[data-add]').disabled = items.length >= MAX_LOGS;
  }
  const addButton = $('[data-add]');
  addButton?.addEventListener('click', async () => {
    const id = addSelect.value;
    if (!id || items.length >= MAX_LOGS || items.some((it) => it.publicId === id)) return;
    addButton.disabled = true; // a second click while the log loads adds nothing twice
    try {
      const res = await fetch(`/v/${encodeURIComponent(meta.publicId)}?handler=Log&log=${encodeURIComponent(id)}`, { credentials: 'same-origin' });
      if (!res.ok) return;
      items.push(prepare(await res.json()));
      active = items.length - 1;
      markDirty();
    } finally {
      fillAdd(); fillChannels(); draw(false);
    }
  });

  // The log is removed by what it is, not by its place in the list: a click on a list that is drawn anew never hits another log.
  function removeItem(it) {
    const n = items.indexOf(it);
    if (n < 0) return;
    items.splice(n, 1);
    if (n < active || active >= items.length) active = Math.max(0, active - 1);
    markDirty();
    fillAdd(); fillChannels(); draw();
  }

  // ---- reset: every log from its beginning, no offset, the whole range --------------------------------------------------------------
  $('[data-reset]').addEventListener('click', () => {
    for (const it of items) { it.start = 0; it.offset = 0; }
    range = null;
    frozen = null;
    $('[data-align-result]').textContent = 'Setzt den Start jedes Logs auf den ersten Moment, in dem die Bedingung eintritt, und den Versatz auf 0.';
    markDirty();
    if (moving) setMoving(false); else draw(false);
  });

  // ---- channels ------------------------------------------------------------------------------------------------------------------------
  const list = $('[data-channel-list]');
  const search = $('[data-channel-search]');

  function renderList() {
    const q = search.value.trim().toLowerCase();
    list.textContent = '';
    for (const c of union()) {
      const on = names.includes(c.name);
      if (c.constant && !on) continue;
      if (q && !c.name.toLowerCase().includes(q)) continue;
      const li = document.createElement('li');
      const label = document.createElement('label');
      label.className = 'mat-check nsg-channel';
      const box = document.createElement('input');
      box.type = 'checkbox';
      box.checked = on;
      box.addEventListener('change', () => {
        names = box.checked ? [...names, c.name] : names.filter((n) => n !== c.name);
        try { localStorage.setItem(STORE, JSON.stringify(names)); } catch { /* private mode */ }
        markDirty(); draw();
      });
      const text = document.createElement('span');
      text.className = 'mat-check__text';
      text.textContent = c.name;
      const extra = [c.unit, c.count < items.length ? `in ${c.count} von ${items.length} Logs` : null].filter(Boolean).join(' · ');
      if (extra) text.append(' ', Object.assign(document.createElement('span'), { className: 'mat-muted nsg-unit', textContent: extra }));
      if (on) {
        const k = names.indexOf(c.name);
        const dash = document.createElement('span');
        dash.className = 'nsg-dash';
        dash.style.borderTopStyle = k % DASHES.length === 0 ? 'solid' : k % DASHES.length === 2 ? 'dotted' : 'dashed';
        text.prepend(dash);
      }
      label.append(box, text);
      li.append(label);
      list.append(li);
    }
    $('[data-channel-count]').textContent = `${names.length} gewählt`;
  }
  search.addEventListener('input', renderList);

  // ---- x axis and alignment ------------------------------------------------------------------------------------------------------------
  const xSelect = $('[data-x-axis]');
  const evChannel = $('[data-event-channel]');
  const evOp = $('[data-event-op]');
  const evValue = $('[data-event-value]');

  function fillChannels() {
    const numeric = union().filter((c) => !c.text && !c.constant);
    xSelect.length = 1;
    for (const c of numeric) xSelect.append(new Option(c.unit ? `${c.name} (${c.unit})` : c.name, c.name));
    xSelect.value = xAxis;
    const keep = evChannel.value;
    evChannel.textContent = '';
    for (const c of union().filter((u) => !u.constant)) evChannel.append(new Option(c.unit ? `${c.name} (${c.unit})` : c.name, c.name));
    if (keep) evChannel.value = keep;
    renderPresets();
  }

  xSelect.addEventListener('change', () => { xAxis = xSelect.value; range = null; mark = null; if (xAxis) moving = false; setMoving(moving); markDirty(); });

  function presets() {
    const all = union().filter((c) => !c.constant && !c.text);
    const find = (re) => all.find((c) => re.test(c.name));
    const out = [];
    const pedal = find(/accel.*ped|pedal|\bped\b/i) || find(/throttle|drossel/i);
    if (pedal) out.push({ label: 'Vollgas', channel: pedal.name, op: 'ge', value: pedal.unit === '%' ? 99 : 99 });
    const rpm = find(/\brpm\b|drehzahl/i);
    if (rpm) out.push({ label: 'Drehzahl 3.000', channel: rpm.name, op: 'ge', value: 3000 });
    const gear = find(/\bgear\b|gang/i);
    if (gear) [2, 3, 4].forEach((g) => out.push({ label: `${g}. Gang`, channel: gear.name, op: 'eq', value: g }));
    return out;
  }

  function renderPresets() {
    const box = $('[data-presets]');
    box.textContent = '';
    // Logs of different loggers (e.g. MHD and RaceBox) have no channel in common, but each knows when it was recorded.
    if (items.length > 1 && items.every((it) => it.recordedAt)) {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = 'mat-btn mat-btn--ghost mat-btn--sm';
      b.textContent = 'Nach Uhrzeit';
      b.addEventListener('click', alignByClock);
      box.append(b);
    }
    for (const p of presets()) {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = 'mat-btn mat-btn--ghost mat-btn--sm';
      b.textContent = p.label;
      b.addEventListener('click', () => { evChannel.value = p.channel; evOp.value = p.op; evValue.value = String(p.value); align(); });
      box.append(b);
    }
    if (!evValue.value && presets()[0]) {
      const p = presets()[0];
      evChannel.value = p.channel; evOp.value = p.op; evValue.value = String(p.value);
    }
  }

  // The moment of the event in each log: where the condition starts to hold (it did not hold before); a log that holds it from its first
  // value on and never starts it again uses that first value. On the time axis x = 0 is the event, with 0.5 s before it.
  const PRE_ROLL = 0.5;
  async function align() {
    const name = evChannel.value, op = evOp.value, value = parseFloat(String(evValue.value).replace(',', '.'));
    if (!name || !Number.isFinite(value)) return;
    await Promise.all(items.map((it) => load(it, [name])));
    const test = (v) => (op === 'ge' ? v >= value : op === 'le' ? v <= value : Math.abs(v - value) < 1e-6);
    const missed = [];
    for (const it of items) {
      const v = values(it, name);
      let found = null, firstHit = null, prev = null;
      for (let r = 0; v && r < it.time.length; r++) {
        if (v[r] == null) continue;
        const hit = test(v[r]);
        if (hit && firstHit == null) firstHit = it.time[r];
        if (hit && prev === false) { found = it.time[r]; break; }
        prev = hit;
      }
      found ??= firstHit;
      if (found == null) { missed.push(it.title); continue; }
      const pre = xAxis ? 0 : PRE_ROLL;
      it.start = Math.max(0, Math.round((found - pre) * 1000) / 1000);
      it.offset = xAxis ? 0 : -Math.round((found - it.start) * 1000) / 1000;
    }
    $('[data-align-result]').textContent = missed.length
      ? `Ausgerichtet; nicht gefunden in: ${missed.join(', ')} (dort bleibt der Start, wie er war).`
      : xAxis
        ? `Ausgerichtet: jedes Log beginnt in dem Moment, in dem „${name}“ die Bedingung erfüllt.`
        : `Ausgerichtet: bei 0 s erfüllt „${name}“ in jedem Log die Bedingung; davor 0,5 s Vorlauf.`;
    range = null;
    markDirty();
    draw(false);
  }
  $('[data-align]').addEventListener('click', align);

  // Every log on the clock: the first one at 0, the others by how much later (or earlier) they were recorded. The clocks of two loggers
  // agree only to about a second, so the result is a start for the fine adjustment by dragging or with the arrows.
  function alignByClock() {
    const ref = Date.parse(items[0].recordedAt);
    for (const it of items) {
      it.start = 0;
      it.offset = Math.round((Date.parse(it.recordedAt) - ref)) / 1000;
    }
    if (xAxis) { xAxis = ''; xSelect.value = ''; }
    $('[data-align-result]').textContent = 'Nach Uhrzeit ausgerichtet. Die Uhren zweier Logger gehen oft um eine Sekunde auseinander: fein nachjustieren mit „Verschieben“ oder den Pfeilen.';
    range = null;
    markDirty();
    draw(false);
  }

  // ---- automatic alignment by the signals (owner) ----------------------------------------------------------------------------------------
  // The server compares the speed of one log with the engine speed of the other near what their clocks say, and answers the offsets.
  const autoButton = $('[data-auto-align]');
  autoButton?.addEventListener('click', async () => {
    autoButton.disabled = true;
    const result = $('[data-align-result]');
    result.textContent = 'Gleiche die Signale ab …';
    try {
      const res = await post('AutoAlign', state());
      const answer = await res.json().catch(() => null);
      if (!res.ok || !Array.isArray(answer)) { result.textContent = answer?.error || 'Der Abgleich ist fehlgeschlagen.'; return; }
      const lines = [];
      for (const r of answer) {
        const it = items.find((x) => x.publicId === r.logPublicId);
        if (!it) continue;
        if (r.error) { lines.push(`„${it.title}“: ${r.error} – unverändert.`); continue; }
        if (r.offset != null) it.offset = r.offset;
        const score = r.score == null ? '' : `Übereinstimmung ${nf(2).format(r.score)}`;
        if (r.matched) {
          const shift = r.fromClock == null ? '' : `, ${nf(1).format(Math.abs(r.fromClock))} s gegenüber der Uhrzeit verschoben`;
          lines.push(`„${it.title}“: über ${r.signalB} ↔ ${r.signalA} abgeglichen (${score}${shift}).${r.usedClock ? '' : ' Ohne Uhrzeit: bei mehreren gleichen Läufen bitte prüfen.'}`);
        } else {
          lines.push(`„${it.title}“: keine sichere Übereinstimmung${score ? ` (${score})` : ''} – ${r.usedClock ? 'nach Uhrzeit ausgerichtet' : 'unverändert'}, bitte von Hand nachjustieren.`);
        }
      }
      if (xAxis) { xAxis = ''; xSelect.value = ''; }
      result.textContent = lines.join(' ');
      range = null;
      markDirty();
      draw(false);
    } finally {
      autoButton.disabled = false;
    }
  });

  // ---- saving and merging (owner) ------------------------------------------------------------------------------------------------------
  const state = () => ({ title: null, xAxis: xAxis || null, channels: names, items: items.map((it) => ({ logPublicId: it.publicId, start: it.start, offset: it.offset })) });

  async function post(handler, body, timeout) {
    const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value;
    return fetch(`/v/${encodeURIComponent(meta.publicId)}?handler=${handler}`, {
      method: 'POST', credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json', RequestVerificationToken: token || '' },
      body: JSON.stringify(body),
      signal: timeout ? AbortSignal.timeout?.(timeout) : undefined,
    });
  }

  async function save() {
    const at = edits;
    const label = $('[data-save-state]');
    const ok = await post('Save', state(), 20000).then((res) => res.ok, () => false); // no network or no answer: failed, too
    if (!ok) label.textContent = 'Speichern fehlgeschlagen';
    else if (edits === at) { dirty = false; $('[data-save]').disabled = true; label.textContent = 'Gespeichert'; }
    return ok;
  }
  $('[data-save]')?.addEventListener('click', save);

  // The properties (title, visibility) are a form of their own, and sending it loads the page again: what was aligned is saved first, so
  // this "Speichern" loses nothing either. When that fails, nothing is sent and the form says so.
  const props = document.querySelector('[data-props]');
  let sending = false;
  props?.addEventListener('submit', async (e) => {
    if (!dirty) return;
    e.preventDefault();
    if (sending) return;
    sending = true;
    const error = props.querySelector('[data-props-error]');
    const button = props.querySelector('[type="submit"]');
    error.hidden = true;
    button.classList.add('is-loading');
    button.setAttribute('aria-busy', 'true');
    let ok = true;
    while (ok && dirty) ok = await save(); // again when something changed meanwhile
    sending = false;
    button.classList.remove('is-loading');
    button.removeAttribute('aria-busy');
    if (ok) props.requestSubmit(); else error.hidden = false;
  });

  // The comparison is saved first (its alignment is what the merged log is made of), then the new log opens.
  const mergeButton = $('[data-merge]');
  mergeButton?.addEventListener('click', async () => {
    mergeButton.disabled = true;
    try {
      while (dirty) if (!(await save())) return; // again when something changed meanwhile
      const res = await post('Merge', state());
      const answer = await res.json().catch(() => ({}));
      if (res.ok && answer.url) { window.location.href = answer.url; return; }
      $('[data-save-state]').textContent = answer.error || 'Zusammenführen fehlgeschlagen';
    } finally {
      mergeButton.disabled = false;
    }
  });
  window.addEventListener('beforeunload', (e) => { if (dirty) { e.preventDefault(); e.returnValue = ''; } });

  // ---- size and theme ------------------------------------------------------------------------------------------------------------------
  new ResizeObserver(() => { if (plot) plot.setSize({ width: plotEl.clientWidth, height: plot.height }); }).observe(plotEl);
  new MutationObserver(() => draw()).observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] });

  fillAdd();
  fillChannels();
  draw(false);
})();
