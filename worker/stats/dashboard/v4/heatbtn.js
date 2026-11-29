// 1.1.1 (29 nov. 2026, the owner: "the heat map marks the wrong place because the app grows, with accounts and in Settings"): where
// a button cell of the click map goes on the page capture. Only numbers and names, no HTML: app.js draws them; the Worker's tests
// load this file as it is (worker/stats/test/mapa-calor.test.mjs).
// - A button cell (heatBtn: [name, index, dx, dy, n]) is the app's click on the button with that Click handler, the index-th of them
//   in the order the demo's --mapa lists them (ui-map.js r, then more). It goes on that box whatever the height of the user's page.
// - The app had more of them than the capture (more accounts than the demo): on the first box, marked folded.
// - Beside a list row's buttons (dx, dy in steps of UI.STEPPX from the row's first button): a page-grid sized cell around that point.
// - A button the capture has no box for: null (app.js lists it under the map).
'use strict';
(function (root) {
  function btnBox(UI, S, name, k, dx, dy) {
    const b = S.buttons.find((q) => q.id === name && q.r);
    if (!b) return null;
    const all = [b.r, ...(b.more || [])], folded = k >= all.length, r = all[folded ? 0 : k];
    if (dx == null) return { x: r[0], y: r[1], w: r[2], h: r[3], label: b.label, folded };
    const cw = (UI.W - UI.X0) / UI.COLS, px = r[0] + dx * UI.STEPPX, py = r[1] + dy * UI.STEPPX;
    return { x: px - cw / 2, y: py - UI.ROWPX / 2, w: cw, h: UI.ROWPX, label: null, folded, px, py };
  }
  /** What is under a button cell, for the tips and the lists; plain leaves out the notes (to add the cells up by name). */
  function btnName(UI, S, name, k, dx, dy, plain = false) {
    const p = btnBox(UI, S, name, k, dx, dy);
    if (!p) return plain ? name : `${name} (sem lugar na captura)`;
    const under = (q) => q.r && [q.r, ...(q.more || [])].some((rr) => p.px >= rr[0] - 4 && p.px <= rr[0] + rr[2] + 4 && p.py >= rr[1] - 4 && p.py <= rr[1] + rr[3] + 4);
    const label = p.label || (S.buttons.find(under) || {}).label || 'fora dos botões';
    return p.folded && !plain ? `${label} (numa linha que a captura não tem)` : label;
  }
  root.V4H = { btnBox, btnName };
})(typeof window !== 'undefined' ? window : globalThis);
