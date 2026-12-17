// Dashboard v5: desenha a página principal a partir do model.js. Três pedidos (/api/brief, /api/github, /api/live),
// o ao vivo outra vez a cada minuto e o resto a cada 5. Gráficos em SVG feitos aqui (sem bibliotecas: a CSP só deixa 'self').
// Os números contam até ao valor ao aparecer (menos com "reduzir movimento"). Nada de jargão: o detalhe está em /data.
import { buildHome, num, dayPt, NO_REF, hm, halfHour, dayOf, releaseAlert, openAll, openLine, tipPlace, statsPart } from './model.js';
import { buildImpact, num1 } from './impact.js';
import { renderImpact, drawImpactCharts } from './impact-view.js';
import { sentHtml } from './sent.js';

const $ = (s, r = document) => r.querySelector(s);
const $$ = (s, r = document) => [...r.querySelectorAll(s)];
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const REDUCE = matchMedia('(prefers-reduced-motion: reduce)').matches;
const store = { get: (k) => { try { return localStorage.getItem('v5.' + k); } catch { return null; } }, set: (k, v) => { try { localStorage.setItem('v5.' + k, v); } catch { /* sem armazenamento */ } } };

let H = null;
// The Impact block: what it is made from (the four answers) and what buildImpact made of them
let IM = null, IX = null;
let metric = store.get('metric') || 'active';
let first = true;

const get = async (u) => {
  const r = await fetch(u, { credentials: 'same-origin', cache: 'no-store' });
  if (!r.ok) throw new Error(`${u} respondeu ${r.status}`);
  return r.json();
};

// ------------------------------------------------ números que contam até ao valor
function countTo(el, to) {
  if (to == null) { el.textContent = '—'; el._v = null; return; }
  const from = el._v ?? 0;
  el._v = to;
  // An average keeps its decimal (8,6), a count stays whole
  const f = Number.isInteger(to) ? num : num1;
  if (REDUCE || from === to) { el.textContent = f(to); return; }
  const t0 = performance.now(), dur = first ? 1100 : 500;
  const step = (t) => {
    const k = Math.min(1, (t - t0) / dur), e = 1 - Math.pow(1 - k, 4);
    el.textContent = f(from + (to - from) * e);
    if (k < 1) requestAnimationFrame(step);
  };
  requestAnimationFrame(step);
}
const counters = (root) => { for (const el of $$('[data-count]', root)) countTo(el, el.dataset.count === '' ? null : +el.dataset.count); };
const unit = (t, n) => (t.unit ? t.unit[n === 1 ? 0 : 1] : '');
const chip = (d) => (d ? `<span class="chip ${d.dir}">${d.dir === 'up' && !/mais$/.test(d.text) ? '↑ ' : d.dir === 'down' ? '↓ ' : ''}${esc(d.text)}</span>` : '');

/** Arredonda o topo do eixo para 1, 2, 2,5 ou 5 vezes uma potência de 10; nunca abaixo de 10 (com 1 ou 2, cada um parecia um pico). */
function niceMax(m) {
  if (m <= 10) return 10;
  const p = Math.pow(10, Math.floor(Math.log10(m))), f = m / p;
  return (f <= 1 ? 1 : f <= 2 ? 2 : f <= 2.5 ? 2.5 : f <= 5 ? 5 : 10) * p;
}
/** Coluna com 4 px arredondados em cima e quadrada na base. */
function barPath(x, y, w, base) {
  const h = base - y; if (h <= 0.5) return '';
  const r = Math.min(4, w / 2, h);
  return `M${x.toFixed(1)},${base}V${(y + r).toFixed(1)}Q${x.toFixed(1)},${y.toFixed(1)} ${(x + r).toFixed(1)},${y.toFixed(1)}H${(x + w - r).toFixed(1)}Q${(x + w).toFixed(1)},${y.toFixed(1)} ${(x + w).toFixed(1)},${(y + r).toFixed(1)}V${base}Z`;
}

