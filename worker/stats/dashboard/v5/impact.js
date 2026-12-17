// Dashboard v5, o bloco "Impacto" (o topo da página): quantos estão com a app aberta agora, os picos, os ativos por dia, semana e
// mês contra o período antes, novos e os que voltam, a retenção, downloads e estrelas por dia, versões e países.
// Só contas, a partir do /api/impact, do /api/brief, do /api/github e do /api/live; quem desenha é o impact-view.js.
// Regra: cada percentagem leva o "quantos" ao lado ("23%, 15 de 64"); o que não foi medido diz-se, nunca é um 0.
import { num, dayPt, delta, relName, countryName, openWindow, openAll, noIdFlowing } from './model.js';

const NF1 = new Intl.NumberFormat('pt-PT', { maximumFractionDigits: 1 });
/** 6.1 -> "6,1"; 7 -> "7". */
export const num1 = (v) => (v == null ? '—' : NF1.format(Math.round(v * 10) / 10));
/** Uma parte com o "quantos": "23% (15 de 64)"; com menos de 10 na base só "15 de 64" (a percentagem engana). */
export function share(n, of) {
  if (n == null || !of) return null;
  return { n, of, pct: Math.round((100 * n) / of), text: of >= 10 ? `${Math.round((100 * n) / of)}% (${num(n)} de ${num(of)})` : `${num(n)} de ${num(of)}` };
}
const addD = (d, k) => new Date(Date.parse(d + 'T00:00:00Z') + k * 864e5).toISOString().slice(0, 10);
/** A média dos 7 valores até cada dia (null enquanto faltam dias medidos). */
export function rolling(values, k = 7) {
  return values.map((_, i) => { if (i < k - 1) return null; const w = values.slice(i - k + 1, i + 1); return w.some((x) => x == null) ? null : w.reduce((a, x) => a + x, 0) / k; });
}

/** A variação de uma média com uma casa decimal ("+3,1"), como delta() faz com números inteiros. */
export function avgDelta(v, p) {
  const d = delta(v, p);
  if (!d || p >= 20 || d.dir === 'flat' || d.dir === 'new') return d;
  return { dir: d.dir, text: `${v > p ? '+' : '−'}${num1(Math.abs(v - p))}` };
}

