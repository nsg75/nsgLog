// nsgLog – the chart under a finger, for the log view and the comparison. uPlot knows the mouse only. Here one finger moving sideways reads
// the values, two fingers zoom and shift the x axis, and moving up or down scrolls the page as everywhere (touch-action: pan-y in app.css).
// Also the steps of the zoom buttons: on a touch screen they zoom around the place that was touched last, not around the middle.
window.NsgChartTouch = (function () {
  'use strict';

  const SLOP = 8;       // px a finger moves before it counts as reading (sideways) or scrolling (up and down)
  const MIN_PINCH = 24; // px between two fingers that are almost on each other: no jump to a huge zoom

  const coarse = window.matchMedia('(pointer: coarse)').matches;
  const HINT = 'Seitlich wischen zeigt die Werte, zwei Finger zoomen. + und − zoomen um die zuletzt berührte Stelle.';

  /** The range [min, max] inside [a, z]: as wide as before where that fits, shifted in from the edge. */
  function fit(min, max, a, z) {
    const width = Math.min(max - min, z - a);
    if (min < a) return [a, a + width];
    if (max > z) return [z - width, z];
    return [min, max];
  }

  /** The next range of a zoom button: half or double, around the mark when it is in view, else around the middle. */
  function step(u, dir, [a, z], mark) {
    const min = u.scales.x.min ?? a, max = u.scales.x.max ?? z;
    const at = mark != null && mark >= min && mark <= max ? mark : (min + max) / 2;
    const f = dir === 'in' ? 0.5 : 2;
    return fit(at - (at - min) * f, at + (max - at) * f, a, z);
  }

  /** Shows the values at x (the line of the cursor), as after a tap: tapping a button elsewhere had hidden it. */
  function show(u, x) {
    if (x == null || x < u.scales.x.min || x > u.scales.x.max) return;
    u.setCursor({ left: u.valToPos(x, 'x'), top: u.over.clientHeight / 2 });
  }

  /**
   * @param u the chart (uPlot); a chart that is drawn anew is attached anew
   * @param bounds () => [a, z], the whole x axis
   * @param minSpan () => the narrowest range two fingers zoom to
   * @param onMark (x) => called with the x that was touched or read last
   */
  function attach(u, { bounds, minSpan, onMark }) {
    // The frame of the chart, not only the drawing area: a finger may start on an axis.
    const wrap = u.over.parentElement;
    let mode = null; // null | 'wait' (one finger, not decided) | 'read' | 'pinch' | 'done' (nothing more until every finger is up)
    let start = null;
    let frame = 0;
    let next = null;

    // Only the fingers on this chart: the thumb that holds the phone may rest beside it.
    const fingers = (e) => Array.from(e.touches).filter((t) => wrap.contains(t.target));
    const width = () => u.over.clientWidth;
    const leftOf = (clientX) => clientX - u.over.getBoundingClientRect().left;
    const inside = (left) => Math.max(0, Math.min(width(), left));
    const xAt = (left) => u.posToVal(inside(left), 'x');

    // At most one redraw per frame, however many events come in.
    function later(work) {
      next = work;
      if (frame) return;
      frame = requestAnimationFrame(() => { frame = 0; const run = next; next = null; run?.(); });
    }

    function read(touch) {
      if (!wrap.isConnected) return; // drawn anew meanwhile: the finger is still on the old chart, which has no size any more
      const left = inside(leftOf(touch.clientX));
      const top = Math.max(0, Math.min(u.over.clientHeight, touch.clientY - u.over.getBoundingClientRect().top));
      onMark(xAt(left));
      later(() => u.setCursor({ left, top }));
    }

    function spread(a, b) {
      return {
        distance: Math.max(MIN_PINCH, Math.hypot(a.clientX - b.clientX, a.clientY - b.clientY)),
        middle: leftOf((a.clientX + b.clientX) / 2),
      };
    }

    function pinchFrom(a, b) {
      const [lo, hi] = bounds();
      const min = u.scales.x.min ?? lo, max = u.scales.x.max ?? hi;
      const { distance, middle } = spread(a, b);
      start = { distance, span: max - min, at: min + (middle / width()) * (max - min) };
      mode = 'pinch';
      onMark(Math.max(lo, Math.min(hi, start.at)));
    }

    // What was under the middle of the two fingers stays under it.
    function pinchTo(a, b) {
      const [lo, hi] = bounds();
      const { distance, middle } = spread(a, b);
      const narrowest = Math.min(minSpan(), start.span);
      const span = Math.max(narrowest, Math.min(hi - lo, start.span * start.distance / distance));
      const from = start.at - (middle / width()) * span;
      const [min, max] = fit(from, from + span, lo, hi);
      if (max > min) later(() => u.setScale('x', { min, max }));
    }

    wrap.addEventListener('touchstart', (e) => {
      const on = fingers(e);
      if (on.length === 1) {
        mode = 'wait';
        start = { x: on[0].clientX, y: on[0].clientY };
      } else if (on.length === 2 && mode !== 'done') {
        if (e.cancelable) e.preventDefault(); // else the browser zooms the page
        pinchFrom(on[0], on[1]);
      }
    }, { passive: false });

    wrap.addEventListener('touchmove', (e) => {
      const on = fingers(e);
      if (mode === 'pinch' && on.length >= 2) {
        if (e.cancelable) e.preventDefault();
        pinchTo(on[0], on[1]);
        return;
      }
      if (on.length !== 1) return;
      if (mode === 'wait') {
        const dx = Math.abs(on[0].clientX - start.x), dy = Math.abs(on[0].clientY - start.y);
        if (Math.max(dx, dy) < SLOP) return;
        mode = dx > dy ? 'read' : 'done'; // up or down is the page's
      }
      if (mode === 'read') {
        if (e.cancelable) e.preventDefault();
        read(on[0]);
      }
    }, { passive: false });

    wrap.addEventListener('touchend', (e) => {
      // A tap: the browser makes mouse events of it, uPlot shows the values; only the place is kept.
      if (mode === 'wait' && e.changedTouches.length === 1 && wrap.isConnected) onMark(xAt(leftOf(e.changedTouches[0].clientX)));
      if (fingers(e).length === 0) mode = null;
      else if (mode === 'pinch' || mode === 'read') mode = 'done'; // the finger that stays does not start something new
    });
    wrap.addEventListener('touchcancel', (e) => { mode = fingers(e).length === 0 ? null : 'done'; });
  }

  return { attach, step, fit, show, coarse, HINT };
})();
