// The 3D review of 28 Nov. 2026: what must hold after it.
//   node --test tools/site-3d-revisao.test.mjs
// - the IP the app shows on the Connection capture is under its patches (the 3D monitor and the home's window) and the rings
//   sit on the app of today (the 1.0.1 sidebar moved the content 64 px of 1240 to the left; nothing checked it)
// - the picture is graded in the output step: no full size step of its own, the composer's second buffer never made
// - frame pacing on a fast touch screen: even 60 frames a second when the world cannot keep up, every frame when it can
// - on a phone the guides' 3D band sits on its room while the 3D loads and after "On this page" opens
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { inflateSync } from 'node:zlib';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const read = (p) => readFileSync(join(ROOT, p), 'utf8').replace(/\r\n/g, '\n');
const src = read('site/assets/src/world.js'), guides = read('site/assets/guides/src/guides.js');
const home = read('site/index.html'), css = read('site/assets/guide-reading.css');
const bundles = { 'scenes.min.js': read('site/assets/js/scenes.min.js'), 'world.min.js': read('site/assets/guides/world.min.js') };

// an 8-bit PNG, RGB or RGBA, not interlaced, without a package
function png(buf) {
  let p = 8, w = 0, h = 0, ct = 0; const idat = [];
  while (p < buf.length) {
    const len = buf.readUInt32BE(p), type = buf.toString('latin1', p + 4, p + 8);
    if (type === 'IHDR') { w = buf.readUInt32BE(p + 8); h = buf.readUInt32BE(p + 12); ct = buf[p + 17]; }
    else if (type === 'IDAT') idat.push(buf.subarray(p + 8, p + 8 + len));
    p += 12 + len;
  }
  const bpp = ct === 6 ? 4 : 3, raw = inflateSync(Buffer.concat(idat)), st = w * bpp, out = new Uint8Array(w * h), cur = new Uint8Array(st), prev = new Uint8Array(st);
  for (let y = 0; y < h; y++) {
    const f = raw[y * (st + 1)], o = y * (st + 1) + 1;
    for (let x = 0; x < st; x++) {
      const a = x >= bpp ? cur[x - bpp] : 0, b = prev[x], c = x >= bpp ? prev[x - bpp] : 0; let v = raw[o + x];
      if (f === 1) v += a; else if (f === 2) v += b; else if (f === 3) v += (a + b) >> 1;
      else if (f === 4) { const pa = Math.abs(b - c), pb = Math.abs(a - c), pc = Math.abs(a + b - 2 * c); v += pa <= pb && pa <= pc ? a : pb <= pc ? b : c; }
      cur[x] = v & 255;
    }
    for (let x = 0; x < w; x++) out[y * w + x] = Math.max(cur[x * bpp], cur[x * bpp + 1], cur[x * bpp + 2]);
    prev.set(cur);
  }
  return { w, h, v: out };
}
// the box of the bright pixels (text) in a part of the capture, in the 1240 x 800 the site works in
function bright(img, [l, t, r, b], min = 200) {
  const k = img.w / 1240; let x0 = 1e9, y0 = 1e9, x1 = -1, y1 = -1;
  for (let y = Math.round(t * k); y < Math.round(b * k); y++) for (let x = Math.round(l * k); x < Math.round(r * k); x++) {
    if (img.v[y * img.w + x] >= min) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
  }
  return [x0 / k, y0 / k, (x1 + 1) / k, (y1 + 1) / k];
}
const conn = png(readFileSync(join(ROOT, 'docs/screenshots/connection.png')));