// ------------------------------------------------ o gráfico: uma coluna por dia (as estrelas, que são um total, numa linha)
function drawChart(host, tile, markers) {
  const W = Math.max(280, host.clientWidth), small = W < 560, Hh = small ? 190 : 250;
  const L = small ? 28 : 36, R = 4, T = 10, Bm = 34;
  const pts = tile.series, n = pts.length;
  const vals = pts.map((p) => p.v);
  const ok = vals.filter((x) => x != null);
  if (!n || !ok.length) { host.innerHTML = `<p class="none">${tile.id === 'downloads' ? 'O GitHub ainda não deu os downloads por dia (chegam com o retrato diário).' : 'Ainda não há dias com este número.'}</p>`; return; }
  const top = niceMax(Math.max(0, ...ok));
  const base = Hh - Bm;
  const slot = (W - L - R) / n, bw = Math.max(2, Math.min(24, slot - 2));
  const X = (i) => L + i * slot + (slot - bw) / 2, CX = (i) => X(i) + bw / 2;
  const Y = (v) => T + (1 - v / top) * (base - T);
  const grid = [0, top / 2, top].map((g) => `<line class="gl" x1="${L}" x2="${W - R}" y1="${Y(g).toFixed(1)}" y2="${Y(g).toFixed(1)}"/><text class="yl" x="${L - 8}" y="${(Y(g) + 4).toFixed(1)}">${num(g)}</text>`).join('');
  let marks = '';
  // Pessoas por dia: each bar is everyone, with the part that sends stats at the bottom in the strong colour
  const st = tile.stack ? tile.stack.map((p) => p.v) : null;
  const low = (i, v) => { const y = Y(Math.min(v, vals[i] ?? v)); return base - y <= 0.5 ? '' : `M${X(i).toFixed(1)},${base}V${y.toFixed(1)}H${(X(i) + bw).toFixed(1)}V${base}Z`; };
  if (st) marks = vals.map((v, i) => (v ? `<path class="bar b-all" data-i="${i}" d="${barPath(X(i), Y(v), bw, base)}"/>${st[i] ? `<path class="bar b-stats" data-i="${i}" d="${low(i, st[i])}"/>` : ''}` : '')).join('');
  else if (tile.cumulative) {
    let d = '', area = '', s = null, pen = false;
    vals.forEach((v, i) => { if (v == null) { pen = false; return; } d += `${pen ? 'L' : 'M'}${CX(i).toFixed(1)},${Y(v).toFixed(1)}`; if (s == null) s = i; pen = true; });
    const e = vals.reduce((a, v, i) => (v != null ? i : a), -1);
    if (s != null && e > s) area = `${d}L${CX(e).toFixed(1)},${base}L${CX(s).toFixed(1)},${base}Z`;
    marks = `<path class="area" d="${area}"/><path class="line" d="${d}"/>${e >= 0 ? `<circle class="end" cx="${CX(e).toFixed(1)}" cy="${Y(vals[e]).toFixed(1)}" r="4"/>` : ''}`;
  } else marks = vals.map((v, i) => (v ? `<path class="bar" data-i="${i}" d="${barPath(X(i), Y(v), bw, base)}"/>` : '')).join('');
  const xi = [0, Math.round((n - 1) / 2), n - 1];
  const xl = xi.map((i, k) => `<text class="xl" x="${(k === 0 ? X(i) : k === 2 ? X(i) + bw : CX(i)).toFixed(1)}" y="${Hh - 6}" text-anchor="${k === 0 ? 'start' : k === 2 ? 'end' : 'middle'}">${dayPt(pts[i].date)}</text>`).join('');
  const mk = [...new Set(markers.map((m) => m.date))].map((d) => { const i = pts.findIndex((p) => p.date === d); return i < 0 ? '' : `<circle class="mk" cx="${CX(i).toFixed(1)}" cy="${base + 8}" r="3.5"/>`; }).join('');
  host.innerHTML = `<svg class="big" viewBox="0 0 ${W} ${Hh}" width="${W}" height="${Hh}" role="img" aria-label="${esc(tile.what)}, últimos ${n} dias">
    <defs><linearGradient id="fade" x1="0" x2="0" y1="0" y2="1"><stop offset="0" stop-color="var(--acc)" stop-opacity=".22"/><stop offset="1" stop-color="var(--acc)" stop-opacity="0"/></linearGradient></defs>
    ${grid}<g class="plot">${marks}</g><line class="base" x1="${L}" x2="${W - R}" y1="${base}" y2="${base}"/>${mk}${xl}
    <line class="cross" x1="0" x2="0" y1="${T}" y2="${base}" visibility="hidden"/><rect class="hit" x="${L}" y="0" width="${W - L - R}" height="${Hh}"/></svg>`;
  const svg = $('svg', host), cross = $('.cross', svg), tip = $('#tip');
  if (!REDUCE) { const g = $('.plot', svg); g.classList.add('draw'); requestAnimationFrame(() => requestAnimationFrame(() => g.classList.remove('draw'))); }
  const show = (ev) => {
    const r = svg.getBoundingClientRect(), px = ((ev.clientX - r.left) / r.width) * W;
    const i = Math.max(0, Math.min(n - 1, Math.floor((px - L) / slot)));
    const p = pts[i];
    cross.setAttribute('x1', CX(i)); cross.setAttribute('x2', CX(i)); cross.setAttribute('visibility', 'visible');
    for (const b of $$('.bar', svg)) b.classList.toggle('on', +b.dataset.i === i);
    svg.classList.add('hovering');
    const m = markers.filter((x) => x.date === p.date).map((x) => x.label);
    const sp = st && p.v != null && st[i] != null ? `<div class="t-m">${num(st[i])} com estatísticas · ${num(Math.max(0, p.v - st[i]))} sem</div>` : '';
    tip.innerHTML = `<div class="t-d">${dayPt(p.date)}</div><div class="t-v">${p.v == null ? 'sem dados' : `<b>${num(p.v)}</b> ${esc(unit(tile, p.v))}`}</div>${sp}${m.length ? `<div class="t-m">${esc(m.join(' · '))}</div>` : ''}`;
    tip.hidden = false;
    const tx = r.left + (CX(i) / W) * r.width, tw = tip.offsetWidth;
    const at = tipPlace({ x: tx, y: r.top + ((p.v != null ? Y(p.v) : base) / Hh) * r.height - 12, w: tw, h: tip.offsetHeight, vw: document.documentElement.clientWidth, vh: document.documentElement.clientHeight, sx: scrollX, sy: scrollY });
    tip.style.left = `${at.left}px`; tip.style.top = `${at.top}px`;
  };
  const hide = () => { cross.setAttribute('visibility', 'hidden'); svg.classList.remove('hovering'); for (const b of $$('.bar', svg)) b.classList.remove('on'); tip.hidden = true; };
  const hit = $('.hit', svg);
  hit.addEventListener('pointermove', show); hit.addEventListener('pointerdown', show); hit.addEventListener('pointerleave', (e) => { if (e.pointerType !== 'touch') hide(); });
  // No telemóvel o balão fica até tocar noutro sítio (o dedo a sair do ecrã também é um pointerleave)
  host._hide = hide;
}