/** O bloco todo. I = /api/impact (ou null: o bloco diz que ainda não há), B = brief, G = github, L = live. */
export function buildImpact({ I, B = null, G = null, L = null }) {
  if (!I || !I.series || I.error) return null;
  const K = (B && B.kpis) || {};
  const fresh = B && B.health && B.health.checks ? B.health.checks.find((c) => c.id === 'freshness') : null;
  const stale = !!(fresh && fresh.status !== 'ok' && fresh.value != null);
  // 17 Dec.: the open apps (no ID) are their own signal: shown while it arrives, even when the reports with stats are late
  const noIdOn = !stale || noIdFlowing(fresh);

  // ---------------- agora e os picos (ao mesmo tempo)
  const lv = K.live_now || {};
  const nowN = stale ? null : L ? L.now : lv.value ?? null;
  const game = stale ? null : L ? L.inGame : lv.in_game ?? null;
  const prot = stale ? null : L ? L.protectedN : lv.protected ?? null;
  const P = L && L.peaks;
  // The live peak (with stats) first, then (16 Dec.) every app open: the open windows of the brief, with the part with stats beside
  let peakToday = null;
  if (P && Array.isArray(P.today)) P.today.forEach((v, h) => { if (v != null && (!peakToday || v > peakToday.n)) peakToday = { n: v, hour: h }; });
  if (nowN != null && nowN > 0 && (!peakToday || nowN > peakToday.n)) peakToday = { n: nowN, hour: P ? P.hour : null };
  const PP = K.people || {}, todayStats = peakToday ? peakToday.n : 0;
  if (noIdOn && PP.peak_today != null && PP.peak_today > todayStats) peakToday = { n: PP.peak_today, hour: PP.peak_today_at ? lisbonHourOf(PP.peak_today_at) : null };
  if (peakToday) peakToday.stats = todayStats;
  // 16 Dec.: the record is the Resumo's, the same number by the same rule (every app open, never a release day or the next: the
  // brief's totals.record_at_once, today's peak already in it); /api/impact's live peak only without a brief
  const ro = B && B.totals ? B.totals.record_at_once : null;
  let peakEver = ro ? (ro.n != null && ro.at ? { n: ro.n, date: lisbonDate(ro.at), hour: lisbonHourOf(ro.at) } : null)
    : I.peakEver ? { n: I.peakEver.n, date: lisbonDate(I.peakEver.at), hour: lisbonHourOf(I.peakEver.at) } : null;
  if (!ro && peakToday && (!peakEver || peakToday.n > peakEver.n)) peakEver = { n: peakToday.n, date: lisbonDate(new Date().toISOString()), hour: peakToday.hour };
  if (peakEver && peakEver.date === I.today) peakEver.today = true;
  // Per day: v = every app open (the highest open window or the live peak), stats = the live peak (with stats)
  const openOn = new Map((Array.isArray(PP.peak_days) ? PP.peak_days : []).map((d) => [d.date, d.open]));
  const peakDays = P && Array.isArray(P.days) ? P.days.map((d) => ({ date: d.date, stats: d.max, v: d.max == null && !openOn.has(d.date) ? null : Math.max(d.max || 0, openOn.get(d.date) || 0) })) : [];
  const now = {
    stale, n: nowN, game: nowN ? share(game, nowN) : null, prot: nowN ? share(prot, nowN) : null,
    // 14 Dec.: the apps open with no ID too (the last complete half hour), never fewer than those with stats
    open: !noIdOn ? null : openAll(openWindow(B) ? openWindow(B).n : null, nowN), openAt: openWindow(B) ? openWindow(B).at : null,
    peakToday, peakEver, peakDays, bestDay: I.bestDay,
  };

  // ---------------- ativos por dia, semana e mês
  const D = I.dau, Wk = I.wau, M = I.mau;
  const active = [
    { id: 'dau', label: 'Por dia', value: D.avg7, fmt: num1, prev: D.prevComplete ? D.prevAvg7 : null, delta: D.prevComplete ? avgDelta(D.avg7, D.prevAvg7) : null,
      sub: `pessoas com estatísticas, média dos últimos 7 dias; ontem ${num(D.yesterday)}`, prevText: D.prevComplete ? `${num1(D.prevAvg7)} nos 7 dias antes` : 'os 7 dias antes não foram todos medidos' },
    { id: 'wau', label: 'Por semana', value: Wk.n, fmt: num, prev: Wk.prevComplete ? Wk.prev : null, delta: Wk.prevComplete ? delta(Wk.n, Wk.prev) : null,
      sub: `pessoas diferentes com estatísticas de ${dayPt(Wk.from)} a ${dayPt(Wk.to)}`, prevText: Wk.prevComplete ? `${num(Wk.prev)} nos 7 dias antes` : 'os 7 dias antes não foram todos medidos' },
    { id: 'mau', label: 'Por mês', value: M.n, fmt: num, prev: M.prevComplete ? M.prev : null, delta: M.prevComplete ? delta(M.n, M.prev) : null,
      sub: `pessoas diferentes com estatísticas de ${dayPt(M.from)} a ${dayPt(M.to)}`,
      prevText: M.prevComplete ? `${num(M.prev)} nos 30 dias antes` : `sem comparação: os dados começam a ${dayPt(I.dataFrom)}, só ${M.prevCovered} dos 30 dias antes foram medidos` },
  ];
  // 17 Dec.: beside the chart of every app, a sentence of every app (the one of the month's people needs distinct people: only with stats)
  const A7 = I.series.all ? appsWeek(I.series.all, I.series.days, I.today) : null;
  const stick = I.series.all ? (A7 ? `Com e sem estatísticas: ${num1(A7.avg)} apps usadas por dia, média dos últimos 7 dias; ontem ${num(A7.yesterday)}.` : null)
    : I.stickiness && I.stickiness.mau ? `Num dia normal abrem a app ${num1(I.stickiness.avg7)} das ${num(I.stickiness.mau)} pessoas do mês (${Math.round(100 * I.stickiness.value)}%).` : null;

  // ---------------- as séries: os dias completos e hoje (marcado "até agora"), para o gráfico mudar ao longo do dia
  // From the first day with reports (a month of empty days said nothing), but never fewer than 14 days
  const S0 = I.series, cut = I.dataFrom ? Math.max(0, Math.min(S0.days.length - 14, S0.days.findIndex((d) => d >= I.dataFrom))) : 0;
  const S = Object.fromEntries(Object.entries(S0).map(([k, v]) => [k, Array.isArray(v) ? v.slice(cut) : v]));
  const days = S.days;
  const ti = days.indexOf(I.today);
  const releases = markersOf(G, days);
  const A = S.all ? Object.fromEntries(['values', 'fresh', 'basis'].map((k) => [k, S.all[k].slice(cut)])) : null;
  const people = A ? appsPeople(A, days, ti, releases, S.all) : { days, today: ti, returning: S.returning, fresh: S.new, active: S.active, avg: rolling(S.active.map((v, i) => (i === ti ? null : v))), releases };
  const weekly = { days, today: ti, values: S.wau, releases };

  // ---------------- novos e os que voltam (7 dias completos), e a retenção do brief
  const newRet = { from: Wk.from, to: Wk.to, of: Wk.n, fresh: share(Wk.new, Wk.n), back: share(Wk.returning, Wk.n) };
  const r = (k, label, note) => { const x = K[k]; if (!x) return null; return { label, note, s: x.den ? share(x.num, x.den) : null, empty: x.den ? null : 'ainda ninguém chegou a esse dia' }; };
  // The newest installs said beside the month's, so 22% of the month can't hide 0 of 11 in the last 2 weeks
  const r14 = K.retention_d1_14d && K.retention_d1_14d.den ? `; das novas dos últimos 14 dias, ${num(K.retention_d1_14d.num)} de ${num(K.retention_d1_14d.den)}` : '';
  const retention = [r('retention_d1', 'Voltaram no dia seguinte', `de quem instalou nos últimos 30 dias${r14}`), r('retention_d7', 'Voltaram ao fim de uma semana', 'dias 7 a 13'),
    r('retention_d30', 'Voltaram ao fim de um mês', 'dias 30 a 36')].filter(Boolean);

  // ---------------- downloads e estrelas por dia (os retratos diários do GitHub)
  const gh = G && G.history && Array.isArray(G.history.days) ? new Map(G.history.days.map((x) => [x.day, x])) : new Map();
  // The picture is taken at 03:07 UTC: a day's downloads are the next day's picture less that day's (as the brief's series), and a
  // day's stars the total in the next day's picture; today's stars are GitHub's answer now
  const pic = (d) => gh.get(addD(d, 1));
  const dl = days.map((d) => (pic(d) && pic(d).exeDay != null ? Math.max(0, pic(d).exeDay) : null));
  const stars = days.map((d, i) => (pic(d) && pic(d).stars != null ? pic(d).stars : i === days.length - 1 && G && G.stars != null ? G.stars : null));
  const dlSum = (a, b) => { let s = 0, any = false; for (let i = 0; i < days.length; i++) if (days[i] >= a && days[i] <= b && dl[i] != null) { s += dl[i]; any = true; } return any ? s : null; };
  const d7 = dlSum(Wk.from, Wk.to), p7 = dlSum(addD(Wk.from, -7), addD(Wk.to, -7));
  const starsAt = (d) => { let v = null; for (let i = 0; i < days.length && days[i] <= d; i++) if (stars[i] != null) v = stars[i]; return v; };   // the newest known on or before d
  const sNow = starsAt(days.at(-1)), s7 = starsAt(addD(Wk.from, -1));
  const github = { days, today: ti, downloads: dl, stars, releases, dl7: d7, dlPrev7: p7, dlDelta: delta(d7, p7), // the same stars as the board's card (the brief), so the page never says two numbers for one thing
    starsNow: K.stars && K.stars.total != null ? K.stars.total : sNow, stars7: K.stars && K.stars.d7_added != null ? K.stars.d7_added : sNow != null && s7 != null ? sNow - s7 : null,
    exeTotal: G && G.history && G.history.days && G.history.days.length ? G.history.days.at(-1).exe : null };

  // ---------------- versões em uso e países (cada pessoa uma vez)
  const top = (list, of, k, name) => { const head = list.slice(0, k).map((x) => ({ name: name(x.name), ...share(x.n, of) })); const rest = list.slice(k).reduce((a, x) => a + x.n, 0);
    return rest ? [...head, { name: `Outros (${list.length - k})`, ...share(rest, of), rest: true }] : head; };
  const latest = B && B.versions && B.versions.latest_release;
  const versions = { from: I.versions.from, to: I.versions.to, of: I.versions.of, latest, list: top(I.versions.list, I.versions.of, 6, (v) => relName(v) + (latest && relName(v) === relName(latest) ? ' (a mais nova)' : '')) };
  const countries = { from: I.countries.from, to: I.countries.to, of: I.countries.of, n: I.countries.list.length, list: top(I.countries.list, I.countries.of, 8, countryName) };

  return { verdict: verdict(Wk), now, active, stick, people, weekly, newRet, retention, github, versions, countries, dataFrom: I.dataFrom };
}