test('the big IP of the Connection capture is under its patch, on the 3D monitor and on the home\'s window', () => {
  const ip = bright(conn, [90, 200, 520, 260]);   // "198.51.100.23" under IP SERVERS SEE (the copy button is grey, under 200)
  const m = src.match(/patch\(1240 \* ([\d.]+), 800 \* ([\d.]+), 1240 \* ([\d.]+), 800 \* ([\d.]+), 37,/);
  assert.ok(m, 'world.js paints the big IP');
  const [x, y, w, h] = [1240 * m[1], 800 * m[2], 1240 * m[3], 800 * m[4]];
  assert.ok(x <= ip[0] - 2 && x >= ip[0] - 12, `the 3D monitor's patch starts at ${x.toFixed(0)} px, the IP at ${ip[0].toFixed(0)}: it must start just before it`);
  assert.ok(x + w >= ip[2] + 2 && y <= ip[1] && y + h >= ip[3], 'and covers all of it');
  for (const r of home.matchAll(/\.p-ip\{left:([\d.]+)%;top:([\d.]+)%;width:([\d.]+)%;height:([\d.]+)%/g)) {
    const [l, t, ww, hh] = [12.4 * r[1], 8 * r[2], 12.4 * r[3], 8 * r[4]];
    assert.ok(l <= ip[0] - 2 && l >= ip[0] - 12 && l + ww >= ip[2] + 2 && t <= ip[1] && t + hh >= ip[3], `site/index.html .p-ip at ${r[1]}% must cover the IP (${(ip[0] / 12.4).toFixed(2)}% to ${(ip[2] / 12.4).toFixed(2)}%)`);
  }
  assert.equal([...home.matchAll(/\.p-ip\{left:/g)].length, 2, 'both .p-ip rules checked');
});

test('the top bar\'s IP of the Connection capture is under its patch (3D monitor and home window)', () => {
  const ip = bright(conn, [813, 8, 925, 30], 150);   // right of "Protected" (green, ends at 808)
  const m = src.match(/patch\(1240 \* ([\d.]+), 800 \* ([\d.]+), 1240 \* ([\d.]+), 800 \* ([\d.]+), 11\.5,/);
  const [x, y, w, h] = [1240 * m[1], 800 * m[2], 1240 * m[3], 800 * m[4]];
  assert.ok(x <= ip[0] && x + w >= ip[2] && y <= ip[1] && y + h >= ip[3], `the pill's patch ${x.toFixed(0)}..${(x + w).toFixed(0)} covers the IP ${ip[0].toFixed(0)}..${ip[2].toFixed(0)}`);
  for (const r of home.matchAll(/\.p-bar\{left:([\d.]+)%;top:([\d.]+)%;width:([\d.]+)%;height:([\d.]+)%/g)) assert.ok(12.4 * r[1] <= ip[0] && 12.4 * (+r[1] + +r[3]) >= ip[2], '.p-bar covers it');
});

test('the rings of the left-hand pages sit on the content, not where it was before the 1.0.1 sidebar (left of 8.4 % is the sidebar)', () => {
  const rx = {};
  for (const r of home.matchAll(/\.win\[data-pg=(\w+)\] \.ring(?:,[^{]*)?\{--rx:([\d.]+)%/g)) rx[r[1]] = +r[2];
  assert.deepEqual(Object.keys(rx).sort(), ['accounts', 'configs', 'connection', 'profiles', 'regions', 'servers']);
  // the content column starts at 129 of 1240 (10.4 %): a ring that starts more than 4 % to its right points at the old place
  for (const pg of ['connection', 'accounts', 'regions', 'profiles']) assert.ok(rx[pg] >= 8.4 && rx[pg] < 12, `${pg} ring at ${rx[pg]}%`);
  // and the connection ring is the first mark's box (the big IP)
  const mk = home.match(/class="mk" data-pg="connection"[^>]*--x:([\d.]+)%/);
  assert.equal(rx.connection, +mk[1]);
});

test('the bloom is added and the picture graded in the output step: no full size step of its own, one MSAA buffer', () => {
  assert.doesNotMatch(src, /new ShaderPass\(/, 'no ShaderPass: its write, resolve and read of the whole frame are gone');
  assert.match(src, /outPass\.uniforms\.tBloom = \{ value: null \};/);
  assert.match(src, /\.replace\('gl_FragColor = texture2D\( tDiffuse, vUv \);', GRADE\)/);
  assert.match(src, /outPass\.needsSwap = false;\n {2}composer\.addPass\(outPass\);/, 'the output pass swaps nothing, so the scene is always drawn to the first buffer');
  assert.match(src, /outPass\.uniforms\.tBloom\.value = bloom\.renderTargetsHorizontal\[0\]\.texture;/);
  // the grade keeps its sums: the night blue darks, the OLED toe, the neon roll-off
  for (const s of ['mix(vec3(1.), vec3(.76, .92, 1.16), s) - .0012*s', 'c.rgb *= (l + .002)/(l + .005);', 'float f = .75 + .25*(1. - exp(-(mx - .75)/.25));']) assert.ok(src.includes(s), s);
  for (const [name, text] of Object.entries(bundles)) assert.ok(text.includes('uniform sampler2D tDiffuse, tBloom;') && text.includes('vec3(.76, .92, 1.16)'), `${name} is built from this source`);
});

test('frame pacing: a touch screen faster than 60 Hz that the world cannot keep up with draws 60 even frames, one that can keeps its rate', () => {
  const i = src.indexOf('function pacer()'), j = src.indexOf('\n}\n', i) + 2;
  const pacer = new Function(src.slice(i, j) + '\nreturn pacer;')();
  // vsync: the screen's frame; miss(n): the world takes two frames on the n-th drawn frame
  const run = (vsync, miss, n = 1200) => {
    const p = pacer(); let t = 0, last = 0, drawn = 0; const at = [];
    for (let k = 0; k < n; k++) { t += vsync; if (p(t, last)) { drawn++; at.push(t); last = t; if (miss(drawn)) t += vsync; } }
    const iv = at.slice(-60).map((x, q, a) => (q ? x - a[q - 1] : 0)).slice(1);
    return { fps: drawn / (t / 1000), iv: [...new Set(iv.map((x) => x.toFixed(1)))] };
  };
  const keeps = run(1000 / 120, () => false);
  assert.ok(keeps.fps > 118, `120 Hz, keeping up: every frame (${keeps.fps.toFixed(0)})`);
  const slow = run(1000 / 120, (d) => d % 4 !== 0);
  assert.deepEqual(slow.iv, ['16.7'], `120 Hz, mostly late: one frame every 16.7 ms (${slow.iv})`);
  const at60 = run(1000 / 60, (d) => d % 2 === 0);
  assert.ok(at60.fps > 39 && at60.fps < 41, 'a 60 Hz screen is never held back by the pacer');
  const ninety = run(1000 / 90, () => false);
  assert.ok(ninety.fps > 88, '90 Hz, keeping up: every frame');
  assert.match(src, /const pace = !still && matchMedia\('\(pointer: coarse\)'\)\.matches \? pacer\(\) : null;/, 'only on a touch screen, never with reduced motion');
  assert.match(src, /if \(pace && !pace\(now, last\)\) \{ raf = requestAnimationFrame\(frame\); return; \}/);
});

test('guides on a phone: the 3D band sits on its room while the 3D loads and follows it when "On this page" opens', () => {
  assert.match(css, /@supports \(anchor-name:--a\)\{\s*\.gstage \.groom\{anchor-name:--groom\}\s*\.gstage \.gw\{top:anchor\(--groom top\);height:anchor-size\(--groom height\);position-visibility:always\}/);
  assert.match(guides, /ro = new ResizeObserver\(place\); ro\.observe\(stg\);/, 'without anchors, the band follows the hero\'s height once the 3D is there');
  assert.ok(bundles['world.min.js'].includes('--gw-top'), 'world.min.js is built from this guides.js');
});