// ------------------------------------------------ blocos
function nowHtml() {
  const v = H.live;
  if (v.stale) return `<div class="now-n"><span class="dot" aria-hidden="true"></span><span class="nn">—</span></div><div class="now-t">a usar agora</div><div class="now-s">${esc(v.staleText)}</div>`;
  // 14 Dec.: the apps open with no ID too ("3 apps abertas agora · 1 com estatísticas"); an older brief keeps the line it had
  if (v.open != null) return `<div class="now-n"><span class="dot${v.open > 0 ? ' on' : ''}" aria-hidden="true"></span><span class="nn" data-count="${v.open}">${first ? '0' : num(v.open)}</span></div>
    <div class="now-t">${esc(openLine(v.open, v.now))}</div>
    <div class="now-s">${[v.now ? `${num(v.inGame)} em jogo · ${num(v.protectedN)} com a proteção ligada` : '', v.openAt ? `${v.open === 1 ? 'app aberta' : 'apps abertas'} na meia hora das ${halfHour(v.openAt)}` : '', v.peakToday ? `pico de apps abertas hoje: ${num(v.peakToday)}, ${statsPart(v.peakTodayStats)}` : ''].filter(Boolean).join('<br>')}</div>`;
  if (v.now == null) return '<div class="now-n"><span class="dot" aria-hidden="true"></span><span class="nn">—</span></div><div class="now-t">a usar agora</div><div class="now-s">sem sinal ao vivo</div>';
  return `<div class="now-n"><span class="dot${v.now > 0 ? ' on' : ''}" aria-hidden="true"></span><span class="nn" data-count="${v.now}">${first ? '0' : num(v.now)}</span></div>
    <div class="now-t">${v.now === 1 ? 'pessoa a usar agora' : 'pessoas a usar agora'}</div>
    <div class="now-s">${[v.now ? `${num(v.inGame)} em jogo · ${num(v.protectedN)} com a proteção ligada` : '', v.peakToday ? `máximo de hoje: ${num(v.peakToday)} ao mesmo tempo` : ''].filter(Boolean).join('<br>')}</div>`;
}
function renderHero() {
  const s = H.status;
  $('#hero').innerHTML = `<div class="hl"><h1>${esc(H.headline.text)}</h1><p class="sub">${H.updated ? `Atualizado às ${esc(H.updated)}` : ''}</p></div>
    ${H.live.stale || H.empty || IX ? '' : `<div class="now" id="now" aria-live="polite">${nowHtml()}</div>`}
    ${s ? `<div class="banner ${s.tone}" role="status"><span class="bd" aria-hidden="true"></span><span>${esc(s.text)}${s.link ? ` <a href="${esc(s.link)}">Ver a causa</a>` : ''}</span></div>` : ''}`;
  counters($('#hero'));
}
function pill() {
  const v = H.live;
  $('#pill').innerHTML = v.stale ? `<span class="dot" aria-hidden="true"></span>${esc(v.staleText)}`
    : v.open != null ? `<span class="dot${v.open > 0 ? ' on' : ''}" aria-hidden="true"></span>${v.open > 0 ? `${num(v.open)} ${esc(openLine(v.open, v.now))}` : 'ninguém a usar agora'}`
    : `<span class="dot${v.now > 0 ? ' on' : ''}" aria-hidden="true"></span>${v.now > 0 ? `${num(v.now)} a usar agora` : v.now === 0 ? 'ninguém a usar agora' : 'sem sinal ao vivo'}`;
}
function renderChanges() {
  const l = H.changes;
  $('#changes').hidden = !l.length;
  $('#changes').innerHTML = `<h2 class="vh">O que mudou</h2><ul>${l.map((c) => `<li class="${c.tone}"><span class="bd" aria-hidden="true"></span><span>${esc(c.text)}${c.link ? ` <a href="${esc(c.link)}">Ver detalhe</a>` : ''}</span></li>`).join('')}</ul>`;
}
function renderBoard() {
  if (!H.tiles.some((t) => t.id === metric)) metric = 'active';
  $('#tiles').innerHTML = H.tiles.map((t) => `<button class="tile" role="tab" id="t-${t.id}" aria-selected="${t.id === metric}" aria-controls="panel" tabindex="${t.id === metric ? 0 : -1}" data-m="${t.id}">
    <span class="t-l">${esc(t.label)}</span>
    <span class="t-n" data-count="${t.value ?? ''}">${first ? '0' : (Number.isInteger(t.value) ? num : num1)(t.value)}</span>
    <span class="t-s">${chip(t.delta)}${t.sub ? `<span class="t-p">${esc(t.sub)}</span>` : ''}</span></button>`).join('');
  counters($('#tiles'));
  for (const b of $$('.tile')) b.addEventListener('click', () => select(b.dataset.m));
  $('#tiles').onkeydown = (e) => {
    if (!['ArrowRight', 'ArrowLeft', 'ArrowDown', 'ArrowUp'].includes(e.key)) return;
    e.preventDefault();
    const l = $$('.tile'), i = l.findIndex((x) => x.dataset.m === metric), nx = l[(i + (e.key === 'ArrowRight' || e.key === 'ArrowDown' ? 1 : l.length - 1)) % l.length];
    select(nx.dataset.m); nx.focus();
  };
  renderPanel();
}
function select(m) {
  metric = m; store.set('metric', m);
  for (const x of $$('.tile')) { const on = x.dataset.m === m; x.setAttribute('aria-selected', String(on)); x.tabIndex = on ? 0 : -1; }
  renderPanel();
}
function renderPanel() {
  const t = H.tiles.find((x) => x.id === metric);
  $('#panel').setAttribute('aria-labelledby', `t-${t.id}`);
  $('#panel').innerHTML = `<div class="p-h"><p>${esc(t.what)}, no último mês</p>${t.today != null ? `<p class="p-today">Hoje, até agora: <b>${num(t.today)}</b> ${esc(unit(t, t.today))}</p>` : ''}</div>
    <div class="plotbox"></div>${t.legend ? `<div class="lg-parts">${t.legend.map((x) => `<p class="legend"><i class="lg-sw ${x.part === 'stats' ? 'sw-stats' : 'sw-all'}"></i><span>${esc(x.text)}</span></p>`).join('')}</div>` : ''}${H.markers.length ? '<p class="legend"><i class="lg-mk"></i>dia com versão nova ou vídeo</p>' : ''}`;
  drawChart($('#panel .plotbox'), t, H.markers);
}
// 1.2.4: the clicks on the download links that name their place (README, GameBanana, videos...): the 6 biggest, the rest together,
// with the names in it said under the bars (a phone has no hover). The site's row is the same clicks as "Cliques em Download" above
function links(l, bar) {
  const head = '<h3 class="grp grp-links">Pelas ligações de download</h3>';
  if (!l.length) return `${head}<p class="none">Ainda não há cliques atribuídos a uma origem.</p>`;
  const top = l.slice(0, 6), rest = l.slice(6), restN = rest.reduce((s, x) => s + x.n, 0);
  const rows = rest.length ? [...top, { name: 'Outras', n: restN }] : top, max = Math.max(1, ...rows.map((x) => x.n));
  return `${head}<div class="bars">${rows.map((x) => bar(x.name, x.n, Math.max(1.5, (100 * x.n) / max), num(x.n))).join('')}</div>
      ${rest.length ? `<p class="note">Em Outras: ${esc(rest.map((x) => x.name).join(', '))}.</p>` : ''}
      <p class="note">Cliques nas ligações com origem; cada barra em relação à maior.${l.some((x) => x.name === 'Site da Pickroute') ? ' Os do site são os mesmos cliques em Download de cima.' : ''} Um clique não é uma descarga nem uma instalação.</p>`;
}
function renderArrive() {
  const r = H.rate && H.rate.den >= 20 && H.rate.value > 0 ? Math.max(1, Math.round(1 / H.rate.value)) : null;
  const bar = (label, n, w, val, note) => `<div class="br"><span class="br-l">${esc(label)}</span><span class="br-t"><i style="width:${w.toFixed(1)}%"></i></span><span class="br-n">${val}</span>${note ? `<span class="br-s">${esc(note)}</span>` : ''}</div>`;
  // Beta.13: two groups with their own bars (the site; GitHub and the app), never one funnel: the site doesn't know who installs
  const group = (g) => { const max = Math.max(1, ...g.rows.map((x) => x.n || 0));
    return `<h3 class="grp">${esc(g.title)}</h3><div class="bars">${g.rows.map((x) => bar(x.label, x.n, x.n ? Math.max(1.5, (100 * x.n) / max) : 0, x.n == null ? '<span class="na">sem dados</span>' : num(x.n), x.note)).join('')}</div>`; };
  $('#arrive').innerHTML = `<div class="col"><h2>Como chegam</h2><p class="lead">Últimos 7 dias completos</p>
      ${H.arrive.map(group).join('')}
      ${r ? `<p class="note">Cerca de 1 em cada ${num(r)} visitas ao site acaba num clique em Download.</p>` : ''}
      ${H.links ? links(H.links, bar) : ''}</div>
    <div class="col"><h2>De onde vêm as visitas</h2><p class="lead">Últimos 7 dias, em percentagem</p>
      ${H.refs.length ? `<div class="bars refs">${H.refs.map((x) => bar(x.name, x.n, 100 * x.share, `${Math.round(100 * x.share)}%`)).join('')}</div>` : '<p class="none">Ainda sem visitas com origem.</p>'}
      ${H.refs.some((x) => x.name === NO_REF) ? `<p class="note">${esc(NO_REF)} junta quem escreveu o endereço, quem veio de uma app que não diz de onde, e quem passou de uma página do site para outra.</p>` : ''}</div>`;
}
function renderJourney() {
  const j = H.journey;
  if (!j) { $('#journey').innerHTML = '<h2>Depois de instalar</h2><p class="none">Aparece quando houver pessoas com uma semana de uso. Volta daqui a uns dias.</p>'; return; }
  const step = (s) => `<li><div class="st-top"><span class="st-l">${esc(s.label)}</span><span class="st-v">${s.n == null ? '<span class="na">sem dados</span>' : `<b>${num(s.n)}</b> de ${num(j.base)}${j.base >= 10 ? ` <span class="st-p">${Math.round(100 * s.share)}%</span>` : ''}`}</span></div>
      <span class="st-t"><i style="width:${(100 * (s.share || 0)).toFixed(1)}%"></i></span></li>`;
  // The two doors side by side (the same numbers, grouped); an older brief without them keeps the one list
  const body = j.groups ? `<ol class="steps">${step(j.opened)}</ol>
      <div class="doors">${j.groups.map((g) => `<div class="door"><h3 class="grp">${esc(g.title)}</h3><ol class="steps">${g.rows.map(step).join('')}</ol></div>`).join('')}</div>
      ${j.end.length ? `<ol class="steps end">${j.end.map(step).join('')}</ol>` : ''}`
    : `<ol class="steps">${j.steps.map(step).join('')}</ol>`;
  $('#journey').innerHTML = `<h2>Depois de instalar</h2><p class="lead">${esc(j.text)}</p>${body}
    ${j.note ? `<p class="note">${esc(j.note)}</p>` : ''}${j.doors ? `<p class="note">${esc(j.doors)}</p>` : ''}${j.regionsWhen ? `<p class="note">${esc(j.regionsWhen)}</p>` : ''}${j.regionsMinutes ? `<p class="note">${esc(j.regionsMinutes)}</p>` : ''}`;
}
// The whole way, from the site to coming back, in three blocks that are never divided by each other (different bases)
function renderPath() {
  const p = H.path;
  const cell = (x, i, all) => `<div class="ps"><span class="ps-n">${x.n == null ? '—' : num(x.n)}</span><span class="ps-l">${esc(x.label)}</span>${x.n == null ? '<span class="ps-s">sem dados</span>' : ''}${x.note ? `<span class="ps-s">${esc(x.note)}</span>` : ''}${x.rate != null ? `<span class="ps-s">${Math.round(100 * x.rate)}% das visitas</span>` : ''}${x.of != null ? `<span class="ps-s">de ${num(x.of)}${x.of >= 10 ? ` · ${Math.round(100 * x.share)}%` : ''}</span>` : ''}</div>${i < all.length - 1 ? '<span class="ps-a" aria-hidden="true"></span>' : ''}`;
  const block = (title, sub, list) => `<div class="pb"><h3 class="grp">${esc(title)}</h3><p class="pb-s">${esc(sub)}</p><div class="pr">${list.map(cell).join('')}</div></div>`;
  $('#path').innerHTML = `<h2>O caminho, do site a voltar</h2><p class="lead">Cada bloco tem a sua base: não se dividem uns pelos outros (o site não sabe quem instala).</p>
    <div class="pbs${p.back && p.back.length > 2 ? ' b3' : ''}">${block('Antes de instalar', 'Últimos 7 dias completos', p.before)}
    ${p.after ? block('Depois de instalar', p.after.text, p.after.steps) : ''}
    ${p.back ? block('Voltar', 'Quem já teve esse dia; cada número diz quando instalou', p.back) : ''}</div>
    ${p.lines.length ? `<ul class="plines">${p.lines.map((l) => `<li>${esc(l)}</li>`).join('')}</ul>` : ''}`;
}
// Which pages of the site bring the visits and the Download clicks, in which language, from which countries
function renderPages() {
  const el = $('#pages');
  if (!H.pages || !H.pages.length) { el.innerHTML = '<div class="col"><h2>Páginas do site que trazem gente</h2><p class="none">Ainda sem visitas nos últimos 7 dias.</p></div>'; return; }
  const max = Math.max(1, ...H.pages.map((x) => x.views));
  const share = (l) => `<div class="bars refs">${l.map((x) => `<div class="br"><span class="br-l">${esc(x.name)}</span><span class="br-t"><i style="width:${(100 * x.share).toFixed(1)}%"></i></span><span class="br-n">${Math.round(100 * x.share)}%</span></div>`).join('')}</div>`;
  el.innerHTML = `<div class="col"><h2>Páginas do site que trazem gente</h2><p class="lead">Últimos 7 dias completos</p>
      <div class="pg" role="table" aria-label="Páginas do site"><div class="pg-h" role="row"><span role="columnheader">Página</span><span role="columnheader">Visitas</span><span role="columnheader">Cliques em Download</span></div>
      ${H.pages.map((x) => `<div class="pg-r" role="row"><span class="pg-l" role="cell"><span class="pg-name">${esc(x.name)}</span><span class="pg-lang">${esc(x.lang)}</span><span class="pg-t"><i style="width:${Math.max(1.5, (100 * x.views) / max).toFixed(1)}%"></i></span></span><span class="pg-n" role="cell">${num(x.views)}</span><span class="pg-n" role="cell">${num(x.clicks)}</span></div>`).join('')}</div></div>
    <div class="col">${H.langs && H.langs.length ? `<h2>Em que língua</h2><p class="lead">Visitas por língua do site</p>${share(H.langs)}` : ''}
      ${H.countries && H.countries.length ? `<h2 class="h2b">De que países</h2><p class="lead">Visitas por país</p>${share(H.countries)}` : ''}</div>`;
}
// The sessions without a crash of the 7 complete days, always on the page (before only a sentence at
// the top, when it was one of the 3)
function renderQuality() {
  const q = H.quality, el = $('#quality');
  if (!q) { el.innerHTML = '<h2>A app a funcionar</h2><p class="none">Ainda sem sessões nos últimos 7 dias completos.</p>'; return; }
  const c = q.crashFree;
  el.innerHTML = `<h2>A app a funcionar</h2><p class="lead">Últimos 7 dias completos, só de quem envia estatísticas</p>
    <div class="pr"><div class="ps"><span class="ps-n">${c.sessions >= 10 ? `${Math.floor(1000 * c.value) / 10}%`.replace('.', ',') : `${num(c.sessions - c.crashes)} de ${num(c.sessions)}`}</span><span class="ps-l">Sessões sem crash</span><span class="ps-s">${esc(q.text)}</span></div></div>
    <p class="note">Uma sessão é cada vez que a app abre, nas instalações que enviam estatísticas. Os erros e onde a app fechou estão em <a href="/data#qualidade">Dados</a>; os relatórios que as pessoas enviaram (1.1.2 em diante), em <a href="/crashes">Crashes</a>; os problemas e as ideias enviados pelo formulário da app, com o .zip, em <a href="/feedback">Problemas</a>.</p>`;
}
// The five numbers of the week (model.js fiveNumbers): one unit each, with its days and its base
function renderFive() {
  const el = $('#five');
  if (!el) return;
  el.hidden = !H.five || H.empty;
  if (el.hidden) return;
  el.innerHTML = `<h2>Os 5 números da semana</h2><div class="pr">${H.five.map((x) => `<div class="ps"><span class="ps-n${x.none ? ' na' : ''}">${esc(x.text)}</span><span class="ps-l">${esc(x.label)}</span><span class="ps-s">${esc(x.sub)}</span></div>`).join('')}</div>`;
}
// What makes the day, at the top, only from real numbers (model.js wins): since the start, the records, the next milestone and today.
// No source: "-", never 0. The drops and the alarms stay further down ("O que mudou", the quality, the crashes).
function renderWins() {
  const w = H.wins, el = $('#wins');
  if (!el) return;
  el.hidden = !w || H.empty;
  if (el.hidden) return;
  const card = (c) => `<div class="w-c"><span class="w-n"${c.n != null ? ` data-count="${c.n}"` : ''}>${c.n != null ? (first ? '0' : num(c.n)) : esc(c.text)}</span><span class="w-l">${esc(c.label)}</span><span class="w-s">${esc(c.sub)}</span>${c.note ? `<span class="w-x">${esc(c.note)}</span>` : ''}</div>`;
  const g = w.goal;
  el.innerHTML = `<h2>Desde o início</h2>
    <div class="w-cs">${w.cards.map(card).join('')}</div>
    ${g ? `<div class="w-goal"><p class="w-gt">${esc(g.text)}</p><span class="w-bar" role="img" aria-label="${esc(g.text)}"><i style="width:${(100 * g.share).toFixed(1)}%"></i></span>${g.sub ? `<p class="w-gs">${esc(g.sub)}</p>` : ''}</div>` : ''}
    ${w.today ? `<p class="w-today"><span class="w-th">Hoje</span>${w.today.map((x) => `<span>${x.pre ? `${esc(x.pre)} ` : ''}<b>${esc(x.text)}</b>${x.label && !x.label.startsWith(',') ? ' ' : ''}${esc(x.label)}</span>`).join('')}</p>` : ''}`;
  counters(el);
}
// 1.1.0: what is counted and what is estimated, side by side and never mixed. The estimate shows its sum.
function renderCounting() {
  const c = H.counting, el = $('#counting');
  el.hidden = !c;
  if (!c) return;
  const cell = (n, label, sub) => `<div class="ps"><span class="ps-n">${n == null ? '—' : num(n)}</span><span class="ps-l">${esc(label)}</span>${sub ? `<span class="ps-s">${esc(sub)}</span>` : ''}</div>`;
  const est = (n, label) => `<div class="ps"><span class="ps-n">${n == null ? '—' : `≈ ${num(n)}`}</span><span class="ps-l">${esc(label)}</span></div>`;
  // The "Outras versões" line has no bar: its sum would squash every version's bar
  const max = Math.max(1, ...c.downloads.filter((x) => !x.rest).map((x) => x.n));
  const dl = c.downloads.length ? `<div class="bars">${c.downloads.map((x) => `<div class="br"><span class="br-l">${esc(x.name)}</span><span class="br-t${x.rest ? ' br-rest' : ''}"><i style="width:${x.n && !x.rest ? Math.max(1.5, (100 * x.n) / max).toFixed(1) : 0}%"></i></span><span class="br-n">${num(x.n)}</span></div>`).join('')}</div>`
    : '<p class="none">O GitHub não respondeu.</p>';
  const s = c.share;
  const ns = c.newShare;
  // 16 Dec.: with the first opens counted, the right side is the part of the new installs that sends stats, counted; the estimate
  // (install-days with stats ÷ update checks) measured the old installs' days of use and is no longer shown
  const right = ns ? `<div class="ct-c ct-e"><h3 class="grp">Quem envia estatísticas</h3>
        <div class="ct-s"><span class="ps-n">${esc(ns.text)}</span><span class="ps-l">Das instalações novas escolheram Enviar</span>
          <span class="ps-s">Instalações novas com estatísticas contra as primeiras aberturas, de ${dayPt(ns.from)} a ${dayPt(ns.to)}</span></div>
        <p class="note">${esc(ns.note)}</p>
      </div>` : null;
  el.innerHTML = `<h2>${ns ? 'Contado sem ID e com estatísticas' : 'Quantas pessoas usam a app'}</h2><p class="lead">${ns ? 'Os sinais sem ID e as instalações que enviam estatísticas, cada um com o seu nome.' : 'O que se conta à esquerda; o que se estima a partir disso à direita, com a conta à vista.'}</p>
    <div class="ct">
      <div class="ct-c"><h3 class="grp">Contado</h3>
        <p class="ct-h">Procuras de atualizações por dia <span class="ct-d">(versão 1.1.0 ou mais nova, sem ID)</span></p>
        ${c.noTable ? '<p class="none">Ainda não chegou nenhuma procura: aparecem quando houver quem use a 1.1.0.</p>' : `<div class="plotbox ct-plot"></div>
        <p class="ct-y">Ontem: <b>${num(c.checks.yesterday)}</b>${c.checks.today != null ? ` · hoje, até agora: <b>${num(c.checks.today)}</b>` : ''}</p>`}
        ${c.checks.atCap.length ? `<p class="note warn">Em ${c.checks.atCap.length === 1 ? '1 dia' : `${c.checks.atCap.length} dias`} a contagem chegou ao limite${c.checks.cap ? ` de ${num(c.checks.cap)}` : ''}: o número real é maior.</p>` : ''}
        <div class="pr ct-r">${cell(c.live, 'Ao vivo, com estatísticas')}${cell(c.installs.yesterday, 'Ontem, com estatísticas')}${cell(c.installs.d7, 'Últimos 7 dias, com estatísticas')}${cell(c.installs.d30, 'Últimos 30 dias, com estatísticas')}</div>
        <p class="ct-h ct-h2">Downloads do GitHub por versão <span class="ct-d">(o total de cada uma, agora)</span></p>${dl}
      </div>
      ${right || `<div class="ct-c ct-e"><h3 class="grp">Estimado</h3>
        ${s ? `<div class="ct-s"><span class="ps-n">${esc(c.pct)}</span><span class="ps-l">Parte que manda estatísticas</span>
          <span class="ps-s">${num(s.num)} instalações com estatísticas em ${num(s.den)} procuras, de ${dayPt(s.from)} a ${dayPt(s.to)}${s.low ? ' (ainda poucas: a estimativa mexe muito)' : ''}</span>${s.over ? `<span class="ps-s">Há mais instalações com estatísticas do que procuras, por isso fica em 100 %: uma instalação conta no máximo uma procura por dia (num dia em que abre a app pouco depois da última procura não conta nenhuma) e quem desliga a procura ou a contagem manda estatísticas sem procura. As estimativas de todos ficam iguais às contadas.</span>` : ''}</div>
        <div class="pr ct-r">${est(c.est.live, 'Ao vivo, todos')}${est(c.est.d7, 'Últimos 7 dias, todos')}${est(c.est.d30, 'Últimos 30 dias, todos')}</div>`
    : '<p class="none">Ainda sem estimativa: aparece quando houver procuras e instalações 1.1.0 com estatísticas nos 14 dias completos antes de hoje.</p>'}
        <p class="ct-f"><b>A conta:</b> todos ≈ com estatísticas × (procuras ÷ instalações 1.1.0 ou mais nova com estatísticas), com a razão dos 14 dias completos antes de hoje, nunca a do próprio dia. A parte que manda estatísticas é o inverso dessa razão.</p>
        <p class="note">São procuras por dia, não pessoas: sem ID, quem abre a app duas vezes com mais de 24 horas entre elas conta duas, e quem desliga a procura ou a contagem não conta. A procura semanal e a feita à mão vão ao GitHub e não contam. Estes números estimados só se mostram aqui.</p>
      </div>`}
    </div>`;
  const plot = $('.ct-plot', el);
  if (plot) drawChart(plot, { id: 'checks', series: c.checks.series, what: 'Procuras de atualizações por dia', unit: ['procura', 'procuras'] }, []);
}