/**
 * 17 Dec.: o gráfico por dia com todas as apps (com e sem estatísticas). A = { values, fresh, basis } já cortados aos dias mostrados.
 * Por dia uma só coluna de uma base: 'split' as que voltam e as novas, 'total' a coluna inteira (antes da contagem das novas), 'stats'
 * só as com estatísticas (antes das procuras contadas). A média de 7 dias nunca junta 'stats' com as outras: parte-se na mudança.
 */
export function appsPeople(A, days, ti, releases, meta = {}) {
  const at = (b, f) => A.values.map((v, i) => (v != null && A.basis[i] === b ? f(v, i) : null));
  const group = (b) => (b === 'stats' ? 'stats' : b ? 'all' : null);
  const masked = (g) => rolling(A.values.map((v, i) => (i === ti || group(A.basis[i]) !== g ? null : v)));
  const aAll = masked('all'), aStats = masked('stats');
  return { all: true, days, today: ti, releases, values: A.values, basis: A.basis,
    returning: at('split', (v, i) => v - (A.fresh[i] || 0)), fresh: at('split', (v, i) => A.fresh[i] || 0), total: at('total', (v) => v), stats: at('stats', (v) => v),
    avg: aAll.map((x, i) => x ?? aStats[i]), checksFrom: meta.checksFrom || null, firstFrom: meta.firstFrom || null,
    // the days with stats only, shaded; a tick where each count began (only when it began inside the days shown)
    bands: band(A.basis, 'stats'), marks: [meta.checksFrom, meta.firstFrom].map((d) => days.indexOf(d)).filter((i) => i > 0).map((i) => ({ i })),
    has: { split: A.basis.includes('split'), total: A.basis.includes('total'), stats: A.basis.includes('stats') } };
}

