// Dashboard v5: desenha o bloco "Impacto" (impact.js faz as contas). Gráficos em SVG feitos aqui, sem bibliotecas (a CSP só
// deixa 'self'). Colunas começam sempre no zero; uma linha começa acima do zero quando o zero esconde a mudança, e o eixo diz
// onde começa. Cada versão nova é uma linha vertical com o nome; hoje aparece às riscas, "até agora".
import { num, dayPt, openLine, halfHour, RECORD_SKIP_NOTE, tipPlace, statsPart } from './model.js';
import { num1, coverText } from './impact.js';

const $ = (s, r = document) => r.querySelector(s);
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const chip = (d) => (d ? `<span class="chip ${d.dir}">${d.dir === 'up' && !/mais$/.test(d.text) ? '↑ ' : d.dir === 'down' ? '↓ ' : ''}${esc(d.text)}</span>` : '');

/**
 * O topo do eixo: o primeiro de 1, 2, 2,5, 3, 4, 5, 6, 8 ou 10 vezes uma potência de 10 acima do mais alto (29 dá 30, não 50:
 * meio gráfico vazio escondia a subida), nunca abaixo de 4 (com 1 ou 2 cada pessoa parecia um pico).
 */
export function niceTop(m) {
  if (m <= 4) return 4;
  const p = Math.pow(10, Math.floor(Math.log10(m))), f = m / p;
  return [1, 2, 2.5, 3, 4, 5, 6, 8, 10].find((s) => f <= s + 1e-9) * p;
}
/**
 * Onde começa o eixo de uma linha: no zero, a menos que o mais baixo esteja acima de 40% do mais alto (aí o zero achata a
 * mudança). Nunca para colunas: uma coluna cortada engana.
 */
export function lineFloor(vals) {
  const ok = vals.filter((x) => x != null);
  if (!ok.length) return 0;
  const lo = Math.min(...ok), hi = Math.max(...ok);
  if (lo <= 0.4 * hi || hi - lo < 2) return 0;
  const step = niceTop((hi - lo) / 2) / 2;
  return Math.max(0, Math.floor((lo - step / 2) / step) * step);
}

/**
 * 17 Dec.: the room on the left of a chart for the widest number of its axis (11 px tabular figures: 6.3 px a digit, 3.5 px a space
 * or comma), never under 30 px on a phone and 38 px on a PC. With every app, "20 000" was cut on a phone.
 */
export function axisRoom(labels, small) {
  const w = (t) => [...String(t)].reduce((a, c) => a + (/\d/.test(c) ? 6.3 : 3.5), 0);
  return Math.max(small ? 30 : 38, Math.ceil(Math.max(0, ...labels.map(w))) + 7);
}

/**
 * Um gráfico por dia. o = { days, today, stacks: [{ values, cls, label }], line: { values, cls, label }, lineOnly, releases, unit, avgLabel }.
 * 17 Dec.: o.label(i) and o.title(i), the axis' name and the balloon's title of a column that is not a day (a week, a month).
 * stacks são colunas empilhadas (do zero); line uma linha por cima (no mesmo eixo, ou sozinha com lineOnly).
 */