// 1.2.0: as apps abertas agora (o sinal de 30 em 30 minutos, sem ID), o gráfico das meias horas dos 7 dias e, dia a dia, o funil
// dos downloads às apps abertas
function renderOpen() {
  const o = H.open, el = $('#open');
  el.hidden = !o;
  if (!o) return;
  const cell = (n, label, sub) => `<div class="ps"><span class="ps-n">${n == null ? '—' : num(n)}</span><span class="ps-l">${esc(label)}</span>${sub ? `<span class="ps-s">${esc(sub)}</span>` : ''}</div>`;
  const head = o.missing || !o.any
    ? `<p class="none op-none">${o.missing ? 'Ainda não chegou nenhum sinal' : 'Nenhum sinal nos últimos 7 dias'}: as apps abertas contam a partir da 1.2.0.</p>`
    : `<div class="op-top"><div class="op-big"><span class="op-n" data-count="${o.now ?? ''}">${first ? '0' : num(o.now)}</span><span class="op-l">${o.now === 1 ? 'app aberta' : 'apps abertas'} das ${esc(halfHour(o.at))}</span><span class="ps-s">a última meia hora completa</span></div>
      <div class="pr op-r">${cell(o.peak, 'Pico de hoje', o.peakAt ? `às ${hm(o.peakAt)}` : '')}${cell(o.running, 'Esta meia hora, até agora', 'ainda a contar')}</div></div>
      <div class="plotbox op-plot"></div>`;
  const tdv = (v) => (v == null ? '<td class="nd">—</td>' : `<td>${num(v)}</td>`);
  const rows = o.days.map((d) => `<tr${d.today ? ' class="op-today"' : ''}><th scope="row">${d.today ? 'Hoje' : esc(dayPt(d.date))}</th>${tdv(d.downloads)}${tdv(d.fresh)}${tdv(d.checks)}${tdv(d.peak)}</tr>`).join('');
  const w = o.week;
  el.innerHTML = `<h2>Apps abertas agora <span class="op-ap">(≈)</span></h2>
    <p class="lead">Cada app aberta manda um sinal a cada 30 minutos, sem ID nem IP: uma app = um sinal por meia hora.</p>
    ${head}
    ${o.atCap.length ? `<p class="note warn">Em ${o.atCap.length === 1 ? '1 meia hora' : `${o.atCap.length} meias horas`} a contagem chegou ao limite${o.cap ? ` de ${num(o.cap)}` : ''}: o número real é maior.</p>` : ''}
    <h3 class="op-h">Dos downloads às apps abertas, dia a dia</h3>
    <div class="op-tw"><table class="op-t"><thead><tr><th scope="col">Dia</th><th scope="col">Downloads<span>GitHub, o .exe</span></th><th scope="col">Novas<span>${o.newFrom ? '1.ª abertura' : 'com estatísticas'}</span></th><th scope="col">Procuras<span>de atualizações</span></th><th scope="col">Pico<span>apps abertas</span></th></tr></thead>
      <tbody>${rows}</tbody></table></div>
    <p class="note">Nos 7 dias completos: <b>${num(w.downloads)}</b> downloads, <b>${num(w.fresh)}</b> instalações novas${o.newFrom ? '' : ' com estatísticas'}, <b>${num(w.checks)}</b> procuras de atualizações${w.peak != null ? ` e, no máximo, <b>${num(w.peak)}</b> ${w.peak === 1 ? 'app aberta' : 'apps abertas'} na mesma meia hora` : ''}.
      Os downloads contam tudo o que descarrega o .exe (pessoas, robôs, antivírus e a própria app a atualizar-se); o resto só conta quem abriu a app.</p>
    <p class="note">Só contam as apps 1.2.0 ou mais novas com a procura de atualizações e a sua contagem ligadas. Sem ID: uma app que fecha e abre na mesma meia hora conta duas vezes; os teus PCs também contam.</p>`;
  counters(el);
  const plot = $('.op-plot', el);
  if (plot) drawWindows(plot, o.series);
}
/** As meias horas dos 7 dias numa área em degraus, com os dias por baixo (meia-noite de Lisboa) e o valor de cada uma num balão. */
function drawWindows(host, pts) {
  const W = Math.max(280, host.clientWidth), small = W < 560, Hh = small ? 150 : 190;
  const L = small ? 28 : 36, R = 4, T = 10, Bm = 28;
  const n = pts.length;
  if (!n) { host.innerHTML = ''; return; }
  const top = Math.max(4, ...pts.map((p) => p.v || 0));
  const nice = top <= 4 ? 4 : top <= 10 ? 10 : Math.ceil(top / 5) * 5;
  const base = Hh - Bm, step = (W - L - R) / n;
  const X = (i) => L + i * step, Y = (v) => T + (1 - (v || 0) / nice) * (base - T);
  let line = '';
  pts.forEach((p, i) => { line += `${i ? 'L' : 'M'}${X(i).toFixed(1)},${Y(p.v).toFixed(1)}L${X(i + 1).toFixed(1)},${Y(p.v).toFixed(1)}`; });
  const area = `M${X(0).toFixed(1)},${base}L${line.slice(1)}L${X(n).toFixed(1)},${base}Z`;
  const grid = [0, nice / 2, nice].map((g) => `<line class="gl" x1="${L}" x2="${W - R}" y1="${Y(g).toFixed(1)}" y2="${Y(g).toFixed(1)}"/><text class="yl" x="${L - 8}" y="${(Y(g) + 4).toFixed(1)}">${num(g)}</text>`).join('');
  // a meia-noite de Lisboa de cada dia: uma linha fina e o nome do dia
  const days = []; pts.forEach((p, i) => { if (hm(p.at) === '00:00') days.push(i); });
  const xl = days.map((i) => `<line class="gl op-dl" x1="${X(i).toFixed(1)}" x2="${X(i).toFixed(1)}" y1="${T}" y2="${base}"/><text class="xl" x="${(X(i) + 4).toFixed(1)}" y="${Hh - 8}">${esc(dayOf(pts[i].at, small))}</text>`).join('');
  host.innerHTML = `<svg class="big" viewBox="0 0 ${W} ${Hh}" width="${W}" height="${Hh}" role="img" aria-label="Apps abertas por meia hora, últimos 7 dias">
    <defs><linearGradient id="fade-op" x1="0" x2="0" y1="0" y2="1"><stop offset="0" stop-color="var(--acc)" stop-opacity=".22"/><stop offset="1" stop-color="var(--acc)" stop-opacity="0"/></linearGradient></defs>
    ${grid}${xl}<g class="plot"><path class="op-area" d="${area}"/><path class="line" d="${line}"/></g><line class="base" x1="${L}" x2="${W - R}" y1="${base}" y2="${base}"/>
    <line class="cross" x1="0" x2="0" y1="${T}" y2="${base}" visibility="hidden"/><rect class="hit" x="${L}" y="0" width="${W - L - R}" height="${Hh}"/></svg>`;
  const svg = $('svg', host), cross = $('.cross', svg), tip = $('#tip');
  const show = (ev) => {
    const r = svg.getBoundingClientRect(), px = ((ev.clientX - r.left) / r.width) * W;
    const i = Math.max(0, Math.min(n - 1, Math.floor((px - L) / step))), p = pts[i], cx = X(i) + step / 2;
    cross.setAttribute('x1', cx); cross.setAttribute('x2', cx); cross.setAttribute('visibility', 'visible');
    tip.innerHTML = `<div class="t-d">${esc(dayOf(p.at))}, ${esc(halfHour(p.at))}</div><div class="t-v">${p.v == null ? 'sem dados' : `<b>${num(p.v)}</b> ${p.v === 1 ? 'app aberta' : 'apps abertas'}`}</div>`;
    tip.hidden = false;
    const tx = r.left + (cx / W) * r.width, tw = tip.offsetWidth;
    const at = tipPlace({ x: tx, y: r.top + (Y(p.v) / Hh) * r.height - 12, w: tw, h: tip.offsetHeight, vw: document.documentElement.clientWidth, vh: document.documentElement.clientHeight, sx: scrollX, sy: scrollY });
    tip.style.left = `${at.left}px`; tip.style.top = `${at.top}px`;
  };
  const hide = () => { cross.setAttribute('visibility', 'hidden'); tip.hidden = true; };
  const hit = $('.hit', svg);
  hit.addEventListener('pointermove', show); hit.addEventListener('pointerdown', show); hit.addEventListener('pointerleave', (e) => { if (e.pointerType !== 'touch') hide(); });
  host._hide = hide;
}