/** The runs of days on one base: [{ from, to, cls }] (indexes, both in). */
function band(basis, b) {
  const out = [];
  basis.forEach((x, i) => { if (x !== b) return; const l = out.at(-1); if (l && l.to === i - 1) l.to = i; else out.push({ from: i, to: i, cls: 'b-' + b }); });
  return out;
}

/** A média das apps usadas nos 7 dias completos e ontem; null quando um desses dias não as tem todas (só com estatísticas, ou por medir). */
export function appsWeek(all, days, today) {
  const ti = days.indexOf(today), end = ti < 0 ? days.length : ti;
  if (end < 7) return null;
  const w = all.values.slice(end - 7, end), b = all.basis.slice(end - 7, end);
  if (w.some((x) => x == null) || b.some((x) => x === 'stats')) return null;
  return { avg: w.reduce((a, x) => a + x, 0) / 7, yesterday: w[6] };
}

/**
 * A conclusão numa frase: como mudaram as pessoas da semana e de onde vem a mudança (novas ou as que já tinham a app).
 * Só com 7 dias antes todos medidos; abaixo de 5 pessoas não se tira conclusão.
 */
export function verdict(Wk) {
  if (!Wk || !Wk.prevComplete || Wk.n < 5) return null;
  const from = `${num(Wk.prev)} para ${num(Wk.n)}`;
  const r = Wk.prev ? Wk.n / Wk.prev : null;
  const how = r == null ? `passou de ninguém para ${num(Wk.n)}` : r >= 2.05 ? `mais do que duplicou (${from})` : r >= 1.95 ? `duplicou (${from})` : r >= 1.15 ? `subiu (${from})` : r <= 0.85 ? `desceu (${from})` : `ficou estável (${from})`;
  const fresh = Wk.n ? Wk.new / Wk.n : 0;
  const why = fresh >= 0.6 ? `${num(Wk.new)} das ${num(Wk.n)} são novas: o número depende sobretudo de quem chega.`
    : fresh <= 0.4 ? `${num(Wk.returning)} das ${num(Wk.n)} já tinham a app: o número assenta em quem volta.`
      : `metade são novas (${num(Wk.new)}) e metade já tinham a app (${num(Wk.returning)}).`;
  return `Pessoas com estatísticas por semana: ${how}. ${why.charAt(0).toUpperCase() + why.slice(1)}`;
}

/** As versões no gráfico: uma marca por dia, com todas as versões desse dia ("1.1.0 e 1.1.1"). */
export function markersOf(G, days) {
  const by = new Map();
  for (const r of (G && Array.isArray(G.releases) ? G.releases : [])) {
    if (!r.date || !days.includes(r.date) || r.draft) continue;
    if (!by.has(r.date)) by.set(r.date, []);
    by.get(r.date).push(relName(r.tag));
  }
  return [...by].sort(([a], [b]) => (a < b ? -1 : 1)).map(([date, l]) => ({ date, i: days.indexOf(date), label: l.sort().join(' e ') }));
}

const LIS = new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Lisbon', year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', hourCycle: 'h23' });
const parts = (iso) => Object.fromEntries(LIS.formatToParts(new Date(iso)).map((p) => [p.type, p.value]));
function lisbonDate(iso) { const p = parts(iso); return `${p.year}-${p.month}-${p.day}`; }
function lisbonHourOf(iso) { return Number(parts(iso).hour) % 24; }