export function dayChart(host, o) {
  const W = Math.max(280, host.clientWidth), small = W < 560, H = o.height || (small ? 180 : 220);
  const R = 6, T = 22, Bm = 30;
  const n = o.days.length, base = H - Bm;
  const stacks = o.stacks || [];
  const tot = o.days.map((_, i) => (stacks.length ? stacks.reduce((a, s) => (s.values[i] == null ? a : (a ?? 0) + s.values[i]), null) : null));
  const lineV = o.line ? o.line.values : [];
  const all = [...tot, ...lineV].filter((x) => x != null);
  if (!all.length) { host.innerHTML = '<p class="none">Ainda sem dias medidos.</p>'; return; }
  const lo = o.lineOnly ? lineFloor(lineV) : 0;
  const top = lo ? lo + niceTop(Math.max(...all) - lo) : niceTop(Math.max(...all));
  const ticks = [lo, lo + (top - lo) / 2, top];
  const fmt = (v) => (Number.isInteger(v) ? num(v) : num1(v));
  const L = axisRoom(ticks.map(fmt), small);
  const slot = (W - L - R) / n, bw = Math.max(2, Math.min(16, slot - 2));
  const X = (i) => L + i * slot + (slot - bw) / 2, CX = (i) => L + i * slot + slot / 2;
  const Y = (v) => T + (1 - (v - lo) / (top - lo)) * (base - T);
  let svg = ticks.map((g) => `<line class="gl" x1="${L}" x2="${W - R}" y1="${Y(g).toFixed(1)}" y2="${Y(g).toFixed(1)}"/><text class="yl" x="${L - 6}" y="${(Y(g) + 4).toFixed(1)}">${fmt(g)}</text>`).join('');
  if (lo) svg += `<path class="brk" d="M${L - 4},${base - 3}l4,-4l4,4" /><text class="yl0" x="${L + 4}" y="${base - 6}">o eixo começa em ${fmt(lo)}</text>`;
  // as versões: uma linha vertical e o nome em cima
  // the names from the newest back, each only with room beside the one on its right (the rest say it in the tooltip)
  // and a line only 8 px or more from the one drawn to its right (on a phone, close versions are one line; all are in the tooltip)
  // 17 Dec.: versions whose names would run into each other are one marker on the newest, "3 versões" (groupReleases); the
  // balloon of that day gives each one with its day
  const groups = groupReleases(o.releases || [], CX, RELEASE_GAP);
  let room = Infinity, lastLine = Infinity;
  for (const r of [...groups].reverse()) {
    const cx = CX(r.i), x = cx.toFixed(1), wText = 6.2 * r.label.length + 8;
    if (lastLine - cx < 8) continue;
    lastLine = cx;
    const anchor = cx + wText / 2 > W - R ? 'end' : cx - wText / 2 < L ? 'start' : 'middle';
    const right = anchor === 'end' ? cx : anchor === 'start' ? cx + wText : cx + wText / 2, left = right - wText;
    svg += `<line class="rl" x1="${x}" x2="${x}" y1="${T - 6}" y2="${base}"/>`;
    if (right <= room) { svg += `<text class="rt" x="${x}" y="${T - 9}" text-anchor="${anchor}">${esc(r.label)}</text>`; room = left; }
  }
  // 17 Dec.: o.bands, days on another base, shaded behind the columns (the cut is seen), and o.marks, a tick under the axis where a
  // count began (the balloon of that day says which)
  for (const b of o.bands || []) svg = `<rect class="band ${b.cls || ''}" x="${(L + b.from * slot).toFixed(1)}" y="${T}" width="${((b.to - b.from + 1) * slot).toFixed(1)}" height="${base - T}"/>` + svg;
  for (const m of o.marks || []) svg += `<path class="mk" d="M${(L + m.i * slot).toFixed(1)},${base - 4}v10"/>`;
  // colunas empilhadas, hoje às riscas
  for (let i = 0; i < n; i++) {
    let acc = 0;
    for (const s of stacks) {
      const v = s.values[i]; if (!v) continue;
      const y0 = Y(acc), y1 = Y(acc + v); acc += v;
      svg += `<rect class="bar ${s.cls}${i === o.today ? ' today' : ''}" x="${X(i).toFixed(1)}" y="${y1.toFixed(1)}" width="${bw.toFixed(1)}" height="${Math.max(0.5, y0 - y1).toFixed(1)}" rx="1.5"/>`;
    }
  }
  if (o.line) {
    let d = '', pen = false, lastI = -1;
    lineV.forEach((v, i) => { if (v == null) { pen = false; return; } d += `${pen ? 'L' : 'M'}${CX(i).toFixed(1)},${Y(v).toFixed(1)}`; pen = true; lastI = i; });
    svg += `<path class="ln ${o.line.cls || ''}" d="${d}"/>`;
    if (lastI >= 0) svg += `<circle class="ln-end ${o.line.cls || ''}" cx="${CX(lastI).toFixed(1)}" cy="${Y(lineV[lastI]).toFixed(1)}" r="3.5"/>`;
  }
  svg += `<line class="base" x1="${L}" x2="${W - R}" y1="${base}" y2="${base}"/>`;
  const xi = [0, Math.round((n - 1) / 2), n - 1];
  svg += xi.map((i, k) => `<text class="xl" x="${(k === 0 ? L : k === 2 ? W - R : CX(i)).toFixed(1)}" y="${H - 8}" text-anchor="${k === 0 ? 'start' : k === 2 ? 'end' : 'middle'}">${o.label ? esc(o.label(i)) : i === o.today ? 'hoje' : dayPt(o.days[i])}</text>`).join('');
  // 17 Dec.: the whole column of a day before the new ones were counted is striped (both kinds in one), so it never reads as today
  const defs = stacks.some((s) => s.cls === 's-all') ? '<defs><pattern id="ip-hatch" width="4" height="4" patternUnits="userSpaceOnUse" patternTransform="rotate(45)"><rect class="hb" width="4" height="4"/><rect class="hf" width="2" height="4"/></pattern></defs>' : '';
  host.innerHTML = `<svg class="ich" viewBox="0 0 ${W} ${H}" width="${W}" height="${H}" role="img" aria-label="${esc(o.aria || '')}">${defs}${svg}
    <line class="cross" x1="0" x2="0" y1="${T}" y2="${base}" visibility="hidden"/><rect class="hit" x="${L}" y="0" width="${W - L - R}" height="${H}"/></svg>`;
  // o balão: o dia, cada valor com o nome, a versão que saiu nesse dia
  const el = $('svg', host), cross = $('.cross', el), tip = $('#tip');
  const show = (ev) => {
    const r = el.getBoundingClientRect(), px = ((ev.clientX - r.left) / r.width) * W;
    const i = Math.max(0, Math.min(n - 1, Math.floor((px - L) / slot)));
    cross.setAttribute('x1', CX(i)); cross.setAttribute('x2', CX(i)); cross.setAttribute('visibility', 'visible');
    // o.total: the stacks' sum first, under its own name (the open apps: total, then with and without stats)
    // o.total may be a function of the day (null: no total row); o.hideNull leaves out the stacks with nothing that day; o.note(i) a line
    const totalLabel = typeof o.total === 'function' ? o.total(i) : o.total;
    const parts = stacks.filter((s) => !o.hideNull || s.values[i] != null).map((s) => [s.label, s.values[i]]);
    const rows = [...(totalLabel ? [[totalLabel, tot[i]]] : []), ...parts, ...(o.line && !(o.hideNull && lineV[i] == null) ? [[o.line.label, lineV[i]]] : [])];
    const own = groups.find((g) => g.i === i), here = (o.releases || []).filter((x) => x.i === i).flatMap(relList);
    const rel = [...(o.note && o.note(i) ? [o.note(i)] : []), ...(own ? [releaseNote(own.list)] : here.length ? [releaseNote(here)] : [])];
    tip.innerHTML = `<div class="t-d">${o.title ? esc(o.title(i)) : i === o.today ? 'Hoje, até agora' : dayPt(o.days[i])}</div>${rows.map(([l, v]) => `<div class="t-v">${esc(l)}: <b>${v == null ? 'sem dados' : fmt(Math.round(v * 10) / 10)}</b></div>`).join('')}${rel.length ? `<div class="t-m">${esc(rel.join(' · '))}</div>` : ''}`;
    tip.hidden = false;
    const tx = r.left + (CX(i) / W) * r.width, tw = tip.offsetWidth;
    // Always whole inside the visible window (model.js tipPlace): to the left near the right edge, never smaller
    const at = tipPlace({ x: tx, y: r.top + 8, w: tw, h: tip.offsetHeight, vw: document.documentElement.clientWidth, vh: document.documentElement.clientHeight, sx: scrollX, sy: scrollY });
    tip.style.left = `${at.left}px`; tip.style.top = `${at.top}px`;
  };
  const hide = () => { cross.setAttribute('visibility', 'hidden'); tip.hidden = true; };
  const hit = $('.hit', el);
  hit.addEventListener('pointermove', show); hit.addEventListener('pointerdown', show); hit.addEventListener('pointerleave', (e) => { if (e.pointerType !== 'touch') hide(); });
}