// A release marcada Latest sem a assinatura do projeto (model.js releaseAlert): pedida à parte, aparece mesmo que os números falhem
async function renderRelease() {
  const el = $('#release');
  if (!el) return;
  let a;
  try { a = releaseAlert(await get('/api/release-check')); } catch { return; }   // sem resposta: fica como estava
  el.hidden = !a;
  el.innerHTML = a ? `<h2>${esc(a.title)}</h2><p>${esc(a.text)}</p>` : '';
}

// Os problemas, as ideias e os crashes enviados nos 30 dias (sent.js): pedido à parte, o cartão aparece mesmo sem sessões e mesmo
// que os outros números falhem; sem resposta, mostra as ligações e diz que não leu as contagens
async function renderSent() {
  const el = $('#sent');
  if (!el) return;
  let S = null;
  try { S = await get('/api/sent'); } catch { /* o cartão diz que não leu */ }
  el.innerHTML = sentHtml(S);
}

function renderEmpty() {
  $('#welcome').innerHTML = `<h2>Ainda não há números</h2><p>Quando alguém instalar e abrir a app, aparecem aqui:</p>
    <ul><li>quantas pessoas a usam e quantas são novas;</li><li>os downloads e as estrelas no GitHub;</li><li>quantas chegam a jogar com a proteção ligada.</li></ul>
    <p class="dim">Esta página atualiza-se sozinha.</p>`;
}

