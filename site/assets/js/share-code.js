/*! The CS2 crosshair code layouts and how they are read, ported from csgo-sharecode 7.0.0, https://github.com/akiver/csgo-sharecode. MIT License. Copyright (c) 2017-present AkiVer. Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions: The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software. THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE. */
/* Pickroute share codes, read in the browser for the share page (site/share/). A link is
   https://sepd0x.github.io/pickroute/share/#r1.<base64url JSON> (a regions preset) or #x1.<...> (a crosshair): the part after "#"
   never leaves the browser, and nothing here sends anything anywhere. Reading is the app's own (src/Core/ShareCode.cs) step by
   step: a size limit before anything is decoded, every field checked, an unknown field refused. Names come from strangers, so the
   page only ever puts them on screen as text (textContent), never as HTML.
   The crosshair part is src/Core/Steam/CrosshairCodes.cs (decoding, the conversion to the code CS2 imports today) and the
   preview of src/Views/MainWindow.Configs.cs (CrosshairShapes), in JavaScript.
   The same file runs in the page (window.ShareCode) and in node (tools/site-share.test.mjs requires it). */
(function (root) {
  'use strict';

  var FORMAT = 1;                // the newest format read; a higher one asks to update the app
  var MAX_TEXT = 16 * 1024, MAX_CODE = 4096, MAX_JSON = 3072, MAX_IDS = 120;
  var PAGE = 'https://sepd0x.github.io/pickroute/share/';
  var GAMES = { 730: 'CS2', 570: 'Dota 2', 1422450: 'Deadlock' };
  var CONTINENTS = ['Europe', 'North America', 'South America', 'Asia', 'Middle East', 'Africa', 'Oceania'];
  var NAME_PRESET = 48, NAME_CROSSHAIR = 60;

  // ------------------------------------------------------------ finding the code

  // The app's pattern is (?<![A-Za-z0-9_.-])([rx])(\d{1,3})\.([A-Za-z0-9_-]{16,}). Older Safari has no lookbehind, so the
  // character before a match is checked by hand: the first place where the pattern matches with no such character before it.
  var CODE_RX = /([rx])([0-9]{1,3})\.([A-Za-z0-9_-]{16,})/g, BEFORE = /[A-Za-z0-9_.-]/;
  function findCode(text) {
    CODE_RX.lastIndex = 0;
    for (;;) {
      var m = CODE_RX.exec(text);
      if (!m) return null;
      if (m.index > 0 && BEFORE.test(text.charAt(m.index - 1))) { CODE_RX.lastIndex = m.index + 1; continue; }
      return { tag: m[1], format: m[2], payload: m[3], code: m[0] };
    }
  }
  // Something that starts like a code but isn't one whole (cut in a message): the page says it is damaged, not "no code"
  var LOOKS_LIKE = /(^|[^A-Za-z0-9_.-])[rx][0-9]{1,3}\./;

  // ------------------------------------------------------------ base64url, UTF-8 and JSON, as strict as the app

  var B64 = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_';
  function fromBase64Url(s) {
    if (s.length % 4 === 1) return null;
    var out = [], acc = 0, bits = 0;
    for (var i = 0; i < s.length; i++) {
      var v = B64.indexOf(s.charAt(i));
      if (v < 0) return null;
      acc = (acc << 6) | v; bits += 6;
      if (bits >= 8) { bits -= 8; out.push((acc >> bits) & 255); }
    }
    return out;
  }

  // Valid UTF-8 only: no overlong forms, no surrogates, nothing over U+10FFFF (as .NET's strict decoder)
  function utf8(bytes) {
    var s = '', i = 0;
    while (i < bytes.length) {
      var b = bytes[i], cp, n;
      if (b < 0x80) { cp = b; n = 0; }
      else if (b >= 0xc2 && b <= 0xdf) { cp = b & 0x1f; n = 1; }
      else if (b >= 0xe0 && b <= 0xef) { cp = b & 0x0f; n = 2; }
      else if (b >= 0xf0 && b <= 0xf4) { cp = b & 0x07; n = 3; }
      else return null;
      if (i + n >= bytes.length && n) return null;
      for (var k = 1; k <= n; k++) {
        var c = bytes[i + k];
        if ((c & 0xc0) !== 0x80) return null;
        cp = (cp << 6) | (c & 0x3f);
      }
      if ((n === 2 && (cp < 0x800 || (cp >= 0xd800 && cp <= 0xdfff))) || (n === 3 && (cp < 0x10000 || cp > 0x10ffff))) return null;
      s += String.fromCodePoint(cp);
      i += n + 1;
    }
    return s;
  }

  // A number keeps its text, so 730 and 730.0 are told apart (the app takes only a whole number for the game)
  function Num(raw) { this.raw = raw; }
  // RFC 8259 JSON, at most 32 deep, a key never twice in an object, no lone surrogate in a string. Throws on anything else.
  function parseJson(s) {
    var i = 0, depth = 0;
    function fail() { throw new SyntaxError('not JSON'); }
    function ws() { while (i < s.length && ' \t\n\r'.indexOf(s.charAt(i)) >= 0) i++; }
    function lit(w, v) { if (s.substr(i, w.length) !== w) fail(); i += w.length; return v; }
    function str() {
      var out = '';
      i++;
      for (;;) {
        if (i >= s.length) fail();
        var c = s.charAt(i++);
        if (c === '"') break;
        if (c === '\\') {
          var e = s.charAt(i++);
          if (e === 'u') { var h = s.substr(i, 4); if (!/^[0-9a-fA-F]{4}$/.test(h)) fail(); out += String.fromCharCode(parseInt(h, 16)); i += 4; }
          else if ('"\\/'.indexOf(e) >= 0) out += e;
          else if (e === 'b') out += '\b'; else if (e === 'f') out += '\f'; else if (e === 'n') out += '\n';
          else if (e === 'r') out += '\r'; else if (e === 't') out += '\t';
          else fail();
        } else if (c.charCodeAt(0) < 0x20) fail();
        else out += c;
      }
      if (/[\ud800-\udbff](?![\udc00-\udfff])|(^|[^\ud800-\udbff])[\udc00-\udfff]/.test(out)) fail();
      return out;
    }
    function value() {
      ws();
      var c = s.charAt(i);
      if (c === '{') {
        if (++depth > 32) fail();
        i++;
        var o = Object.create(null);
        ws();
        if (s.charAt(i) === '}') { i++; depth--; return o; }
        for (;;) {
          ws();
          if (s.charAt(i) !== '"') fail();
          var k = str();
          if (Object.prototype.hasOwnProperty.call(o, k)) fail();
          ws();
          if (s.charAt(i++) !== ':') fail();
          o[k] = value();
          ws();
          var d = s.charAt(i++);
          if (d === '}') break;
          if (d !== ',') fail();
        }
        depth--;
        return o;
      }
      if (c === '[') {
        if (++depth > 32) fail();
        i++;
        var a = [];
        ws();
        if (s.charAt(i) === ']') { i++; depth--; return a; }
        for (;;) {
          a.push(value());
          ws();
          var e2 = s.charAt(i++);
          if (e2 === ']') break;
          if (e2 !== ',') fail();
        }
        depth--;
        return a;
      }
      if (c === '"') return str();
      if (c === 't') return lit('true', true);
      if (c === 'f') return lit('false', false);
      if (c === 'n') return lit('null', null);
      var m = /^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?/.exec(s.slice(i));
      if (!m) fail();
      i += m[0].length;
      return new Num(m[0]);
    }
    var v = value();
    ws();
    if (i !== s.length) fail();
    return v;
  }
  var isObj = function (v) { return v !== null && typeof v === 'object' && !(v instanceof Num) && !Array.isArray(v); };

  // ------------------------------------------------------------ the fields

  // .NET's char.IsWhiteSpace (what string.Trim() takes off) and char.IsControl
  var WS = '\t\n\u000b\f\r \u0085\u00a0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200a\u2028\u2029\u202f\u205f\u3000';
  var CONTROL = /[\u0000-\u001f\u007f-\u009f]/;
  function goodName(s, max) {
    if (typeof s !== 'string' || s.length > max || CONTROL.test(s)) return null;
    if (!s.length || WS.indexOf(s.charAt(0)) >= 0 || WS.indexOf(s.charAt(s.length - 1)) >= 0) return null;   // empty, all spaces, or spaces round it
    return s;
  }
  // A region id as the app has it: its city and country, lowercase, with "-" for everything else ("frankfurt-germany"; letters of
  // any script), 2 to 64 long, no "-" at either end. Or a continent a shortcut kept on (keep lists only).
  // Counted and checked by UTF-16 unit, as .NET does (a character outside the BMP is two surrogates there, never a letter).
  var REGION_ID = /^[\p{Ll}\p{Lo}\p{Nd}-]+$/u, SURROGATE = /[\ud800-\udfff]/;
  var goodId = function (id) {
    return id.length >= 2 && id.length <= 64 && !SURROGATE.test(id) && REGION_ID.test(id) && id.charAt(0) !== '-' && id.charAt(id.length - 1) !== '-';
  };
  function idList(v, continents) {
    if (!Array.isArray(v) || v.length > MAX_IDS) return null;
    var list = [];
    for (var i = 0; i < v.length; i++) {
      var id = v[i];
      if (typeof id !== 'string') return null;
      var ok = goodId(id) || (continents && id.indexOf('continent:') === 0 && CONTINENTS.indexOf(id.slice(10)) >= 0);
      if (!ok || list.indexOf(id) >= 0) return null;
      list.push(id);
    }
    return list;
  }
  function onlyKeys(o, keys) { return Object.keys(o).every(function (k) { return keys.indexOf(k) >= 0; }); }
  var has = function (o, k) { return Object.prototype.hasOwnProperty.call(o, k); };

  /** What a text (the part of the address after "#", or anything with a code in it) holds:
   *  { kind: 'none' } nothing that looks like a code; { kind: 'error', why: 'damaged' | 'newer' | 'game' };
   *  { kind: 'preset', code, game, gameName, name, mode: 'keep' | 'block', ids }; { kind: 'crosshair', code, name, cs2, xh }. */
  function read(text) {
    text = typeof text === 'string' ? text : '';
    if (!text.trim()) return { kind: 'none' };
    if (text.length > MAX_TEXT) return { kind: 'error', why: 'damaged' };
    var m = findCode(text);
    if (!m) return LOOKS_LIKE.test(text) ? { kind: 'error', why: 'damaged' } : { kind: 'none' };
    var format = parseInt(m.format, 10);
    if (!(format >= 1)) return { kind: 'error', why: 'damaged' };
    if (format > FORMAT) return { kind: 'error', why: 'newer' };
    if (m.payload.length > MAX_CODE) return { kind: 'error', why: 'damaged' };
    var bytes = fromBase64Url(m.payload);
    if (!bytes || !bytes.length || bytes.length > MAX_JSON) return { kind: 'error', why: 'damaged' };
    var json = utf8(bytes), o;
    if (json == null) return { kind: 'error', why: 'damaged' };
    try { o = parseJson(json.replace(/^\ufeff+/, '')); } catch (x) { return { kind: 'error', why: 'damaged' }; }
    if (!isObj(o)) return { kind: 'error', why: 'damaged' };
    return m.tag === 'r' ? readPreset(o, m.code) : readCrosshair(o, m.code);
  }

  function readPreset(o, code) {
    var bad = { kind: 'error', why: 'damaged' };
    if (!onlyKeys(o, ['g', 'n', 'b', 'k']) || !(o.g instanceof Num)) return bad;
    // a whole number that fits an int, as JsonValue.TryGetValue<int>
    if (!/^-?[0-9]+$/.test(o.g.raw) || Math.abs(+o.g.raw) > 2147483647) return bad;
    var game = +o.g.raw;
    if (!has(GAMES, game)) return { kind: 'error', why: 'game' };
    var name = goodName(o.n, NAME_PRESET);
    if (name == null) return bad;
    var keep = has(o, 'k');
    if (keep === has(o, 'b')) return bad;   // one of the two, never both
    var ids = idList(keep ? o.k : o.b, keep);
    if (!ids || (keep && !ids.length)) return bad;
    return { kind: 'preset', code: code, game: game, gameName: GAMES[game], name: name, mode: keep ? 'keep' : 'block', ids: ids };
  }

  function readCrosshair(o, code) {
    var bad = { kind: 'error', why: 'damaged' };
    if (!onlyKeys(o, ['n', 'c'])) return bad;
    var name = goodName(o.n, NAME_CROSSHAIR), c = o.c;
    if (name == null || typeof c !== 'string' || c.length > 64 || findXh(c) !== c) return bad;
    var xh = decodeXh(c);
    if (!xh) return bad;
    // the code CS2 imports today: a CS2 code as it came, an older CSGO- code made into one
    return { kind: 'crosshair', code: code, name: name, cs2: xh.format === 'cs2' ? c : encodeXh(toCs2(xh)), xh: toCs2(xh) };
  }

  /** The link the app makes for a code: the page, then the code after "#". */
  function link(code) { return PAGE + '#' + code; }

  // ------------------------------------------------------------ CS2 crosshair codes (csgo-sharecode, MIT)

  // Base 57: no I, g, l, 0 or 1
  var DICT = 'ABCDEFGHJKLMNOPQRSTUVWXYZabcdefhijkmnopqrstuvwxyz23456789';
  var LEGACY_RX = new RegExp('^CSGO(-?[' + DICT + ']{5}){5}$'), CS2_RX = new RegExp('^CS[' + DICT + ']{44}$');
  var FIND_RX = new RegExp('(^|[^' + DICT + '-])(CSGO(?:-[' + DICT + ']{5}){5}|CS[' + DICT + ']{44})(?![' + DICT + '-])');
  /** The first crosshair code in a text, or null. */
  function findXh(text) { var m = FIND_RX.exec(text); return m ? m[2] : null; }

  var big = function (n) { return BigInt(n); };
  function charsToBytes(chars, length) {
    var n = big(0), base = big(DICT.length);
    for (var i = chars.length - 1; i >= 0; i--) n = n * base + big(DICT.indexOf(chars.charAt(i)));
    var bytes = [];
    if (n === big(0)) bytes.push(0);
    while (n > big(0)) { bytes.unshift(Number(n % big(256))); n = n / big(256); }
    if (bytes.length > length) return null;   // more than the format holds
    var o = [];
    for (var k = 0; k < length - bytes.length; k++) o.push(0);
    return o.concat(bytes);
  }
  function bytesToChars(bytes, count) {
    var n = big(0), base = big(DICT.length), s = '';
    for (var i = 0; i < bytes.length; i++) n = n * big(256) + big(bytes[i]);
    for (var k = 0; k < count; k++) { s += DICT.charAt(Number(n % base)); n = n / base; }
    return s;
  }
  var sum = function (b) { var t = 0; for (var i = 1; i < b.length; i++) t += b[i]; return t & 255; };
  var sbyte = function (v) { return v > 127 ? v - 256 : v; };

  /** The crosshair of a code, with the values CS2 applies, or null. */
  function decodeXh(code) {
    if (typeof code !== 'string') return null;
    code = code.trim();
    var b;
    if (CS2_RX.test(code)) {
      b = charsToBytes(code.slice(2), 32);
      if (!b || b[0] !== sum(b) || b[1] !== 1) return null;
      var height = b[2] | (b[3] << 8);
      if (!height) return null;   // CS2 refuses a screen height of 0
      var bits = (b[18] | (b[19] << 8) | (b[20] << 16) | (b[21] << 24)) >>> 0, g = b[14] | (b[15] << 8);
      return {
        format: 'cs2', style: Math.min(b[4] & 0x1f, 9), followRecoil: !!(b[4] & 0x20), dot: !!(b[4] & 0x40), t: !!(b[4] & 0x80),
        outlineMode: Math.min(b[13] >> 6, 2), r: b[5], g: b[6], b: b[7], a: b[8], or: b[9], og: b[10], ob: b[11], oa: b[12],
        gap: Math.max(-3840, Math.min(3840, g > 32767 ? g - 65536 : g)), length: b[16], thickness: Math.min(b[13] & 0x3f, 32),
        spreadLimit: b[17], splitDistance: bits & 0x7f, innerSplitAlpha: Math.min((bits >>> 7) & 0x7f, 100) / 100,
        outerSplitAlpha: (Math.min((bits >>> 14) & 0x7f, 70) + 30) / 100, splitSizeRatio: Math.min((bits >>> 21) & 0x7f, 100) / 100,
        screenHeight: Math.max(height, 240), scopeDotScale: Math.min((b[22] + 10) / 100, 2), scopeDotColor: ((bits >>> 28) & 1) === 1,
      };
    }
    if (LEGACY_RX.test(code)) {
      b = charsToBytes(code.split('CSGO').join('').split('-').join(''), 18);
      if (!b || b[0] !== sum(b)) return null;
      if (b[1] === 1) return {
        format: 'legacy1', gap: sbyte(b[2]) / 10, outline: b[3] / 2, r: b[4], g: b[5], b: b[6], a: b[7], splitDistance: b[8] & 7,
        followRecoil: ((b[8] >> 4) & 8) === 8, fixedGap: sbyte(b[9]) / 10, color: b[10] & 7, outlineMode: (b[10] & 8) === 8 ? 1 : 0,
        innerSplitAlpha: (b[10] >> 4) / 10, outerSplitAlpha: (b[11] & 0xf) / 10, splitSizeRatio: (b[11] >> 4) / 10, thickness: b[12] / 10,
        dot: ((b[13] >> 4) & 1) === 1, deployedWeaponGap: ((b[13] >> 4) & 2) === 2, alphaEnabled: ((b[13] >> 4) & 4) === 4,
        t: ((b[13] >> 4) & 8) === 8, style: (b[13] & 0xf) >> 1, length: b[14] / 10,
      };
      if (b[1] !== 3 && b[1] !== 4) return null;   // 2 never existed; a match code lands here too
      var pb = (b[10] | (b[11] << 8) | (b[12] << 16) | (b[13] << 24)) >>> 0;
      return {
        format: b[1] === 3 ? 'legacy3' : 'legacy4', style: b[2] & 0xf, followRecoil: !!(b[2] & 0x10), dot: !!(b[2] & 0x40), t: !!(b[2] & 0x80),
        outlineMode: b[1] === 3 ? ((b[2] & 0x20) ? 1 : 0) : (b[13] >> 4) & 3,
        r: b[3], g: b[4], b: b[5], a: b[6], gap: b[7], length: b[8], spreadLimit: b[9], splitDistance: pb & 0x7f,
        innerSplitAlpha: ((pb >>> 7) & 0x1f) / 20, outerSplitAlpha: (((pb >>> 12) & 0xf) + 6) / 20, splitSizeRatio: ((pb >>> 16) & 0x7f) / 100,
        thickness: (pb >>> 23) & 0x1f, screenHeight: b[14] | (b[15] << 8), or: 0, og: 0, ob: 0, oa: 255, scopeDotScale: 1, scopeDotColor: false,
      };
    }
    return null;
  }

  // .NET's Math.Round(v) (half to even) and Math.Round(v, MidpointRounding.AwayFromZero)
  function roundEven(v) { var f = Math.floor(v), d = v - f; return d > 0.5 ? f + 1 : d < 0.5 ? f : (f % 2 === 0 ? f : f + 1); }
  function roundAway(v) { return v < 0 ? -Math.floor(-v + 0.5) : Math.floor(v + 0.5); }
  function clamp(v, lo, hi) { return Math.max(lo, Math.min(hi, roundAway(v))); }
  var PRESETS = [[250, 50, 50], [50, 250, 50], [250, 250, 50], [50, 50, 250], [50, 250, 250]];

  /** The crosshair in the format CS2 imports today, drawn for a 1080 px high screen when it is the oldest kind (as the app). */
  function toCs2(c) {
    if (c.format === 'cs2') return c;
    var o = {}, k;
    for (k in c) o[k] = c[k];
    o.format = 'cs2';
    if (c.format !== 'legacy1') { o.or = 0; o.og = 0; o.ob = 0; o.oa = 255; o.scopeDotScale = 1; o.scopeDotColor = false; return o; }
    var h = 1080, s = h / 480, rgb = c.color >= 0 && c.color < 5 ? PRESETS[c.color] : [c.r, c.g, c.b];
    return {
      format: 'cs2', style: c.style === 1 || c.style === 4 ? 4 : c.style === 5 ? 2 : 0, followRecoil: c.followRecoil, dot: c.dot, t: c.t,
      outlineMode: c.outlineMode > 0 ? 1 : 0, r: rgb[0], g: rgb[1], b: rgb[2], a: c.alphaEnabled ? c.a : 255, or: 0, og: 0, ob: 0, oa: 255,
      length: roundEven(c.length * s), gap: roundEven(4 + c.gap), thickness: Math.max(1, roundEven(c.thickness * s)), spreadLimit: 255,
      splitDistance: c.splitDistance, innerSplitAlpha: c.innerSplitAlpha, outerSplitAlpha: Math.max(0.3, c.outerSplitAlpha),
      splitSizeRatio: c.splitSizeRatio, screenHeight: h, scopeDotScale: 1, scopeDotColor: false,
    };
  }

  /** The CS + 44 characters code of a crosshair in CS2's format. */
  function encodeXh(c) {
    var lim = function (v, lo, hi) { return Math.max(lo, Math.min(hi, v)); };
    var inner = clamp(lim(c.innerSplitAlpha, 0, 1) * 100, 0, 100), outer = clamp(lim(c.outerSplitAlpha, 0.3, 1) * 100, 30, 100) - 30;
    var ratio = clamp(lim(c.splitSizeRatio, 0, 1) * 100, 0, 100);
    var bits = (clamp(c.splitDistance, 0, 127) | (inner << 7) | (outer << 14) | (ratio << 21) | ((c.scopeDotColor ? 1 : 0) << 28)) >>> 0;
    var height = clamp(c.screenHeight, 0, 65535), gap = clamp(c.gap, -3840, 3840) & 0xffff;
    var b = [0, 1, height & 255, height >> 8,
      clamp(c.style, 0, 9) | ((c.followRecoil ? 1 : 0) << 5) | ((c.dot ? 1 : 0) << 6) | ((c.t ? 1 : 0) << 7),
      clamp(c.r, 0, 255), clamp(c.g, 0, 255), clamp(c.b, 0, 255), clamp(c.a, 0, 255),
      clamp(c.or, 0, 255), clamp(c.og, 0, 255), clamp(c.ob, 0, 255), clamp(c.oa, 0, 255),
      clamp(c.thickness, 0, 32) | (clamp(c.outlineMode, 0, 2) << 6), gap & 255, gap >> 8,
      clamp(c.length, 0, 255), clamp(c.spreadLimit, 0, 255), bits & 255, (bits >>> 8) & 255, (bits >>> 16) & 255, bits >>> 24,
      clamp(lim(c.scopeDotScale, 0.1, 2) * 100, 10, 200) - 10];
    while (b.length < 32) b.push(0);
    b[0] = sum(b);
    return 'CS' + bytesToChars(b, 44);
  }

  /** What CS2 draws on a 1080 px high screen, in whole pixels: bar length, gap, thickness (the dot's size too), bars, dot, T,
   *  outline (0 off, 1 all round, 2 top and left) and its width. */
  function pixels(c) {
    var k = 1080 / Math.max(240, Math.min(65535, c.screenHeight || 1080)), dotOnly = c.style === 6;
    return { length: roundEven(c.length * k), gap: roundEven(c.gap * k), thickness: roundEven(c.thickness * k), lines: !dotOnly,
      dot: c.dot || dotOnly, t: c.t, outline: c.outlineMode, outlineWidth: 1 };
  }

  /** The rectangles of the preview on a box px square, outlines first: CS2's pixels at 1080p at up to maxScale times, smaller
   *  when that doesn't fit, everything by the same amount (the app's CrosshairShapes, which uses 2). */
  function shapes(c, box, maxScale) {
    var out = [], p = pixels(c), lines = p.lines && p.length > 0, o = p.outline > 0 ? p.outlineWidth : 0, t = Math.max(p.thickness, 1);
    var reach = Math.max(lines ? Math.max(p.gap + p.length, -p.gap) : 0, t / 2) + o;
    var len, gap, th, ow, a, right, left;
    for (var s = Math.min(maxScale || 2, (box / 2 - 1) / Math.max(reach, 0.5)); ; s *= 0.95) {
      len = Math.max(1, roundEven(p.length * s)); gap = roundEven(p.gap * s); th = Math.max(1, roundEven(t * s)); ow = o > 0 ? Math.max(1, roundEven(o * s)) : 0;
      a = Math.floor(box / 2 - th / 2);
      var cx = a + th / 2;
      right = roundAway(cx + gap);
      left = 2 * cx - right;
      var far = Math.max(a + th, lines ? Math.max(right + len, left) : 0);
      if (far + ow <= Math.min(box, 2 * cx) || s < 0.05) break;
    }
    var rects = [];
    if (lines) {
      rects.push([right, a, len, th], [left - len, a, len, th], [a, right, th, len]);
      if (!p.t) rects.push([a, left - len, th, len]);
    }
    if (p.dot) rects.push([a, a, th, th]);
    if (ow) rects.forEach(function (r) {
      out.push({ outline: true, x: r[0] - ow, y: r[1] - ow, w: r[2] + (p.outline === 2 ? ow : 2 * ow), h: r[3] + (p.outline === 2 ? ow : 2 * ow) });
    });
    rects.forEach(function (r) { out.push({ outline: false, x: r[0], y: r[1], w: r[2], h: r[3] }); });
    return out;
  }

  /** Draws the crosshair on a canvas box CSS px square, sharp at the screen's own pixel ratio. */
  function draw(canvas, c, box, maxScale, ratio) {
    ratio = ratio || 1;
    canvas.width = Math.round(box * ratio); canvas.height = Math.round(box * ratio);
    var x = canvas.getContext('2d');
    if (!x) return;
    x.clearRect(0, 0, canvas.width, canvas.height);
    var fill = 'rgba(' + c.r + ',' + c.g + ',' + c.b + ',' + (Math.max(c.a, 70) / 255).toFixed(3) + ')';
    var edge = 'rgba(' + c.or + ',' + c.og + ',' + c.ob + ',' + (c.oa / 255).toFixed(3) + ')';
    shapes(c, box, maxScale).forEach(function (r) {
      var x0 = Math.round(r.x * ratio), y0 = Math.round(r.y * ratio);
      x.fillStyle = r.outline ? edge : fill;
      x.fillRect(x0, y0, Math.round((r.x + r.w) * ratio) - x0, Math.round((r.y + r.h) * ratio) - y0);
    });
  }

  /** A picture of the crosshair to keep or post (1200 x 630): the crosshair on the dark plate, its name, its CS2 code and the
   *  app's name, in the page's colours and fonts (look). Drawn here, in the browser; the name only ever as text on the canvas. */
  function drawCard(canvas, c, name, code, look) {
    var W = 1200, H = 630, P = 56, plate = H - 2 * P;
    canvas.width = W; canvas.height = H;
    var x = canvas.getContext('2d');
    if (!x) return false;
    x.fillStyle = look.bg; x.fillRect(0, 0, W, H);
    x.fillStyle = look.accent; x.fillRect(0, 0, W, 4);
    x.fillStyle = look.side; x.fillRect(P, P, plate, plate);
    x.strokeStyle = look.line; x.lineWidth = 2; x.strokeRect(P + 1, P + 1, plate - 2, plate - 2);
    var fill = 'rgba(' + c.r + ',' + c.g + ',' + c.b + ',' + (Math.max(c.a, 70) / 255).toFixed(3) + ')';
    var edge = 'rgba(' + c.or + ',' + c.og + ',' + c.ob + ',' + (c.oa / 255).toFixed(3) + ')';
    shapes(c, plate - 40, 12).forEach(function (r) { x.fillStyle = r.outline ? edge : fill; x.fillRect(P + 20 + r.x, P + 20 + r.y, r.w, r.h); });
    var left = P + plate + 56, room = W - left - P, y = P + 30;
    x.textBaseline = 'alphabetic';
    x.fillStyle = look.ink3; x.font = '400 26px ' + look.mono; x.fillText(look.label, left, y);
    // the name on up to three lines, a smaller size when it is long; a word too long for a line is cut with an ellipsis
    var size = name.length > 34 ? 52 : 64, lines = [], line = '';
    x.font = '500 ' + size + 'px ' + look.disp;
    var fit = function (s) { while (s.length > 1 && x.measureText(s + '\u2026').width > room) s = s.slice(0, -1); return s + '\u2026'; };
    name.split(/\s+/).forEach(function (w) {
      var t = line ? line + ' ' + w : w;
      if (x.measureText(t).width <= room) line = t;
      else { if (line) lines.push(line); line = x.measureText(w).width <= room ? w : fit(w); }
    });
    if (line) lines.push(line);
    if (lines.length > 3) { lines = lines.slice(0, 3); lines[2] = fit(lines[2]); }
    x.fillStyle = look.ink;
    lines.forEach(function (l, i) { x.fillText(l, left, y + 30 + size * (i + 1)); });
    x.fillStyle = look.ink3; x.font = '400 22px ' + look.mono;
    x.fillText(code.slice(0, 24), left, H - P - 92); x.fillText(code.slice(24), left, H - P - 62);
    x.fillStyle = look.accent; x.fillRect(left, H - P - 18, 12, 12);
    x.fillStyle = look.ink; x.font = '600 26px ' + look.disp; x.fillText('Pickroute', left + 24, H - P - 6);
    return true;
  }
  /** A file name for that picture from a name a stranger chose: letters and digits only. */
  function fileName(name) {
    var s = String(name).toLowerCase().normalize('NFKD').replace(/[\u0300-\u036f]/g, '').replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 40).replace(/-+$/, '');
    return 'pickroute-crosshair' + (s ? '-' + s : '') + '.png';
  }

  // ------------------------------------------------------------ region names

  // Each game's regions as the app lists them: [id, city, continent], the id the city and its country ("frankfurt-germany"),
  // from Valve's relay lists for CS2, Dota 2 and Deadlock (GetSDRConfig), read once by tools/site-share-regions.mjs: the browser
  // never asks Valve.
  /* regions: tools/site-share-regions.mjs */
  var REGIONS = {"570":[["amsterdam-netherlands","Amsterdam",0],["atlanta-united-states","Atlanta",1],["buenos-aires-argentina","Buenos Aires",2],["chennai-india","Chennai",3],["chicago-united-states","Chicago",1],["dallas-united-states","Dallas",1],["dubai-united-arab-emirates","Dubai",4],["frankfurt-germany","Frankfurt",0],["fujairah-united-arab-emirates","Fujairah",4],["guam-guam","Guam",6],["hong-kong-hong-kong","Hong Kong",3],["johannesburg-south-africa","Johannesburg",5],["lima-peru","Lima",2],["london-united-kingdom","London",0],["los-angeles-united-states","Los Angeles",1],["madrid-spain","Madrid",0],["mumbai-india","Mumbai",3],["paris-france","Paris",0],["santiago-chile","Santiago",2],["sao-paulo-brazil","Sao Paulo",2],["seattle-united-states","Seattle",1],["seoul-south-korea","Seoul",3],["shanghai-china","Shanghai",3],["singapore-singapore","Singapore",3],["sterling-united-states","Sterling",1],["stockholm-sweden","Stockholm",0],["sydney-australia","Sydney",6],["tokyo-japan","Tokyo",3],["vienna-austria","Vienna",0],["warsaw-poland","Warsaw",0]],"730":[["amsterdam-netherlands","Amsterdam",0],["atlanta-united-states","Atlanta",1],["beijing-china","Beijing",3],["buenos-aires-argentina","Buenos Aires",2],["chengdu-china","Chengdu",3],["chennai-india","Chennai",3],["chicago-united-states","Chicago",1],["dallas-united-states","Dallas",1],["dubai-united-arab-emirates","Dubai",4],["frankfurt-germany","Frankfurt",0],["fujairah-united-arab-emirates","Fujairah",4],["guam-guam","Guam",6],["guangzhou-china","Guangzhou",3],["hong-kong-hong-kong","Hong Kong",3],["johannesburg-south-africa","Johannesburg",5],["lima-peru","Lima",2],["london-united-kingdom","London",0],["los-angeles-united-states","Los Angeles",1],["madrid-spain","Madrid",0],["mumbai-india","Mumbai",3],["paris-france","Paris",0],["santiago-chile","Santiago",2],["sao-paulo-brazil","Sao Paulo",2],["seattle-united-states","Seattle",1],["seoul-south-korea","Seoul",3],["shanghai-china","Shanghai",3],["singapore-singapore","Singapore",3],["sterling-united-states","Sterling",1],["stockholm-sweden","Stockholm",0],["sydney-australia","Sydney",6],["tokyo-japan","Tokyo",3],["vienna-austria","Vienna",0],["warsaw-poland","Warsaw",0]],"1422450":[["amsterdam-netherlands","Amsterdam",0],["atlanta-united-states","Atlanta",1],["buenos-aires-argentina","Buenos Aires",2],["chennai-india","Chennai",3],["chicago-united-states","Chicago",1],["dallas-united-states","Dallas",1],["dubai-united-arab-emirates","Dubai",4],["frankfurt-germany","Frankfurt",0],["fujairah-united-arab-emirates","Fujairah",4],["guam-guam","Guam",6],["hong-kong-hong-kong","Hong Kong",3],["johannesburg-south-africa","Johannesburg",5],["lima-peru","Lima",2],["london-united-kingdom","London",0],["los-angeles-united-states","Los Angeles",1],["madrid-spain","Madrid",0],["mumbai-india","Mumbai",3],["paris-france","Paris",0],["santiago-chile","Santiago",2],["sao-paulo-brazil","Sao Paulo",2],["seattle-united-states","Seattle",1],["seoul-south-korea","Seoul",3],["singapore-singapore","Singapore",3],["sterling-united-states","Sterling",1],["stockholm-sweden","Stockholm",0],["sydney-australia","Sydney",6],["tokyo-japan","Tokyo",3],["vienna-austria","Vienna",0],["warsaw-poland","Warsaw",0]]};
  /* /regions */

  /** A region of a preset of a game, as shown: { continent } for a continent a shortcut kept on; { city, id } for a city in the
   *  game's list; { city, id, unknown: true } for an id that isn't, its words turned back into a name ("los-angeles-us" is
   *  Los Angeles); { id, unknown: true } when it has no words to give. */
  function region(id, game) {
    if (id.indexOf('continent:') === 0) return { continent: id.slice(10) };
    var list = REGIONS[game] || [], all = [].concat(REGIONS[730] || [], REGIONS[570] || [], REGIONS[1422450] || []), hit = null, i;
    for (i = 0; i < list.length && !hit; i++) if (list[i][0] === id) hit = list[i];
    if (hit) return { city: hit[1], id: id };
    for (i = 0; i < all.length && !hit; i++) if (all[i][0] === id) hit = all[i];
    if (hit) return { city: hit[1], id: id, unknown: true };
    var words = id.split('-').filter(Boolean);
    if (words.length > 1 && /^[a-z]{2}$/.test(words[words.length - 1])) words.pop();
    if (id.indexOf('-') < 0) return { id: id, unknown: true };
    return { city: words.map(function (w) { return w.charAt(0).toUpperCase() + w.slice(1); }).join(' '), id: id, unknown: true };
  }

  /** What a preset does with its game's list as this page knows it: allowed of all, blocked, and the ids not in the list
   *  (as the app's question before saving: a keep list keeps the cities named and every city of a continent named). */
  function counts(p) {
    var list = REGIONS[p.game] || [], on = 0, unknown = [];
    var keep = p.mode === 'keep', named = {};
    p.ids.forEach(function (id) { named[id] = 1; if (id.indexOf('continent:') !== 0 && !list.some(function (r) { return r[0] === id; })) unknown.push(id); });
    list.forEach(function (r) {
      var hit = named[r[0]] || named['continent:' + CONTINENTS[r[2]]];
      if (keep ? hit : !hit) on++;
    });
    return { allowed: on, total: list.length, blocked: list.length - on, unknown: unknown };
  }

  var api = { read: read, link: link, region: region, counts: counts, drawCard: drawCard, fileName: fileName, decodeXh: decodeXh, encodeXh: encodeXh, toCs2: toCs2, findXh: findXh,
    pixels: pixels, shapes: shapes, draw: draw, CONTINENTS: CONTINENTS, GAMES: GAMES, PAGE: PAGE };
  if (typeof module === 'object' && module.exports) module.exports = api;
  else root.ShareCode = api;
})(this);