const UNIT = { week: ['semana', 'da semana', 'semana atual, até agora', 'semana atual'], month: ['mês', 'do mês', 'mês atual, até agora', 'mês atual'] };
/** 17 Dec.: a legenda com uma barra por semana ou mês: as mesmas bases com os seus dias, sem a média de 7 dias (cada barra já é uma média). */
function periodLegend(P) {
  const [, of, cur, curShort] = UNIT[P.unit];
  const days = peopleLegend({ ...P, unit: null }).filter(([c]) => c !== 'k-avg' && c !== 'k-today' && c !== 'k-unit');
  void of;
  return [...days, ['k-today', cur, curShort], ['k-unit', 'cada app conta uma vez por dia, também aberta na bandeja']];
}

// The least room between two version markers before they are one (a version's name is about 40 px wide)
export const RELEASE_GAP = 44;
const relList = (r) => r.list || String(r.label).split(' e ').map((v) => ({ v, date: r.date }));
/**
 * 17 Dec.: the version markers of a chart, those closer than <gap> px to the one before (cx(i): the middle of column i) made one,
 * on the newest. [{ i, first, list: [{ v, date }], label }]: label the version, or "N versões" for more than one.
 */
export function groupReleases(releases, cx, gap) {
  const out = [];
  for (const r of [...releases].filter((x) => x.i >= 0).sort((a, b) => a.i - b.i)) {
    const last = out.at(-1);
    if (last && (r.i === last.i || cx(r.i) - cx(last.i) < gap)) { last.list.push(...relList(r)); last.i = r.i; } else out.push({ i: r.i, first: r.i, list: [...relList(r)] });
  }
  return out.map((c) => ({ ...c, label: c.list.length > 1 ? `${c.list.length} versões` : c.list[0].v }));
}
/** O balão das versões: "Saiu a 1.2.4 (17 dez.)" ou "Saíram 3 versões: 1.2.2 (10 dez.), 1.2.3 (13 dez.) e 1.2.4 (17 dez.)". */
export function releaseNote(list) {
  const t = (x) => `${x.v} (${dayPt(x.date)})`;
  return list.length === 1 ? `Saiu a ${t(list[0])}` : `Saíram ${list.length} versões: ${list.slice(0, -1).map(t).join(', ')} e ${t(list.at(-1))}`;
}
/** 17 Dec.: o que é uma barra do gráfico de todas as apps, sempre à vista por cima dele (também no telemóvel). */
export function barNote(P) {
  return P.unit === 'week' ? 'Cada barra é a média por dia da semana' : P.unit === 'month' ? 'Cada barra é a média por dia do mês' : 'Cada barra é um dia; a linha é a média dos últimos 7 dias';
}
/** 17 Dec.: o título do gráfico das pessoas diferentes em 7 dias diz os seus dias (o de cima pode mostrar anos). */
export function weekTitle(days) {
  return `Pessoas diferentes com estatísticas nos 7 dias até cada dia (de ${dayPt(days[0])} a hoje)`;
}

