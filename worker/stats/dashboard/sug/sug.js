// Dashboard: the feature ideas sent from the app (GET /api/ideas) and their moderation (POST /api/ideas: state, hide or show, merge,
// edit). Every text comes from people, so it only ever goes in as text (textContent), never as HTML.
const $ = (s) => document.querySelector(s);
const STATE = { new: 'Nova', planned: 'Planeada', done: 'Feita', wont: 'Não vai' };
let data = null, filter = 'open', busy = false;

function el(tag, props = {}, ...kids) {
  const e = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) {
    if (k === 'class') e.className = v; else if (k === 'text') e.textContent = v; else if (k.startsWith('on')) e.addEventListener(k.slice(2), v); else e.setAttribute(k, v);
  }
  for (const k of kids) if (k != null) e.append(k);
  return e;
}

const MONTHS = ['jan.', 'fev.', 'mar.', 'abr.', 'mai.', 'jun.', 'jul.', 'ago.', 'set.', 'out.', 'nov.', 'dez.'];
const when = (ts) => { const d = new Date(ts); return `${d.getDate()} ${MONTHS[d.getMonth()]}`; };

function shown(i) {
  const q = $('#q').value.trim().toLowerCase();
  if (q && !i.t.toLowerCase().includes(q) && String(i.n) !== q.replace(/^#/, '')) return false;
  if (filter === 'all') return true;
  // one waiting for you shows under Abertas, Novas and À espera, so it is seen
  if (filter === 'held') return i.held;
  if (filter === 'hidden') return i.hidden && !i.held;
  if (i.held) return filter === 'open' || filter === 'new';
  if (i.hidden) return false;
  return filter === 'open' ? ['new', 'planned'].includes(i.s) : i.s === filter;
}

async function act(body) {
  if (busy) return;
  busy = true;
  document.body.classList.add('busy');
  try {
    const r = await fetch('/api/ideas', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(body) });
    const d = await r.json().catch(() => ({}));
    if (!r.ok) { alert(`Não deu: ${d.error || r.status}`); return; }
    data = d;
    draw();
  } catch (e) { alert(`Não deu: ${e.message}`); } finally { busy = false; document.body.classList.remove('busy'); }
}

function row(i) {
  const sel = el('select', { 'aria-label': `Estado da sugestão ${i.n}`, onchange: (e) => act({ op: 'state', n: i.n, s: e.target.value }) },
    ...data.states.map((s) => { const o = el('option', { value: s, text: STATE[s] || s }); if (s === i.s) o.selected = true; return o; }));
  if (i.merged != null) sel.disabled = true;
  const tools = el('div', { class: 'i-tools' }, sel,
    i.merged != null ? el('span', { class: 'i-merged', text: `junta à #${i.merged}` })
      : el('button', { class: 'b', text: i.hidden ? 'Mostrar' : 'Esconder', onclick: () => act({ op: 'hide', n: i.n, on: !i.hidden }) }),
    i.held ? el('button', { class: 'b', text: 'Esconder', onclick: () => act({ op: 'hide', n: i.n, on: true }) }) : null,
    i.merged != null ? null : el('button', { class: 'b', text: 'Juntar a…', onclick: () => {
      const into = Number(prompt(`Juntar a #${i.n} a que sugestão? (o número)`, ''));
      if (Number.isInteger(into) && into > 0 && confirm(`Juntar a #${i.n} à #${into}? Os votos passam para a #${into} e isto não se desfaz.`)) act({ op: 'merge', n: i.n, into });
    } }),
    i.merged != null ? null : el('button', { class: 'b', text: 'Editar', onclick: () => {
      const t = prompt('O texto que a app mostra (links, e-mails e IPs voltam a ser trocados):', i.t);
      if (t != null && t.trim() && t !== i.t) act({ op: 'edit', n: i.n, t });
    } }));
  return el('li', { class: `idea s-${i.s}${i.held ? ' held' : i.hidden ? ' hid' : ''}` },
    el('div', { class: 'i-k', title: `${i.k} votos, ${i.k7} nos últimos 7 dias` }, el('b', { text: String(i.k) }), el('span', { text: i.k7 ? `+${i.k7} 7d` : '' })),
    el('div', { class: 'i-b' },
      el('p', { class: 'i-t', text: i.t }),
      el('p', { class: 'i-m' }, el('span', { class: `chip st-${i.s}`, text: STATE[i.s] || i.s }), i.held ? el('span', { class: 'chip held', text: 'À espera' }) : i.hidden ? el('span', { class: 'chip hid', text: 'Escondida' }) : null,
        el('span', { text: `#${i.n} · ${when(i.ts)}${i.app ? ` · ${i.app}` : ''}` }))),
    tools);
}

function draw() {
  const list = $('#list');
  const items = data.ideas.filter(shown);
  list.replaceChildren(...(items.length ? items.map(row) : [el('li', { class: 'none', text: data.ideas.length ? 'Nenhuma sugestão com este filtro.' : 'Ainda não há sugestões.' })]));
  const open = data.ideas.filter((i) => !i.hidden && ['new', 'planned'].includes(i.s)).length;
  const t = data.today;
  $('#today').textContent = `${data.ideas.length} sugestões, ${open} abertas. Hoje: ${t.added} novas (máximo ${t.perDay}), ${t.budget} de ${t.cap} escritas do orçamento diário.${data.hold ? ` As novas ficam à espera até as mostrares (${t.held} à espera).` : ''}`;
  $('#pill').textContent = `${open} abertas`;
  for (const b of document.querySelectorAll('#filter button')) b.setAttribute('aria-pressed', String(b.dataset.f === filter));
}

async function load() {
  try {
    const r = await fetch('/api/ideas');
    if (!r.ok) throw new Error(String(r.status));
    data = await r.json();
    draw();
  } catch (e) { $('#list').replaceChildren(el('li', { class: 'none', text: `Não deu para ler as sugestões (${e.message}).` })); }
}

$('#filter').addEventListener('click', (e) => { const f = e.target.closest('button')?.dataset.f; if (f && data) { filter = f; draw(); } });
$('#q').addEventListener('input', () => data && draw());
$('#hide-today').addEventListener('click', () => {
  if (data && confirm('Esconder todas as sugestões de hoje (UTC), as que estão na app e as que estão à espera? Cada uma volta com Mostrar.')) act({ op: 'hide-today' });
});
load();