function render() {
  document.body.classList.toggle('empty', H.empty);
  renderHero(); pill(); renderChanges(); renderFive();
  const cap = document.querySelector('.b-cap'); if (cap && H.cap) cap.textContent = H.cap;   // beta.13: the cards' days, said with their dates
  renderImpact($('#impact'), H.empty ? null : IX);
  renderOpen();
  renderWins();
  if (H.empty) renderEmpty(); else { renderBoard(); renderCounting(); renderPath(); renderArrive(); renderJourney(); renderPages(); renderQuality(); }
  document.body.classList.add('ready');
  first = false;
}

async function load() {
  renderRelease();
  renderSent();
  try {
    const [B, G, L, I] = await Promise.all([get('/api/brief'), get('/api/github').catch(() => null), get('/api/live').catch(() => null), get('/api/impact').catch(() => null)]);
    H = buildHome({ B, G, L });
    IM = { I, B, G, L };
    try { IX = buildImpact(IM); } catch { IX = null; }
    render();
  } catch (e) {
    $('#hero').innerHTML = `<div class="hl"><h1>Não deu para ler os números.</h1><p class="sub">${esc(e.message || e)}. Tenta outra vez daqui a um minuto.</p></div>`;
    document.body.classList.add('ready', 'failed');
  }
}
async function liveTick() {
  if (!H || document.hidden || H.live.stale) return;
  try {
    const L = await get('/api/live');
    Object.assign(H.live, { now: L.now, inGame: L.inGame, protectedN: L.protectedN, peakToday: Math.max(H.live.peakToday || 0, L.now || 0), open: openAll(H.live.openWin, L.now) });
    if ($('#now')) { $('#now').innerHTML = nowHtml(); counters($('#now')); }
    pill();
    if (IM) { IM = { ...IM, L }; try { IX = buildImpact(IM); renderImpact($('#impact'), IX); } catch { /* fica o que estava */ } }
  } catch { /* o próximo minuto tenta outra vez */ }
}
let rz = 0, lastW = innerWidth;
addEventListener('resize', () => { if (innerWidth === lastW) return; lastW = innerWidth; clearTimeout(rz); rz = setTimeout(() => { if (H && H.open) { const p = $('#open .op-plot'); if (p) drawWindows(p, H.open.series); } if (H && !H.empty) { renderPanel(); renderCounting(); drawImpactCharts($('#impact'), IX); } }, 120); });
addEventListener('pointerdown', (e) => { if (!e.target.closest || !e.target.closest('.hit')) { for (const h of $$('#panel .plotbox, #open .op-plot')) if (h._hide) h._hide(); } });
addEventListener('scroll', () => { const t = $('#tip'); if (t && !t.hidden) t.hidden = true; }, { passive: true });
load();
setInterval(liveTick, 60_000);
// To stay inside D1's free reads, a tab left open behind others no longer asks every 5 minutes; back in view, it asks
// at once if its numbers are older than that
let loadedAt = Date.now();
const reload = () => { loadedAt = Date.now(); load(); };
setInterval(() => { if (!document.hidden && Date.now() - loadedAt >= 290_000) reload(); }, 60_000);
document.addEventListener('visibilitychange', () => { if (!document.hidden && Date.now() - loadedAt >= 300_000) reload(); });