/** A legenda do gráfico por dia: só as bases que aparecem nos dias mostrados, cada uma com o dia em que mudou. */
export function peopleLegend(P) {
  if (P.unit) return periodLegend(P);
  if (!P.all) return [['k-back', 'voltaram'], ['k-new', 'novas'], ['k-avg', 'média de 7 dias'], ['k-rel', 'versão nova'], ['k-today', 'hoje, até agora']];
  // in the order of the days (oldest base first); [cls, text, shorter text for a phone]
  // the first day of a base is said only when the base before it is in the days shown too (else it is only where the window begins)
  const totalTo = P.has.stats ? (P.firstFrom ? `${dayPt(P.checksFrom)} a ${dayPt(prevDay(P.firstFrom))}` : `desde ${dayPt(P.checksFrom)}`) : P.firstFrom ? `até ${dayPt(prevDay(P.firstFrom))}` : '';
  return [...(P.has.stats ? [['k-stats', `só com estatísticas (até ${dayPt(prevDay(P.checksFrom))})`]] : []),
    ...(P.has.total ? [['k-all', `todas, sem separar novas e que voltam${totalTo ? ` (${totalTo})` : ''}`, `todas, sem separar${totalTo ? ` (${totalTo})` : ''}`]] : []),
    ...(P.has.split ? [['k-back', 'voltaram'], ['k-new', 'novas']] : []),
    ['k-avg', 'média de 7 dias', 'média 7 dias'], ['k-rel', 'versão nova', 'versão'], ['k-today', 'hoje, até agora', 'hoje'],
    // the unit: a signal with no ID per install and day, so apps, not people
    ['k-unit', 'cada app conta uma vez por dia, também aberta na bandeja']];
}
const prevDay = (d) => new Date(Date.parse(d + 'T00:00:00Z') - 864e5).toISOString().slice(0, 10);
const legend = (items) => `<p class="ilg">${items.map(([cls, t, short]) => `<span${cls === 'k-unit' ? ' class="lg-u"' : ''}>${cls === 'k-unit' ? '' : `<i class="${cls}"></i>`}${short ? `<span class="lg-l">${esc(t)}</span><span class="lg-s">${esc(short)}</span>` : esc(t)}</span>`).join('')}</p>`;
const shareRow = (x) => `<div class="br"><span class="br-l">${esc(x.name)}</span><span class="br-t"><i style="width:${Math.max(1.5, x.pct).toFixed(1)}%"></i></span><span class="br-n">${num(x.n)}<span class="br-p"> · ${x.pct}%</span></span></div>`;

/**
 * A peak as "<b>4</b> apps abertas (16 dez., às 20h)": the day and the Lisbon hour it began ("à 1h", "às 0h": "(1h)" read as one
 * hour long). 17 Dec.: today's peak (noDay) says its hour too, "(às 20h)", as the record beside it does; no hour, nothing in brackets.
 */
export function peakText(p, what) {
  if (!p) return '<span class="na">sem dados</span>';
  const when = [p.date ? (p.today ? 'hoje' : dayPt(p.date)) : null, (p.date || p.noDay) && p.hour != null ? `${p.hour === 1 ? 'à' : 'às'} ${p.hour}h` : null].filter(Boolean).join(', ');
  return `<b>${num(p.n)}</b> ${what}${when ? ` <span class="dim">(${when})</span>` : ''}`;
}

/** O bloco inteiro dentro de el. X = buildImpact(...) ou null. */
export function renderImpact(el, X) {
  if (!X) { el.hidden = true; return; }
  el.hidden = false;
  const N = X.now;
  const peak = peakText;
  // 17 Dec.: the open apps first: they arrive with no ID, also while the reports with stats are late (then no part with stats)
  const nowBlock = N.open != null ? `<div class="in-n"><span class="dot${N.open > 0 ? ' on' : ''}" aria-hidden="true"></span>${num(N.open)}</div><div class="in-t">${esc(openLine(N.open, N.n))}</div>
        ${N.n ? `<ul class="in-l"><li>com o CS2 aberto: <b>${esc(N.game.text)}</b></li><li>com a proteção ligada: <b>${esc(N.prot.text)}</b></li></ul>` : ''}
        ${N.openAt ? `<p class="in-w">${N.open === 1 ? 'app aberta' : 'apps abertas'} na meia hora das ${esc(halfHour(N.openAt))}: sinais sem ID, também dos teus PCs com a 1.2.3 ou mais antiga${N.n ? '; o CS2 e a proteção só das com estatísticas' : ''}</p>` : ''}`
    : N.stale ? '<div class="in-n">—</div><div class="in-t">sem dados novos da app: o "agora" volta quando voltarem</div>'
    : N.n == null ? '<div class="in-n">—</div><div class="in-t">sem sinal ao vivo</div>'
      : `<div class="in-n"><span class="dot${N.n > 0 ? ' on' : ''}" aria-hidden="true"></span>${num(N.n)}</div><div class="in-t">${N.n === 1 ? 'pessoa com a app aberta agora' : 'pessoas com a app aberta agora'}</div>
        ${N.n ? `<ul class="in-l"><li>com o CS2 aberto: <b>${esc(N.game.text)}</b></li><li>com a proteção ligada: <b>${esc(N.prot.text)}</b></li></ul>` : ''}`;
  el.innerHTML = `<div class="ih"><h2>Impacto</h2>${X.verdict ? `<p class="iv">${esc(X.verdict)}</p>` : ''}<p class="lead">Quantas pessoas usam a app, contadas por instalação (uma pessoa com dois PCs conta duas), sem os teus PCs. Os números de pessoas contam só quem envia estatísticas. Agora, os picos e as apps usadas por dia contam todas as apps, também as que não enviam. Hoje ainda vai a meio e fica fora das médias.</p></div>
    <div class="igrid">
      <div class="icard inow">${nowBlock}
        <div class="in-p"><div>Pico de hoje: ${peak(N.peakToday && { ...N.peakToday, date: null, noDay: true }, N.peakToday && N.peakToday.n === 1 ? 'app aberta' : 'apps abertas')}${N.peakToday ? `<span class="in-ps">${esc(statsPart(N.peakToday.stats))}</span>` : ''}</div>
          <div>Recorde: ${peak(N.peakEver, N.peakEver && N.peakEver.n === 1 ? 'app aberta' : 'apps abertas')} <span class="dim">· ${esc(RECORD_SKIP_NOTE)}</span></div>
          ${N.bestDay ? `<div>Dia com mais pessoas com estatísticas: <b>${num(N.bestDay.n)}</b> <span class="dim">(${dayPt(N.bestDay.day)})</span></div>` : ''}</div>
        <p class="ich-h">Máximo diário de apps abertas</p><div class="plotbox ip-peaks"></div>
        ${legend([['k-peak', 'com estatísticas'], ['k-peak-o', 'sem estatísticas']])}</div>
      <div class="icard iact"><p class="ich-h ia-h">Só com estatísticas (quem as envia)</p><div class="ia-row">${X.active.map((a) => `<div class="ia"><span class="ia-l">${esc(a.label)}</span><span class="ia-n">${a.fmt(a.value)}</span>
          <span class="ia-d">${chip(a.delta)}<span class="ia-p">${esc(a.prevText)}</span></span><span class="ia-s">${esc(a.sub)}</span></div>`).join('')}</div>
        ${X.stick ? `<p class="note">${esc(X.stick)}</p>` : ''}
        <p class="ich-h">${X.people.unit ? `Apps usadas por dia, com e sem estatísticas: a média de cada ${UNIT[X.people.unit][0]}, as que voltam e as novas` : X.people.all ? 'Apps usadas por dia, com e sem estatísticas: as que voltam e as novas, com a média de 7 dias' : 'Pessoas com estatísticas por dia: as que voltam e as novas, com a média de 7 dias'}</p><p class="ich-d">${esc(barNote(X.people))}</p><div class="plotbox ip-people"></div>
        ${legend(peopleLegend(X.people))}
        <p class="ich-h">${esc(weekTitle(X.weekly.days))}</p><div class="plotbox ip-week"></div></div>
    </div>
    <div class="igrid i2">
      <div class="icard"><h3 class="grp">Novas e as que voltam</h3><p class="lead">Das ${num(X.newRet.of)} pessoas com estatísticas de ${dayPt(X.newRet.from)} a ${dayPt(X.newRet.to)}</p>
        <div class="bars">${X.newRet.fresh ? shareRow({ name: 'Novas', ...X.newRet.fresh }) : ''}${X.newRet.back ? shareRow({ name: 'Voltaram', ...X.newRet.back }) : ''}</div>
        <h3 class="grp gsp">Voltam?</h3>
        <div class="ret">${X.retention.map((r) => `<div class="rt-c"><span class="ps-n">${r.s ? (r.s.of >= 10 ? `${r.s.pct}%` : `${num(r.s.n)} de ${num(r.s.of)}`) : '—'}</span><span class="ps-l">${esc(r.label)}</span>
          <span class="ps-s">${r.s ? (r.s.of >= 10 ? `${num(r.s.n)} de ${num(r.s.of)} · ` : '') + esc(r.note) : esc(r.empty)}</span></div>`).join('')}</div></div>
      <div class="icard"><h3 class="grp">Downloads e estrelas</h3><p class="lead">${X.github.dl7 != null ? `<b>${num(X.github.dl7)}</b> downloads nos 7 dias completos ${chip(X.github.dlDelta)}` : 'Sem downloads por dia ainda'}${X.github.starsNow != null ? ` · <b>${num(X.github.starsNow)}</b> estrelas${X.github.stars7 ? ` (${X.github.stars7 > 0 ? '+' : ''}${num(X.github.stars7)} esta semana)` : ''}` : ''}</p>
        <p class="ich-h">Downloads da app por dia${X.github.exeTotal != null ? ` (${num(X.github.exeTotal)} desde o início)` : ''}</p><div class="plotbox ip-dl"></div>
        <p class="ich-h">Estrelas no GitHub, o total</p><div class="plotbox ip-stars"></div></div>
    </div>
    <div class="igrid i2">
      <div class="icard"><h3 class="grp">Versões em uso</h3><p class="lead">As ${num(X.versions.of)} pessoas com estatísticas de ${dayPt(X.versions.from)} a ${dayPt(X.versions.to)}, cada uma pela versão mais recente que usou</p>
        <div class="bars">${X.versions.list.map(shareRow).join('') || '<p class="none">Ninguém nestes dias.</p>'}</div></div>
      <div class="icard"><h3 class="grp">Países de quem usa</h3><p class="lead">As ${num(X.countries.of)} pessoas com estatísticas de ${dayPt(X.countries.from)} a ${dayPt(X.countries.to)}, em ${num(X.countries.n)} ${X.countries.n === 1 ? 'país' : 'países'}</p>
        <div class="bars">${X.countries.list.map(shareRow).join('') || '<p class="none">Ninguém nestes dias.</p>'}</div></div>
    </div>`;
  drawImpactCharts(el, X);
}

/** Os gráficos (outra vez ao mudar a largura). */
export function drawImpactCharts(el, X) {
  if (!X) return;
  const P = X.people, G = X.github;
  const pk = X.now.peakDays;
  const box = (c) => $(c, el);
  if (box('.ip-peaks')) {
    // 16 Dec.: every app open, the part with stats at the bottom and the rest (no stats) on top
    if (pk.length) dayChart(box('.ip-peaks'), { days: pk.map((d) => d.date), today: pk.length - 1, height: 150, aria: 'Máximo diário de apps abertas, com e sem estatísticas, 14 dias', total: 'Apps abertas',
      stacks: [{ values: pk.map((d) => (d.v == null ? null : Math.min(d.stats || 0, d.v))), cls: 's-peak', label: 'Com estatísticas' },
        { values: pk.map((d) => (d.v == null ? null : d.v - Math.min(d.stats || 0, d.v))), cls: 's-peak-o', label: 'Sem estatísticas' }] });
    else box('.ip-peaks').innerHTML = '<p class="none">Sem amostras do sinal ao vivo.</p>';
  }
  if (P.unit) {
    // 17 Dec.: more than DAYS_MAX days kept: one bar a week or a month, each the average of apps per day, its days said in the balloon
    const what = P.unit === 'month' ? 'mês' : 'semana';
    dayChart(box('.ip-people'), { days: P.days, today: P.today, releases: P.releases, aria: `Apps usadas por dia, com e sem estatísticas, média de cada ${what}`, hideNull: true,
      label: (i) => P.labels[i], title: (i) => P.titles[i] + (i === P.today ? ', até agora' : ''),
      total: (i) => (P.basis[i] === 'split' ? 'Apps usadas por dia' : null), note: (i) => coverText(P.cover[i], P.unit),
      bands: P.bands, marks: P.marks,
      stacks: [{ values: P.returning, cls: 's-back', label: 'Voltaram, por dia' }, { values: P.fresh, cls: 's-new', label: 'Novas, por dia' }, { values: P.total, cls: 's-all', label: 'Apps usadas por dia' },
        { values: P.stats, cls: 's-stats', label: 'Só com estatísticas, por dia' }] });
  } else if (P.all) {
    // 17 Dec.: every app used, with stats or not; one base a day (the split, the whole column before the new ones were counted, or
    // only those with stats before the update checks were), said in the tooltip
    dayChart(box('.ip-people'), { days: P.days, today: P.today, releases: P.releases, aria: 'Apps usadas por dia, com e sem estatísticas, as que voltam e as novas', hideNull: true,
      total: (i) => (P.basis[i] === 'split' ? 'Apps usadas' : null),
      // a count's first day only when it began inside the days shown (marks), not where the days shown begin
      note: (i) => (P.marks.some((m) => m.i === i) && P.days[i] === P.checksFrom ? 'Início da contagem sem estatísticas' : P.marks.some((m) => m.i === i) && P.days[i] === P.firstFrom ? 'Início da contagem das novas'
        : P.basis[i] === 'total' ? 'Todas, sem separar novas e que voltam' : P.basis[i] === 'stats' ? 'Só quem envia estatísticas' : null),
      bands: P.bands, marks: P.marks,
      stacks: [{ values: P.returning, cls: 's-back', label: 'Voltaram' }, { values: P.fresh, cls: 's-new', label: 'Novas' }, { values: P.total, cls: 's-all', label: 'Apps usadas' },
        { values: P.stats, cls: 's-stats', label: 'Só com estatísticas' }], line: { values: P.avg, cls: 'l-avg', label: 'Média de 7 dias' } });
  } else dayChart(box('.ip-people'), { days: P.days, today: P.today, releases: P.releases, aria: 'Pessoas por dia, as que voltam e as novas',
    stacks: [{ values: P.returning, cls: 's-back', label: 'Voltaram' }, { values: P.fresh, cls: 's-new', label: 'Novas' }], line: { values: P.avg, cls: 'l-avg', label: 'Média de 7 dias' } });
  dayChart(box('.ip-week'), { days: X.weekly.days, today: X.weekly.today, releases: X.weekly.releases, lineOnly: true, height: 170, aria: 'Pessoas diferentes nos 7 dias até cada dia',
    line: { values: X.weekly.values, cls: 'l-week', label: 'Pessoas diferentes em 7 dias' } });
  dayChart(box('.ip-dl'), { days: G.days, today: G.today, releases: G.releases, height: 160, aria: 'Downloads da app por dia', stacks: [{ values: G.downloads, cls: 's-dl', label: 'Downloads' }] });
  dayChart(box('.ip-stars'), { days: G.days, today: G.today, releases: G.releases, lineOnly: true, height: 140, aria: 'Estrelas no GitHub', line: { values: G.stars, cls: 'l-stars', label: 'Estrelas' } });
}
