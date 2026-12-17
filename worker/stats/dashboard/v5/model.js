// Dashboard v5, a página principal: o que se vê num relance, em frases simples. Este ficheiro só faz contas e
// escreve frases a partir do /api/brief, do /api/github e do /api/live (os mesmos números que o agente lê); quem desenha é o
// home.js. Sem jargão: nada de "instalação-dia", fusos, coortes ou regras. O detalhe exato fica em /data.
// É um módulo ES: o browser carrega-o pelo home.js e os testes do Worker importam-no tal como está.
// Regras: no máximo 3 frases, o dia de hoje fora do gráfico (ainda a
// meio, parecia uma queda), cada cartão com um só período, "sem dados" dito por extenso e nunca um 0 quando os dados pararam.

const NF = new Intl.NumberFormat('pt-PT');
const MES = ['jan.', 'fev.', 'mar.', 'abr.', 'mai.', 'jun.', 'jul.', 'ago.', 'set.', 'out.', 'nov.', 'dez.'];
const sum = (l) => (l || []).reduce((a, x) => a + (x || 0), 0);
const has = (l) => Array.isArray(l) && l.some((x) => x != null);
const one = (x) => NF.format(Math.round(x * 10) / 10);

/** 1234 -> "1234", 12345 -> "12 345" (pt-PT); null -> "—". */
export const num = (v) => (v == null ? '—' : NF.format(Math.round(v)));
/** "2026-10-31" -> "31 out." */
export const dayPt = (d) => { const [, m, x] = String(d).split('-'); return `${+x} ${MES[+m - 1]}`; };
const pct = (x) => `${Math.round(100 * x)}%`;
/** "v0.1.0-beta.15" -> "beta.15", "v1.0.0" -> "1.0.0" (sem isto a 1.0.0 dizia "a v1.0.0"). */
export const relName = (t) => String(t).replace(/^v/, '').replace(/^0\.1\.0-/, '');
const plural = (n, a, b) => `${num(n)} ${n === 1 ? a : b}`;
/** Minutos em texto: "40 min", "16 horas", "3 dias". */
export const span = (m) => (m < 60 ? `${m} min` : m < 2880 ? plural(Math.round(m / 60), 'hora', 'horas') : plural(Math.round(m / 1440), 'dia', 'dias'));

/**
 * A variação contra o período antes: { dir: 'up'|'down'|'new', text } ou null quando não há nada a dizer (0 e 0, sem antes).
 * Em percentagem só com 5 ou mais antes (de 2 para 4 não é "+100%"); abaixo disso, a diferença em número.
 */
export function delta(value, prev) {
  if (value == null || prev == null) return null;
  const d = value - prev;
  if (d === 0) return value ? { dir: 'flat', text: 'igual' } : null;
  if (prev === 0) return { dir: 'new', text: `+${num(value)}` };
  // Abaixo de 20 antes, a diferença em número (o brief marca low_n: 94 contra 17 não é "5,5×", é "+77")
  // An average (7,1 against 6,9) keeps its one decimal: rounded to units it said "↑ +0"
  const f = Number.isInteger(value) && Number.isInteger(prev) ? num : one;
  if (prev < 20) return { dir: d > 0 ? 'up' : 'down', text: `${d > 0 ? '+' : '−'}${f(Math.abs(d))}` };
  const r = value / prev;
  if (r >= 2) return { dir: 'up', text: `${one(r)}× mais` };
  return { dir: d > 0 ? 'up' : 'down', text: `${d > 0 ? '+' : '−'}${Math.round(100 * Math.abs(d / prev))}%` };
}

/** Os últimos 7 dias completos (até ontem) e os 7 antes, de uma série diária que acaba hoje: as mesmas janelas do brief. */
export function weeks(list) {
  if (!has(list)) return { d7: null, prev7: null };
  const a = list.slice(-8, -1), b = list.slice(-15, -8);
  return { d7: a.some((x) => x != null) ? sum(a) : null, prev7: b.length === 7 && b.some((x) => x != null) ? sum(b) : null };
}

// "" (and the brief's "direct") is a visit with no referrer: someone who typed or pasted the address, an app that
// sends none, and every move from one page of the site to another (the site sends its own host as "", index.js siteHit). So it
// is not "direct": it says both. The search engines and networks the stats have seen get their names.
export const NO_REF = 'Sem link de origem';
const HOSTS = { 'youtube.com': 'YouTube', 'm.youtube.com': 'YouTube', 'google.com': 'Google', 'github.com': 'GitHub', 'reddit.com': 'Reddit', 'old.reddit.com': 'Reddit', 'discord.com': 'Discord',
  'twitter.com': 'X (Twitter)', 'x.com': 'X (Twitter)', 't.co': 'X (Twitter)', 'tiktok.com': 'TikTok', 'bing.com': 'Bing', 'duckduckgo.com': 'DuckDuckGo',
  'yandex.ru': 'Yandex', 'yandex.com': 'Yandex', 'yandex.com.tr': 'Yandex', 'ya.ru': 'Yandex', 'search.brave.com': 'Brave', 'facebook.com': 'Facebook', 'm.facebook.com': 'Facebook', 'l.facebook.com': 'Facebook', 'lm.facebook.com': 'Facebook',
  'chatgpt.com': 'ChatGPT', 'perplexity.ai': 'Perplexity', 'steamcommunity.com': 'Steam', 'nexusmods.com': 'Nexus Mods', other: 'Outros', direct: NO_REF, '': NO_REF };
// 1.2.4: the places a download link can name (/get?from=<place>, worker/stats/src/get.js FROM), by their names here
const PLACES = { site: 'Site da Pickroute', readme: 'README do GitHub', profile: 'Perfil do GitHub', release: 'Notas da versão', llms: 'Ficheiro llms.txt',
  gamebanana: 'GameBanana', 'gamebanana-deadlock': 'GameBanana (Deadlock)', alternativeto: 'AlternativeTo', 'steam-guide': 'Guias da Steam',
  youtube: 'YouTube (nosso)', creator: 'Vídeos de criadores', discord: 'Discord', reddit: 'Reddit', telegram: 'Telegram', vk: 'VK', x: 'X (Twitter)',
  tiktok: 'TikTok', forum: 'Fóruns', ai: 'Respostas de AIs', other: 'Nome desconhecido', none: 'Sem nome' };
export const placeName = (p) => PLACES[p] || p;
export const hostName = (h) => {
  const x = String(h || '').replace(/^www\./, '');
  // Google from any country (google.com.tr, google.pt) is Google
  return HOSTS[x] || (/^google\.[a-z.]+$/.test(x) ? 'Google' : /^ref:/.test(x) ? `Link marcado: ${x.slice(4)}` : x);
};

// The site's pages by name (tools/site-pages.mjs; the same list as the stats Worker's SITE_PAGES) and their language
const PAGE = { '/': 'Página inicial', '/cs2-region-picker/': 'Guia: escolher a região no CS2', '/cs2-server-picker-comparison/': 'Guia: server pickers comparados', '/cs2-server-picker-not-working/': 'Guia: server picker não funciona',
  '/dota-2-deadlock-region-picker/': 'Guia: regiões no Dota 2 e Deadlock', '/deadlock-server-picker/': 'Guia: server picker do Deadlock', '/cs2-ip-ban/': 'Guia: ban de IP no CS2', '/change-ip-with-phone/': 'Guia: mudar o IP com o telemóvel',
  '/copy-cs2-config/': 'Guia: copiar a config do CS2', '/cs2-iphone-hotspot/': 'Guia: hotspot do iPhone', '/cs2-mobile-data/': 'Guia: CS2 com dados móveis',
  '/cs2-ping-test/': 'Guia: teste de ping', '/cs2-packet-loss-test/': 'Guia: teste de perda de pacotes', '/cs2-config-file-location/': 'Guia: onde está a config', '/hide-ip-cs2/': 'Guia: esconder o IP', '/is-it-safe/': 'É seguro?',
  '/steam-account-switcher/': 'Guia: trocar de conta Steam', '/steam-profile-editor/': 'Guia: editar o perfil Steam', '/screenshots/': 'Capturas',
  '/cs2-network-test/': 'Guia: Network test', '/cs2-failed-to-reach-official-servers/': 'Guia: failed to reach official servers', '/steam-idle-hours/': 'Guia: horas na Steam (Idle)',
  '/cs2-crosshair-code-not-working/': 'Guia: código de mira não funciona', '/cs2-crosshair-codes/': 'Guia: códigos de mira', '/guides/': 'Todas as guias' };
const LANG = { 'pt-br': 'Português', es: 'Espanhol', ru: 'Russo', tr: 'Turco', de: 'Alemão', pl: 'Polaco' };
/** "/tr/cs2-region-picker/" -> { name: "Guia: escolher a região no CS2", lang: "Turco" }; a page not in the list keeps its path. */
export function pageName(p) {
  const m = /^\/(pt-br|es|ru|tr|de|pl)(\/.*)$/.exec(String(p || ''));
  const path = m ? m[2] : String(p || '');
  return { name: PAGE[path] || path, lang: m ? LANG[m[1]] : 'Inglês' };
}
let REGION = null;
try { REGION = new Intl.DisplayNames(['pt-PT'], { type: 'region' }); } catch { /* sem nomes: fica o código */ }
/** "TR" -> "Turquia"; "?" -> "Desconhecido". */
export const countryName = (c) => (!c || c === '?' ? 'Desconhecido' : (() => { try { return REGION ? REGION.of(c) : c; } catch { return c; } })());

// Two doors: the phone (phone_seen, protected) and the Regions page (regions). "played" is people who played a match by
// either door; the card "Partidas jogadas" counts matches, so the two never share a name.
const STEP = { first_start: 'Abriram a app', phone_seen: 'Ligaram o telemóvel', protected: 'Ligaram a proteção', regions: 'Escolheram regiões', played: 'Pessoas que jogaram uma partida', first_match: 'Pessoas que jogaram uma partida' };

/**
 * Tudo o que a página principal mostra, já em números e frases. B = /api/brief, G = /api/github (ou null), L = /api/live (ou null).
 * Nunca inventa: o que não tem fonte fica null e a página diz "sem dados" ou esconde o bloco.
 */
export function buildHome({ B, G = null, L = null }) {
  const K = B.kpis, S = B.series || { days: [] };
  const all = S.days || [];
  const today = B.window && B.window.today;
  // O gráfico e as contas por dia só com dias completos: o de hoje ainda vai a meio
  const cut = all.length && all.at(-1) === today ? all.length - 1 : all.length;
  const days = all.slice(0, cut);
  const pts = (list) => days.map((date, i) => ({ date, v: list ? list[i] ?? null : null }));
  const todayOf = (list) => (cut < all.length && list ? list[cut] ?? null : null);

  // ---------------- dados parados (o último relatório real é velho): nada de "0 agora"
  const fresh = B.health && B.health.checks ? B.health.checks.find((c) => c.id === 'freshness') : null;
  const staleMin = fresh && fresh.status !== 'ok' && fresh.value != null ? fresh.value : null;
  // 17 Dec.: the open apps still arrive (no ID): the top and the "Hoje" row keep them, even when the reports with stats are late
  const noIdStale = staleMin != null && !noIdFlowing(fresh);

  // ---------------- os seis números (cada um é também um separador do gráfico)
  const ghDays = G && G.history && Array.isArray(G.history.days) ? G.history.days : [];
  // The picture of day D (03:07 UTC) is the total at the end of D-1: a day's stars are the next day's picture, as the downloads and
  // the Impact chart have them (before, this chart was a day behind that one)
  const dayBefore = (d) => new Date(Date.parse(d + 'T00:00:00Z') - 864e5).toISOString().slice(0, 10);
  const starOn = new Map(ghDays.filter((x) => x.stars != null).map((x) => [dayBefore(x.day), x.stars]));
  let last = null;
  const starsSeries = days.map((d) => { if (starOn.has(d)) last = starOn.get(d); return last; });
  const exeTotal = ghDays.length && ghDays.at(-1).exe != null ? ghDays.at(-1).exe
    : G && Array.isArray(G.releases) && G.releases.length ? sum(G.releases.map((r) => r.exe ?? r.downloads ?? 0)) : null;
  const starsTotal = K.stars && K.stars.total != null ? K.stars.total : G && G.stars != null ? G.stars : null;
  const m7 = weeks(S.matches);
  const dl = K.exe_downloads || {};
  const sv = K.site_visits || {};
  // O período dos cartões diz-se uma vez, por cima deles; aqui só o que for diferente
  const W7 = null;
  // Every app used, also by who sends no stats (the brief's kpis.people, from the signals with no ID): an average a day, as a weekly
  // sum of days would count the same app on 7 days as 7. No ID, so they are apps, never people. An older brief (or no update_checks
  // table) keeps the tile it had.
  const P = K.people && S.people ? K.people : null;
  // New installs are the first opens (1.2.3 on, everyone) from the first day they were counted, and before it the new installs with
  // stats; never fewer than those with stats. The two weeks are compared only when both have the first opens in every day.
  const NI = newInstalls(B, all, cut);
  const PA = P ? appsAvg(P, S.people, cut, NI.from) : null;
  const tiles = [
    P ? { id: 'active', label: 'Apps usadas por dia', value: PA.value, prev: PA.prev, series: pts(S.people), stack: pts(S.people_with_stats), today: P.today,
      sub: PA.sub, unit: ['app usada', 'apps usadas'], what: 'Apps abertas em cada dia, também as que não enviam estatísticas (sinais sem ID, por isso apps e não pessoas)', legend: PEOPLE_LEGEND }
      : { id: 'active', label: 'Pessoas a usar', value: K.active_installs.d7, prev: K.active_installs.prev7, series: pts(S.active_installs), today: K.active_installs.today,
        sub: W7, unit: ['pessoa', 'pessoas'], what: 'Pessoas diferentes que abriram a app em cada dia' },
    { id: 'new', label: 'Instalações novas', value: NI.d7, prev: NI.prev7, series: pts(NI.series), stack: NI.from ? pts(S.new_installs) : undefined, today: NI.today,
      sub: NI.sub, unit: ['instalação nova', 'instalações novas'], legend: NI.from ? NEW_LEGEND : undefined,
      what: NI.from ? 'Instalações que abriram a app pela primeira vez, em cada dia' : 'Instalações novas que enviam estatísticas, em cada dia' },
    { id: 'downloads', label: 'Downloads', value: dl.d7 ?? null, prev: typeof dl.prev7 === 'number' ? dl.prev7 : null, series: pts(S.exe_downloads), today: null,
      sub: dl.d7 == null ? 'o GitHub ainda não deu os downloads por dia' : W7, unit: ['download', 'downloads'], what: `Downloads da app no GitHub, em cada dia${exeTotal != null ? ` (${num(exeTotal)} desde o início)` : ''}` },
    { id: 'matches', label: 'Partidas jogadas', value: m7.d7, prev: m7.prev7, series: pts(S.matches), today: todayOf(S.matches),
      sub: 'de quem envia estatísticas', unit: ['partida', 'partidas'], what: 'Partidas de CS2 que acabaram com a app aberta, só de quem envia estatísticas, em cada dia' },
    { id: 'stars', label: 'Estrelas no GitHub', value: starsTotal, prev: null, series: pts(starsSeries), cumulative: true, today: null,
      sub: null, unit: ['estrela', 'estrelas'], what: 'Estrelas no GitHub, o total em cada dia' },
    { id: 'visits', label: 'Visitas ao site', value: sv.d7 ?? null, prev: sv.prev7 ?? null, series: pts(S.site_visits), today: sv.today ?? null,
      sub: W7, unit: ['visita', 'visitas'], what: 'Visitas ao site da app, em cada dia' },
  ];
  for (const t of tiles) {
    t.delta = t.id === 'stars' ? (K.stars && K.stars.d7_added > 0 ? { dir: 'up', text: `+${num(K.stars.d7_added)} esta semana` } : null) : delta(t.value, t.prev);
    if (staleMin != null) t.today = null;
  }

  const anyData = tiles.some((t) => t.value) || !!(L && L.now) || sum(S.active_installs) > 0;
  let status = null;
  if (anyData && staleMin != null) status = { tone: fresh.status === 'bad' ? 'bad' : 'warn', text: `Não chegam dados novos da app há ${span(staleMin)}. Até voltarem, os números de hoje ficam abaixo da realidade.`, link: '/data#sistema' };

  // ---------------- a frase do topo
  const A = tiles[0];
  const people = (n) => plural(n, 'pessoa usou', 'pessoas usaram');
  // An average a day: "6 apps usadas por dia", never "6 pessoas" (signals with no ID are apps, not people)
  // The average keeps its decimal, as the tile does: "8,6", never a rounded 9 next to the tile's 8,6
  const perDay = (n) => `${one(n)} ${n === 1 ? 'app usada' : 'apps usadas'} por dia`;
  let headline;
  if (!anyData) headline = { tone: 'flat', text: 'À espera dos primeiros utilizadores.' };
  else if (P && A.value != null) {
    const r = A.prev ? A.value / A.prev : null;
    headline = A.prev != null && A.prev >= 5 && r >= 1.15 ? { tone: 'up', text: `Semana a crescer: ${perDay(A.value)}, em média, ${r >= 2 ? `${one(r)} vezes mais` : `mais ${one(A.value - A.prev)}`} do que na semana anterior.` }
      : A.prev != null && A.prev >= 5 && r <= 0.85 ? { tone: 'down', text: `Semana mais calma: ${perDay(A.value)}, em média, menos ${one(A.prev - A.value)} do que na semana anterior.` }
        : { tone: A.value ? 'up' : 'flat', text: A.value ? `${perDay(A.value)} nos últimos 7 dias, em média${A.prev ? ` (na semana anterior, ${one(A.prev)})` : ''}.` : 'Ninguém usou a app nos últimos 7 dias.' };
  } else if (A.prev != null && A.prev >= 20) {
    const r = A.value / A.prev;
    headline = r >= 1.15 ? { tone: 'up', text: `Semana a crescer: ${people(A.value)} a app, ${r >= 2 ? `${one(r)} vezes mais` : `mais ${num(A.value - A.prev)}`} do que na semana anterior.` }
      : r <= 0.85 ? { tone: 'down', text: `Semana mais calma: ${people(A.value)} a app, menos ${num(A.prev - A.value)} do que na semana anterior.` }
        : { tone: 'flat', text: `Semana estável: ${people(A.value)} a app, como na semana anterior.` };
  } else headline = { tone: A.value ? 'up' : 'flat', text: A.value ? `${people(A.value)} a app nos últimos 7 dias${A.prev ? ` (na semana anterior, ${num(A.prev)})` : ''}.` : 'Ninguém usou a app nos últimos 7 dias.' };

  // ---------------- o que mudou: até 3 frases, primeiro o que pede ação
  const cand = [];
  const AN = B.anomalies || [];
  const errs = AN.filter((a) => /^new_error:/.test(a.id));
  if (errs.length) cand.push({ p: 0, tone: 'bad', link: '/data#qualidade', text: `${errs.length === 1 ? 'Apareceu um erro novo' : `Apareceram ${num(errs.length)} erros novos`} na app${errs.some((a) => /1\.º dia/.test(a.text_pt || '')) ? `, ${errs.length === 1 ? 'que afeta' : 'que afetam'} quem a abre pela primeira vez` : ''}.` });
  const cf = K.crash_free_sessions_7d;
  if (cf && cf.den >= 20 && cf.value < 0.95) cand.push({ p: 1, tone: 'bad', link: '/data#qualidade', text: `A app fechou sozinha em ${pct(1 - cf.value)} das vezes que foi usada esta semana.` });
  // Só se o GitHub disser 0 nas duas fontes (a resposta pública e os retratos diários): já houve a pública a dizer 0 e os retratos 2
  const byRel = (G && G.history && G.history.byRelease) || {};
  const rel = AN.find((a) => /^release_no_downloads:/.test(a.id) && !(byRel[a.id.split(':')[1]] || []).some((x) => x && x.n > 0));
  if (rel) cand.push({ p: 2, tone: 'warn', text: `A ${relName(rel.id.split(':')[1])} ainda não tem downloads. Vê se o botão de download do site leva a esta versão.` });
  const N7 = tiles[1];
  if (N7.value && N7.prev != null && N7.prev !== N7.value) {
    const r = N7.prev ? N7.value / N7.prev : null;
    cand.push({ p: 3, tone: N7.value > N7.prev ? 'up' : 'down', text: `${plural(N7.value, 'instalação nova', 'instalações novas')} nos últimos 7 dias, ${r != null && r >= 2 && N7.prev >= 20 ? `${one(r)} vezes mais do que na semana anterior` : N7.value > N7.prev ? `mais ${num(N7.value - N7.prev)} do que na semana anterior` : `menos ${num(N7.prev - N7.value)} do que na semana anterior`}.` });
  }
  const spike = AN.find((a) => /^metric_spike:(new_installs|site_visits)@/.test(a.id));
  if (spike) {
    const day = spike.id.split('@')[1];
    cand.push({ p: 4, tone: 'up', text: `${day === today ? 'Hoje' : `A ${dayPt(day)}`} houve um pico de ${spike.metric === 'new_installs' ? 'instalações novas' : 'visitas ao site'}: ${num(spike.observed)}, quando o normal é ${num(spike.expected)}.` });
  }
  if (K.stars && K.stars.d7_added > 0) cand.push({ p: 6, tone: 'up', text: `Ganhaste ${plural(K.stars.d7_added, 'estrela', 'estrelas')} no GitHub esta semana.` });
  if (cf && cf.den >= 20 && cf.value >= 0.95) cand.push({ p: 7, tone: 'up', text: `A app correu sem fechar sozinha em ${pct(cf.value)} das vezes esta semana.` });
  const changes = cand.sort((a, b) => a.p - b.p).slice(0, 3).map(({ p, ...c }) => c);

  // ---------------- depois de instalar (quem instalou na semana anterior: já teve a primeira semana inteira)
  const act = B.funnel && B.funnel.activation;
  let journey = null;
  if (act) {
    const closed = act.steps && act.steps[0] && act.steps[0].n >= 5;
    const st = closed ? act.steps : act.running_steps;
    const w = closed ? act.window : B.window && B.window.running7;
    if (st && st[0] && st[0].n) {
      // The phone's own steps, then the Regions door and the people who played by either door (older briefs have no such fields:
      // then the last step stays the phone's own)
      const reg = act.regions ? (closed ? act.regions.n : act.regions.running_n) : null;
      const played = act.played ? (closed ? act.played.n : act.played.running_n) : null;
      const steps = st.filter((x) => x.id !== 'first_match' || played == null).map((x) => ({ id: x.id, n: x.n }));
      if (reg != null) steps.push({ id: 'regions', n: reg });
      if (played != null) steps.push({ id: 'played', n: played });
      const dr = B.funnel && B.funnel.doors;
      journey = { base: st[0].n, window: w, closed, steps: steps.map((x) => ({ id: x.id, label: STEP[x.id] || x.id, n: x.n, share: x.n / st[0].n })),
        // What the first start's question got (null until an install sends it)
        // Of the new installs of the last 30 days, not of the week above it: said, so 27 under "8 instalaram" doesn't read as wrong
        doors: dr && dr.measured && dr.shown > 0 ? `Na pergunta do primeiro arranque, nos últimos 30 dias: ${plural(dr.shown, 'pessoa viu', 'pessoas viram')}; ${num(dr.regions)} escolheram as regiões, ${num(dr.phone)} o telemóvel, ${num(dr.tour)} a visita e ${num(dr.later)} ficaram para depois.` : null,
        // Beta.13: the running week has today in it, so it is not the cards' "últimos 7 dias"
        // (the 7 complete days); its dates are said, so 1 new on the cards and 2 here don't read as a contradiction
        text: closed ? `${plural(st[0].n, 'pessoa instalou', 'pessoas instalaram')} a app entre ${dayPt(w[0])} e ${dayPt(w[1])} Na primeira semana de uso:`
          : `${plural(st[0].n, 'pessoa instalou', 'pessoas instalaram')} a app de ${dayPt(w[0])} até hoje, ainda a meio da primeira semana. Até agora:` };
      // The two doors side by side, each with its own steps (the same numbers as steps, grouped). Before, the phone's
      // steps came first, so "0 de 19 ligaram o telemóvel" read as the app failing when 15 of 19 had picked regions.
      const stepN = (id) => { const x = st.find((s) => s.id === id); return x ? x.n : null; };
      const regMatch = act.regions ? (closed ? act.regions.match : act.regions.running_match) : null;
      const activated = act.activated ? (closed ? act.activated.n : act.activated.running_n) : null;
      const row = (label, n) => ({ label, n, share: n == null ? null : n / st[0].n });
      journey.opened = row('Abriram a app', st[0].n);
      journey.groups = [
        ...(reg != null ? [{ id: 'regions', title: 'Pelas regiões', rows: [row('Escolheram regiões', reg), ...(regMatch != null ? [row('e jogaram com a app aberta', regMatch)] : [])] }] : []),
        { id: 'phone', title: 'Pelo telemóvel', rows: [row('Ligaram o telemóvel', stepN('phone_seen')), row('Ligaram a proteção', stepN('protected')), row('e jogaram uma partida', stepN('first_match'))] },
      ];
      journey.end = [...(activated != null ? [row('Usaram uma das portas', activated)] : []), ...(played != null ? [row(STEP.played, played)] : [])];
      // When the people who picked regions did it, in days (the counters are kept by day, not by hour)
      const rw = act.regions ? (closed ? act.regions.when : act.regions.running_when) : null;
      if (Array.isArray(rw) && reg) journey.regionsWhen = reg === 1
        ? `Quem escolheu regiões fê-lo ${rw[0] ? 'no dia em que instalou' : rw[1] ? 'no dia seguinte' : 'entre o 2.º e o 6.º dia'} (contado em dias).`
        : `Das ${num(reg)} pessoas que escolheram regiões, ${num(rw[0])} fizeram-no no dia em que instalaram, ${num(rw[1])} no dia seguinte e ${num(rw[2])} entre o 2.º e o 6.º dia (contado em dias).`;
      // 1.1.0: the same in minutes, from the installs that send it (tr_, once, from the first start to the first region rule)
      const rm = act.regions ? (closed ? act.regions.minutes : act.regions.running_minutes) : null;
      const rmN = Array.isArray(rm) ? rm.reduce((s, x) => s + (x || 0), 0) : 0;
      if (rmN) {
        const words = ['em menos de 2 minutos', 'entre 2 e 10 minutos', 'entre 10 e 30 minutos', 'entre 30 minutos e 2 horas', 'depois de 2 horas'];
        const parts = rm.map((x, k) => (x ? `${num(x)} ${words[k]}` : null)).filter(Boolean);
        journey.regionsMinutes = rmN === 1
          ? `Do primeiro arranque à primeira regra das regiões: a única instalação que já manda o tempo (1.1.0 ou mais nova) fê-lo ${words[rm.findIndex((x) => x)]}.`
          : `Do primeiro arranque à primeira regra das regiões, das ${num(rmN)} instalações que já mandam o tempo (1.1.0 ou mais nova): ${parts.length > 1 ? parts.slice(0, -1).join(', ') + ' e ' + parts.at(-1) : parts[0]}.`;
      }
      // The biggest bucket, said for what it is. With the Regions door, "reached the end but no match" is mostly people who picked
      // regions: the block stays in the firewall with the app closed, so they can play without it open (no match is counted then).
      const stk = B.stuck && closed ? B.stuck.buckets.filter((x) => x.id !== 'reached_match' && x.n).sort((a, b) => b.n - a.n)[0] : null;
      const twoDoors = reg != null;
      // The doors said by their numbers: "escolheu regiões ou ligou a proteção" was fixed text, also with 0 on the protection
      const prot = stepN('protected');
      const used = [reg ? `escolheu regiões (${num(reg)})` : null, prot ? `ligou a proteção (${num(prot)})` : null].filter(Boolean).join(' ou ') || 'passou as portas';
      if (stk) journey.note = ({ never_phone: twoDoors ? 'Quem fica pelo caminho fica sobretudo logo no início: abriu a app e não escolheu regiões nem ligou o telemóvel' : 'Quem desiste, desiste sobretudo antes de ligar o telemóvel',
        phone_not_protected: 'Quem fica pelo caminho fica sobretudo depois de ligar o telemóvel e antes de ligar a proteção',
        protected_no_match: twoDoors ? `A maior parte ${used} e não jogou com a app aberta. As regiões ficam bloqueadas com a app fechada, por isso muitos jogam sem a app aberta e essa partida não se conta`
          : 'Quem desiste, desiste sobretudo depois de ligar a proteção e antes de jogar' }[stk.id] || '') + ` (${num(stk.n)} de ${num(st[0].n)}).`;
      // Who opened the app and neither picked regions nor plugged the phone in: the stuck bucket itself, never the base less who
      // used a door (that also took off who plugged the phone in without the protection)
      const nb = B.stuck && closed && twoDoors ? B.stuck.buckets.find((x) => x.id === 'never_phone') : null;
      journey.neither = nb ? nb.n : null;
    }
  }

  // ---------------- o caminho todo, do site a voltar (onde se perde gente). Três blocos com bases
  // diferentes, nunca somados nem divididos entre si: o site e o GitHub não sabem quem instala (sem ID, por escolha).
  const ret = (k) => { const r = K[k]; return r && r.den ? { n: r.num, of: r.den, share: r.value } : null; };
  const d1 = ret('retention_d1'), d7r = ret('retention_d7'), d30 = ret('retention_d30');
  const clk = K.site_download_clicks ? K.site_download_clicks.d7 ?? null : null;
  const path = { before: [
    { label: 'Visitas ao site', n: sv.d7 ?? null },
    { label: 'Cliques em Download', n: clk, rate: sv.d7 >= 20 && clk != null ? clk / sv.d7 : null },
    { label: 'Downloads da app', n: dl.d7 ?? null, note: 'todas as origens' },
    { label: 'Instalações novas', n: NI.d7 ?? null, note: NI.from ? `1.ª abertura; ${num(NI.with_stats_d7)} com estatísticas` : 'com estatísticas' }] };
  if (journey) path.after = { text: journey.text.replace(/ Na primeira semana de uso:| Até agora:/, ''), base: journey.base,
    steps: [journey.opened, ...journey.end].filter((x) => x && x.n != null) };
  // Each with its own window; the day after also of the newest installs (14 days), which the 30 days can hide
  const d1n = ret('retention_d1_14d');
  if (d1 || d7r || d30) path.back = [...(d1 ? [{ label: 'Voltaram no dia seguinte', ...d1, note: `últimos 30 dias${d1n ? `; dos últimos 14, ${num(d1n.n)} de ${num(d1n.of)}` : ''}` }] : []),
    ...(d7r ? [{ label: 'Voltaram na segunda semana', ...d7r, note: 'dias 7 a 13; últimos 30 dias' }] : []),
    // A month on (day 30 to 36), of the installs of 37 to 59 days ago: its own base, said under it
    ...(d30 ? [{ label: 'Voltaram passado um mês', ...d30, note: 'dias 30 a 36; instalaram há 37 a 59 dias' }] : [])];
  // One plain sentence per block, only with enough people to mean something
  path.lines = [];
  if (sv.d7 >= 20 && clk != null) path.lines.push(clk ? `Das visitas ao site, 1 em cada ${num(Math.max(1, Math.round(sv.d7 / clk)))} acaba num clique em Download.` : 'Nenhuma visita ao site acabou num clique em Download.');
  if (journey && journey.base >= 5 && journey.neither) path.lines.push(`${num(journey.neither)} de ${num(journey.base)} abriram a app e não escolheram regiões nem ligaram o telemóvel.`);
  else if (journey && journey.base >= 5 && journey.neither == null) { const u = journey.end.find((x) => x.label === 'Usaram uma das portas'); if (u && u.n < journey.base) path.lines.push(`${num(journey.base - u.n)} de ${num(journey.base)} abriram a app e não usaram nenhuma das portas.`); }
  if (d1 && d1.of >= 5) path.lines.push(`${num(d1.n)} de ${num(d1.of)} voltaram a abrir a app no dia seguinte (instalaram nos últimos 30 dias)${d1n ? `; dos últimos 14 dias, ${num(d1n.n)} de ${num(d1n.of)}` : ''}.`);

  // ---------------- as páginas do site que trazem gente, as línguas e os países (últimos 7 dias completos)
  const P7 = (B.acquisition && B.acquisition.top_site_pages_d7) || null;
  const pages = P7 ? P7.filter((r) => r.views || r.download_clicks).slice(0, 6).map((r) => ({ ...pageName(r.page), page: r.page, views: r.views, clicks: r.download_clicks })) : null;
  // The languages from every visit of the 7 days (site_langs_d7), never from the 10 biggest pages: a language with many small
  // pages (Turkish, Russian) was left short or out. A brief without it shows no languages rather than wrong ones.
  const LG = (B.acquisition && B.acquisition.site_langs_d7) || null;
  let langs = null;
  if (LG && LG.length) {
    const LN = { en: 'Inglês', 'pt-br': 'Português', es: 'Espanhol', ru: 'Russo', tr: 'Turco', de: 'Alemão', pl: 'Polaco' };
    const tot = sum(LG.map((x) => x.n));
    langs = LG.filter((x) => x.n > 0).map((x) => ({ name: LN[x.lang] || x.lang, n: x.n, share: tot ? x.n / tot : 0 })).sort((a, b) => b.n - a.n);
  }
  // Country shares are of every visit of the same 7 days (kpis.site_visits.d7), not of the 10 countries the brief lists
  const C7 = (B.acquisition && B.acquisition.top_site_countries_d7) || null;
  const ctot = C7 ? Math.max(sum(C7.map((x) => x.n)), sv.d7 || 0) : 0;
  const countries = C7 && ctot ? C7.slice(0, 6).map((x) => ({ name: countryName(x.country), n: x.n, share: x.n / ctot })) : null;

  // ---------------- como chegam (contagens dos últimos 7 dias; o site não sabe quem instala, por isso não se ligam entre si)
  // Beta.13 (33 visits, 0 clicks and 6 downloads read as one funnel): two groups, never one funnel. The downloads come from every
  // origin (the README, GitHub itself, the app updating itself), so they can be more than the site's clicks
  const upd = dl.app_updates_d7 || 0;
  const arrive = [
    { title: 'No site', rows: [
      { label: 'Visitas ao site', n: sv.d7 ?? null },
      { label: 'Cliques em Download', n: K.site_download_clicks ? K.site_download_clicks.d7 ?? null : null }] },
    { title: 'No GitHub e na app', rows: [
      { label: 'Downloads da app', n: dl.d7 ?? null, note: `De todas as origens, não só do site${upd ? `; ${plural(upd, 'foi a app a atualizar-se', 'foram a app a atualizar-se')}` : ''}.` },
      { label: 'Instalações novas', n: NI.d7 ?? null, note: NI.from ? `Primeira abertura da app; ${num(NI.with_stats_d7)} com estatísticas.` : 'Só as que enviam estatísticas.' }] },
  ];
  const d7w = B.window && B.window.d7;
  const cap = d7w ? `Últimos 7 dias completos, de ${dayPt(d7w[0])} a ${dayPt(d7w[1])}, comparados com os 7 dias antes. Hoje fica de fora até acabar. Toca num número para o ver dia a dia.`
    : 'Últimos 7 dias, comparados com os 7 dias antes. Toca num número para o ver dia a dia.';
  const rate = K.site_download_clicks && K.site_download_clicks.rate_d7;
  const refsSrc = B.acquisition && (B.acquisition.top_site_refs_d7 || B.acquisition.top_github_refs_14d) || [];
  const refs = [];
  for (const r of refsSrc) { const name = hostName(r.host); const o = refs.find((x) => x.name === name); if (o) o.n += r.n; else refs.push({ name, n: r.n }); }
  refs.sort((a, b) => b.n - a.n);
  // 1.2.4: clicks on the download links that name where they were put; null before the Worker counts them (no group shown)
  const LK = B.acquisition && B.acquisition.download_link_clicks_d7;
  const links = Array.isArray(LK) ? LK.filter((x) => x.n > 0).map((x) => ({ name: placeName(x.from), n: x.n })).sort((a, b) => b.n - a.n) : null;
  const refTotal = sum(refs.map((x) => x.n));
  for (const r of refs) r.share = refTotal ? r.n / refTotal : 0;

  // ---------------- agora (o sinal ao vivo, de 10 em 10 min)
  const lv = K.live_now || {};
  const now = L ? L.now : lv.value ?? null;
  // 14 Dec.: also the apps open with no ID (the last complete half hour), so the top counts who sends no stats too
  const ow = openWindow(B);
  const live = { stale: noIdStale, staleText: noIdStale ? `sem dados há ${span(staleMin)}` : null,
    now, inGame: L ? L.inGame : lv.in_game ?? null, protectedN: L ? L.protectedN : lv.protected ?? null,
    // 16 Dec.: every app open (kpis.people.peak_today: the open windows or the live count), the part with stats apart
    peakTodayStats: lv.peak_today != null || now != null ? Math.max(lv.peak_today || 0, now || 0) : null,
    peakToday: atOnce(K.people ? K.people.peak_today : null, lv.peak_today != null || now != null ? Math.max(lv.peak_today || 0, now || 0) : null),
    openWin: ow ? ow.n : null, openAt: ow ? ow.at : null, open: openAll(ow ? ow.n : null, now) };

  // ---------------- versões e vídeos no gráfico (só os dos dias mostrados)
  const markers = (G && Array.isArray(G.releases) ? G.releases.map((r) => ({ date: r.date, kind: 'release', label: `Saiu a ${relName(r.tag)}` })) : [])
    .concat((G && Array.isArray(G.annotations) ? G.annotations : []).filter((a) => a.kind !== 'release').map((a) => ({ date: a.date, kind: a.kind, label: a.label })))
    .filter((m) => m.date && days.includes(m.date));

  // ---------------- a app a funcionar: as sessões sem crash dos 7 dias completos, sempre à vista (antes só
  // numa frase do topo, e só quando entrava nas 3)
  const quality = cf && cf.den ? { crashFree: { value: cf.value, sessions: cf.den, crashes: cf.den - cf.num },
    text: cf.den - cf.num ? `A app fechou sozinha ${plural(cf.den - cf.num, 'vez', 'vezes')} em ${plural(cf.den, 'sessão', 'sessões')}.` : `Nenhum crash em ${plural(cf.den, 'sessão', 'sessões')}.` } : null;

  const at = B.generated_at ? new Date(B.generated_at) : null;
  // ---------------- the five numbers of the week, each with its unit, its days and its base
  const five = fiveNumbers({ B, NI, journey, quality });
  const updated = at ? new Intl.DateTimeFormat('pt-PT', { timeZone: 'Europe/Lisbon', hour: '2-digit', minute: '2-digit' }).format(at) : null;
  return { empty: !anyData, status, headline, tiles, changes, journey, five, wins: wins(B.totals, K.people, noIdStale, K.live_now), arrive, cap, rate, refs: refs.slice(0, 5), links, live, markers, updated, path, pages, langs, countries, quality,
    counting: counting(B.counting, today, L, newShare(B, all, cut, NI.from)),
    open: B.counting && B.counting.counted ? openNow(B.counting.counted.app_open, B.counting.counted.update_checks, { ...B.series, new_installs: NI.series }, today, NI.from) : null };
}

/**
 * The five numbers of the week (16 Dec.), one unit each, said with its days and its base: the new installs (first opens), the active
 * installs with stats (counted, no estimate), who used a door and who played in their first week (the same cohort as "Depois de
 * instalar") and the sessions without a crash. A number with no source is left out, never 0. Null with none.
 */
export function fiveNumbers({ B, NI, journey, quality }) {
  const K = B.kpis || {}, w7 = B.window && B.window.d7;
  const days = (w) => (w ? `${dayPt(w[0])} a ${dayPt(w[1])}` : 'últimos 7 dias');
  const of = (n, base) => (base >= 10 ? `${Math.round((100 * n) / base)}%` : `${num(n)} de ${num(base)}`);
  const out = [];
  const none = (id, label, sub) => ({ id, text: 'Sem dados', label, sub, none: true });
  out.push(NI.d7 == null ? none('new', 'Instalações novas', days(w7)) : { id: 'new', text: num(NI.d7), label: 'Instalações novas', sub: `${NI.from ? '1.ª abertura' : 'com estatísticas'}, ${days(w7)}${NI.from ? `; ${num(NI.with_stats_d7)} com estatísticas` : ''}` });
  const ai = K.active_installs;
  out.push(!ai || ai.d7 == null ? none('active', 'Instalações com estatísticas', days(w7)) : { id: 'active', text: num(ai.d7), label: 'Instalações com estatísticas', sub: `instalações diferentes, ${days(w7)}; sem estimativa` });
  // The two of the first week: with no cohort yet, both are said as no data (the card always has its five places)
  const cw = journey && journey.window ? (journey.closed ? `instalaram de ${days(journey.window)}` : `instalaram de ${dayPt(journey.window[0])} até hoje`) : null;
  const u = cw ? journey.end.find((x) => x.label === 'Usaram uma das portas') : null, p = cw ? journey.end.find((x) => x.label === STEP.played) : null;
  {
    out.push(!u || u.n == null ? none('activated', 'Usaram uma porta na 1.ª semana', 'ainda ninguém teve a 1.ª semana') : { id: 'activated', text: of(u.n, journey.base), label: 'Usaram uma porta na 1.ª semana', sub: `regiões ou proteção; ${num(u.n)} de ${num(journey.base)} com estatísticas que ${cw}` });
    out.push(!p || p.n == null ? none('played', 'Jogaram com a app aberta na 1.ª semana', 'ainda ninguém teve a 1.ª semana') : { id: 'played', text: of(p.n, journey.base), label: 'Jogaram com a app aberta na 1.ª semana', sub: `${num(p.n)} de ${num(journey.base)} com estatísticas que ${cw}` });
  }
  const c = quality && quality.crashFree;
  out.push(!c ? none('crash', 'Sessões sem crash', `${days(w7)}: nenhuma sessão de quem envia estatísticas`) : { id: 'crash', text: `${num(c.sessions - c.crashes)} de ${num(c.sessions)}`, label: 'Sessões sem crash', sub: `${days(w7)}, de quem envia estatísticas` });
  return out.every((x) => x.none) ? null : out;
}

// The versions shown one by one, the newest first; the rest in one line, so the list adds up to every download (it stopped at 12)
export const VERSIONS_SHOWN = 12;
/** The downloads per version: the newest VERSIONS_SHOWN by date, then "Outras versões (n)" with the rest added up. */
export function byVersion(list) {
  const l = list.map((r) => ({ name: relName(r.version), date: r.date, n: r.exe || 0 }))
    .sort((a, b) => (a.date === b.date ? (a.name < b.name ? 1 : -1) : !a.date ? 1 : !b.date ? -1 : a.date < b.date ? 1 : -1));
  if (l.length <= VERSIONS_SHOWN) return l;
  const rest = l.slice(VERSIONS_SHOWN);
  return [...l.slice(0, VERSIONS_SHOWN), { name: `Outras versões (${rest.length})`, date: null, n: rest.reduce((a, x) => a + x.n, 0), rest: true }];
}

/** As apps abertas da última meia hora completa no brief ({ n, at }), ou null sem o bloco ou sem a tabela. */
export function openWindow(B) {
  const O = B && B.counting && B.counting.counted ? B.counting.counted.app_open : null;
  return O && O.reason !== 'table_missing' && O.last_window && O.last_window.n != null ? { n: O.last_window.n, at: O.last_window.at } : null;
}
/** Apps abertas agora: as da última meia hora completa, nunca menos do que as com estatísticas ao vivo. Null sem as primeiras. */
export const openAll = (win, withStats) => (win == null ? null : Math.max(win, withStats || 0));
/** Os sinais sem ID (apps abertas) a chegar: alguma na última hora completa (a saúde do brief, freshness.no_id). */
export const noIdFlowing = (fresh) => !!(fresh && fresh.no_id && (fresh.no_id.open_last_hour || 0) > 0);
/** O máximo de hoje ao mesmo tempo, com e sem estatísticas: o maior das janelas e do ao vivo, nunca menos do que as com estatísticas. */
export const atOnce = (all, withStats) => (all == null && withStats == null ? null : Math.max(all || 0, withStats || 0));
/** A linha "Hoje" do Resumo: "Pico de apps abertas hoje: 4, 1 com estatísticas" (o nome de todo o lado: apps abertas). */
export function atOnceToday(all, withStats) {
  const n = atOnce(all, withStats);
  return { pre: 'Pico de apps abertas hoje:', text: dash(n), label: n != null && withStats != null ? `, ${statsPart(withStats)}` : '' };
}
/** A linha curta do recorde de apps abertas: os dias que ele não conta. */
export const RECORD_SKIP_NOTE = 'Exclui o dia de cada lançamento e o seguinte (atividade de teste).';

/**
 * Onde fica o balão de um gráfico, inteiro dentro da parte visível da janela e sem encolher: centrado no ponto (x, na horizontal),
 * encostado à esquerda quando não cabe à direita (e à direita quando não cabe à esquerda), com o fundo em y (por cima do ponto);
 * sem espaço por cima, desce até ao topo da janela. x e y na janela; vw e vh a parte visível (clientWidth e clientHeight, sem a
 * barra de deslocação); w e h o tamanho do balão; sx e sy o deslocamento da página. Dá { left, top } na página.
 */
export function tipPlace({ x, y, w, h, vw, vh = Infinity, sx = 0, sy = 0, m = 8 }) {
  const left = Math.max(m, Math.min(vw - w - m, x - w / 2));
  const top = Math.max(m, Math.min(vh - h - m, y - h));
  return { left: left + sx, top: top + sy };
}
/** A parte com estatísticas das apps abertas: "1 com estatísticas", "87 com estatísticas"; 0 ou nenhuma conhecida (os relatórios atrasados) é "nenhuma com estatísticas" (17 dez.). */
export const statsPart = (n) => (n ? `${num(n)} com estatísticas` : 'nenhuma com estatísticas');
/** "3 apps abertas agora · 1 com estatísticas" (o "agora" do topo, 14 dez.). */
export function openLine(all, withStats) {
  return `${all === 1 ? 'app aberta' : 'apps abertas'} agora · ${statsPart(withStats)}`;
}

// The legend of the two parts of each bar of "Apps usadas por dia" (said what each number counts)
export const PEOPLE_LEGEND = [
  { part: 'all', text: 'Apps usadas: as procuras de atualizações de cada dia, mais as versões antigas com estatísticas, mais as primeiras aberturas (desde a 1.2.3), menos os teus PCs e as máquinas de teste que enviaram nesse dia (cada um tira 1). Sem ID: são apps, não pessoas.' },
  { part: 'stats', text: 'Com estatísticas: as instalações que escolheram Enviar.' },
];
// The legend of "Instalações novas": the first opens, and inside them the new installs that send stats
export const NEW_LEGEND = [
  { part: 'all', text: 'Instalações novas: as primeiras aberturas da app (1.2.3 ou mais nova, sem ID), também de quem não envia estatísticas. Contam também as máquinas de teste (uma VM limpa não tem marca): num dia de release com instalações de teste, o número fica um pouco acima. Antes de haver essa contagem, só as com estatísticas.' },
  { part: 'stats', text: 'Com estatísticas: as novas que escolheram Enviar.' },
];

/**
 * The part of the new installs that sends stats, counted: of the complete days since the first opens were counted, the new installs
 * with stats against the first opens of the same days ({ from, to, first, withStats, text }). Null before there are first opens.
 * It replaces the estimate from "the part that sends stats" (install-days with stats ÷ update checks), which measured the old installs'
 * days of use, with the developer's checks in its base, and not the new installs.
 */
export function newShare(B, all, cut, from) {
  const S = B.series || {}, F = S.first_opens, E = S.new_installs || [];
  const i = from ? all.indexOf(from) : -1;
  if (!Array.isArray(F) || i < 0 || i >= cut) return null;
  const first = F.slice(i, cut).reduce((a, x) => a + (x || 0), 0), withStats = Math.min(first, E.slice(i, cut).reduce((a, x) => a + (x || 0), 0));
  if (!first) return null;
  return { from, to: all[cut - 1], first, withStats,
    text: first >= 10 ? `${Math.round((100 * withStats) / first)}% (${num(withStats)} de ${num(first)})` : `${num(withStats)} de ${num(first)}`,
    note: 'Por isso os números "com estatísticas" (à esquerda, no Impacto, nas versões e nos países) são só uma parte de quem usa a app. Não se estima o resto: as procuras de atualizações são por dia e sem ID, não pessoas. As primeiras aberturas contam também as máquinas de teste (uma VM limpa não tem marca), por isso num dia de release com instalações de teste esta parte fica um pouco abaixo da real.' };
}

/**
 * The apps used a day of the tile: the average of the 7 complete days of the same bars the chart draws (with the first opens). The
 * week before is compared only on the same basis: while it has days from before the first opens were counted, the brief's averages
 * without them (P.d7_avg against P.prev7_avg) are said in the sub, and there is no arrow.
 */
export function appsAvg(P, list, cut, firstFrom) {
  const l = Array.isArray(list) ? list.slice(Math.max(0, cut - 7), cut).filter((x) => x != null) : [];
  const shown = l.length ? Math.round((10 * l.reduce((a, x) => a + x, 0)) / l.length) / 10 : P.d7_avg;
  if (P.avg_with_first_opens !== false || !firstFrom) return { value: shown, prev: P.prev7_avg, sub: 'média por dia; sinais sem ID, não pessoas' };
  const back = new Date(Date.parse(firstFrom + 'T00:00:00Z') + 14 * 864e5).toISOString().slice(0, 10);
  return { value: shown, prev: null,
    sub: P.d7_avg == null || P.prev7_avg == null ? `média por dia, sinais sem ID; sem comparação até ${dayPt(back)}`
      : `média por dia, sinais sem ID; sem as 1.ªs aberturas, ${one(P.d7_avg)} contra ${one(P.prev7_avg)} na semana anterior (tudo comparável a partir de ${dayPt(back)})` };
}

/**
 * The new installs of the page, one unit for every number: per day the first opens (series.first_opens) from the first day they were
 * counted, before it (and on a day with fewer first opens) the new installs with stats. d7 and prev7 are the 7 complete days and the
 * 7 before; prev7 is null while the week before has days from before the first opens were counted (the two would not be the same
 * thing). today, with_stats_d7 and from (the first day with first opens, null without them). <all> the brief's days, <cut> where
 * today begins.
 */
export function newInstalls(B, all, cut) {
  const K = B.kpis || {}, S = B.series || {}, E = S.new_installs || [], F = Array.isArray(S.first_opens) ? S.first_opens : null;
  // Only a complete day counts as the start: first opens today alone leave the week as it was (today is said apart)
  const f0 = F ? F.findIndex((x) => x > 0) : -1, fi = f0 >= 0 && f0 < cut ? f0 : -1;
  const from = fi >= 0 ? all[fi] : null;
  const series = all.map((d, i) => (E[i] == null && (!F || i < fi) ? null : fi >= 0 && i >= fi ? Math.max(E[i] || 0, F[i] || 0) : E[i] ?? null));
  const win = (a, b) => { const l = series.slice(Math.max(0, a), Math.max(0, b)); return l.length && l.some((x) => x != null) ? l.reduce((s, x) => s + (x || 0), 0) : null; };
  const ws = (a, b) => E.slice(Math.max(0, a), Math.max(0, b)).reduce((s, x) => s + (x || 0), 0);
  const d7 = win(cut - 7, cut), comparable = fi < 0 || fi <= cut - 14;
  const NI = K.new_installs || {}, fo = K.people ? K.people.first_opens_today : null;
  const today = f0 >= 0 && fo != null ? Math.max(NI.today || 0, fo) : NI.today ?? null;
  const withStats = ws(cut - 7, cut);
  const sub = fi < 0 ? null : !comparable ? `${num(withStats)} com estatísticas; sem comparação: só desde ${dayPt(from)} se contam todas`
    : `${num(withStats)} com estatísticas`;
  return { from, series, d7: fi < 0 ? NI.d7 ?? d7 : d7, prev7: fi < 0 ? NI.prev7 ?? null : comparable ? win(cut - 14, cut - 7) : null, today, with_stats_d7: fi < 0 ? NI.d7 ?? null : withStats, comparable, sub };
}
/** Um número sem fonte é "-", nunca 0 inventado. */
export const dash = (v) => (v == null ? '-' : num(v));
/** As primeiras aberturas de um dia: "-" antes de haver contagem, "100+" a partir de 100. */
export const firstOpens = (n) => (n == null ? '-' : n >= 100 ? '100+' : num(n));
const MESES = ['janeiro', 'fevereiro', 'março', 'abril', 'maio', 'junho', 'julho', 'agosto', 'setembro', 'outubro', 'novembro', 'dezembro'];
const dayLong = (d) => { const [, m, x] = String(d).split('-'); return `${+x} de ${MESES[+m - 1]}`; };

/**
 * O que motiva, no topo, só com números reais (o brief's totals e kpis.people): instalações desde o início, downloads do GitHub,
 * países, os recordes e o próximo marco; e o dia de hoje (pessoas, novas, pico). Sem dados, "-" (nunca 0). Null sem o bloco
 * (um brief antigo). Com os dados parados, o de hoje fica de fora (seria um 0 falso).
 */
export function wins(T, P, stale = false, LV = null) {
  if (!T) return null;
  const ie = T.installs_ever || {}, M = T.milestone || {}, rp = T.record_people_day || {}, ro = T.record_at_once || {};
  const cards = [
    { id: 'installs', label: 'Instalações desde o início', n: ie.value ?? null, text: dash(ie.value),
      sub: ie.since ? `contadas desde ${dayPt(ie.since)}${ie.first_opens_from ? `; desde ${dayPt(ie.first_opens_from)} também quem não envia estatísticas` : ''}` : 'ainda sem instalações contadas' },
    { id: 'downloads', label: 'Downloads do GitHub', n: T.downloads_ever ? T.downloads_ever.value ?? null : null, text: dash(T.downloads_ever && T.downloads_ever.value),
      sub: `todas as versões, desde o início${T.downloads_ever && T.downloads_ever.as_of ? `, contados às 3 da manhã de ${dayPt(T.downloads_ever.as_of)}` : ''}; contam também atualizações e robôs` },
    { id: 'countries', label: 'Países', n: T.countries_ever ? T.countries_ever.value ?? null : null, text: dash(T.countries_ever && T.countries_ever.value),
      sub: 'de quem envia estatísticas' },
    { id: 'record_day', label: 'Recorde num dia', n: rp.n ?? null, text: dash(rp.n), sub: rp.day ? `pessoas com estatísticas a ${dayPt(rp.day)}` : 'ainda sem recorde' },
    // 16 Dec.: every app open, never on a release day or the next (the install tests' VMs, totals.js recordSkip)
    { id: 'record_once', label: 'Recorde de apps abertas', n: ro.n ?? null, text: dash(ro.n), sub: ro.at ? `com e sem estatísticas, a ${dayPt(String(ro.at).slice(0, 10))}` : 'ainda sem recorde', note: RECORD_SKIP_NOTE },
  ];
  let goal = null;
  if (M.next != null && ie.value != null) {
    const from = M.prev ?? 0;
    goal = { next: M.next, left: M.left, share: Math.max(0, Math.min(1, (ie.value - from) / (M.next - from))),
      text: `Próximo marco: ${num(M.next)} instalações. ${M.left === 1 ? 'Falta 1' : `Faltam ${num(M.left)}`}.`,
      sub: M.prev != null && M.prev_on ? `Passaste as ${num(M.prev)} a ${dayLong(M.prev_on)}.` : null };
  }
  const today = P && !stale ? [
    { label: 'apps usadas hoje, até agora', text: dash(P.today) },
    { label: `${P.first_opens_today === 1 ? 'instalação nova' : 'instalações novas'} hoje (1.ª abertura)`, text: firstOpens(P.first_opens_today) },
    // 16 Dec.: every app open (the open windows or the live count, kpis.people), with the part with stats said
    atOnceToday(P.peak_today, LV ? LV.peak_today : null),
  ] : null;
  return { cards, goal, today };
}

/**
 * 1.1.0: o contado e o estimado, separados. O contado: as procuras de atualizações por dia (só a 1.1.0 ou mais nova, sem ID),
 * o ao vivo e as instalações com estatísticas, os downloads do GitHub por versão. O estimado, com a conta à vista: todos = com
 * estatísticas ÷ "parte que manda estatísticas" (a dos 14 dias completos antes de hoje). Null quando o servidor ainda não manda o bloco.
 */
export function counting(C, today, L = null, NS = null) {
  if (!C || !C.counted || !C.estimated) return null;
  const U = C.counted.update_checks || {}, days = U.days || [];
  const cut = days.length && days.at(-1) === today ? days.length - 1 : days.length;
  const series = days.slice(0, cut).map((date, i) => ({ date, v: U.total ? U.total[i] ?? null : null }));
  const I = C.counted.installs_with_stats || {}, E = C.estimated, S = E.stats_share_14d || {};
  const liveNow = L && L.now != null ? L.now : C.counted.live_with_stats ? C.counted.live_with_stats.value : null;
  const share = S.value != null && S.value > 0 ? S.value : null;
  const est = (n) => (share && n != null ? Math.max(n, Math.round(n / share)) : null);   // never fewer than counted
  return {
    noTable: U.reason === 'table_missing',
    checks: { series, yesterday: U.yesterday ?? null, today: U.today ?? null, atCap: U.at_cap || [], cap: U.cap ?? null, any: series.some((p) => p.v) || !!U.today },
    live: liveNow,
    installs: { today: I.today ?? null, yesterday: I.yesterday ?? null, d7: I.d7 ?? null, d30: I.d30 ?? null },
    downloads: byVersion(C.counted.github_downloads_by_version || []),
    share: share ? { value: share, num: S.num, den: S.den, from: S.from, to: S.to, low: !!S.low_n, over: S.over_reason === 'installs_without_checks' } : null,
    // o ao vivo de todos pela mesma razão, com o número de agora (o /api/live, que a página lê a cada minuto)
    est: { live: est(liveNow), d7: E.d7_all ?? est(I.d7), d30: E.d30_all ?? est(I.d30) },
    pct: share ? pct(share) : null,
    // 16 Dec.: with the first opens counted, the part of the new installs that sends stats, counted (no estimate)
    newShare: NS,
  };
}

const HM = new Intl.DateTimeFormat('pt-PT', { timeZone: 'Europe/Lisbon', hour: '2-digit', minute: '2-digit' });
const DIA = new Intl.DateTimeFormat('en-GB', { timeZone: 'Europe/Lisbon', weekday: 'short', day: 'numeric', month: 'numeric' });
const SEM = { Sun: 'dom.', Mon: 'seg.', Tue: 'ter.', Wed: 'qua.', Thu: 'qui.', Fri: 'sex.', Sat: 'sáb.' };
/** Uma hora ISO em "21:30" (hora de Lisboa). */
export const hm = (t) => HM.format(new Date(t));
/** A meia hora que começa em <t>: "21:00–21:30" (hora de Lisboa). */
export const halfHour = (t) => `${hm(t)}–${hm(Date.parse(t) + 1800_000)}`;
/** O dia de uma hora ISO, em Lisboa: "qua. 3/12" (sem o dia da semana com short: "3/12"). */
export const dayOf = (t, short = false) => {
  const p = Object.fromEntries(DIA.formatToParts(new Date(t)).map((x) => [x.type, x.value]));
  return short ? `${+p.day}/${+p.month}` : `${SEM[p.weekday] || p.weekday} ${+p.day}/${+p.month}`;
};

/**
 * 1.2.0: as apps abertas agora, do sinal de 30 em 30 minutos (sem ID: uma app = um sinal por meia hora). O número é o da última
 * meia hora completa; o pico é o de hoje (dia UTC); o gráfico tem as meias horas dos 7 dias antes de hoje até à última completa. A
 * tabela põe lado a lado, dia a dia, os downloads do GitHub, as instalações novas com estatísticas, as procuras de atualizações e o
 * pico de apps abertas, para se ver o funil. Null quando o servidor ainda não manda o bloco.
 */
export function openNow(O, U, series, today, newFrom = null) {
  if (!O) return null;
  const missing = O.reason === 'table_missing';
  const from = O.series && O.series.from ? Date.parse(O.series.from) : null;
  const pts = !missing && from != null ? (O.series.n || []).map((v, i) => ({ at: new Date(from + i * 1800_000).toISOString(), v })) : [];
  // o pico de cada dia UTC, das meias horas desse dia que já acabaram
  const peakOf = new Map();
  for (const p of pts) { const d = p.at.slice(0, 10); if (p.v != null) peakOf.set(d, Math.max(peakOf.get(d) ?? 0, p.v)); }
  const S = series || {}, sd = S.days || [];
  const at = (list, d) => { const i = sd.indexOf(d); return i >= 0 && Array.isArray(list) ? list[i] ?? null : null; };
  const ud = U && U.days ? U.days : [];
  const checks = (d) => { const i = ud.indexOf(d); return i >= 0 && U.total ? U.total[i] ?? null : null; };
  const days = [];
  for (let k = 7; k >= 0; k--) {
    const d = new Date(Date.parse(today + 'T00:00:00Z') - k * 864e5).toISOString().slice(0, 10);
    days.push({ date: d, today: k === 0, downloads: at(S.exe_downloads, d), fresh: at(S.new_installs, d), checks: checks(d), peak: missing ? null : peakOf.has(d) ? peakOf.get(d) : null });
  }
  const any = pts.some((p) => p.v);
  return {
    missing, any,
    now: missing ? null : O.last_window.n, at: O.last_window.at,
    running: O.current_window ? O.current_window.n : null,
    peak: O.peak_today.n, peakAt: O.peak_today.at,
    series: pts, atCap: O.at_cap || [], cap: O.cap ?? null, days, newFrom,
    // o funil dos 7 dias completos: downloads, novas com estatísticas e o pico mais alto de apps abertas
    week: { downloads: days.filter((x) => !x.today && x.downloads != null).reduce((s, x) => s + x.downloads, 0),
      fresh: days.filter((x) => !x.today).reduce((s, x) => s + (x.fresh || 0), 0),
      checks: days.filter((x) => !x.today).reduce((s, x) => s + (x.checks || 0), 0),
      peak: missing ? null : Math.max(0, ...days.filter((x) => !x.today).map((x) => x.peak || 0)) },
  };
}

// ------------------------------------------------ a release marcada Latest sem a assinatura do projeto
// O cron (src/release-watch.js) confere a cada 10 minutos a release que o GitHub marca Latest; /api/release-check dá a última
// resposta. Com ok false, a página põe uma faixa vermelha no topo com o porquê, dito aqui em frases.
const RELEASE_WHY = {
  'none': () => 'Nenhuma release está marcada Latest no GitHub.',
  'no-tag': () => 'A release marcada Latest não tem uma tag de versão.',
  'no-digest': (t) => `O GitHub não dá o SHA-256 do Pickroute.exe da ${t}.`,
  'outside': (t) => `Os ficheiros da ${t} apontam para fora da release.`,
  'big': (t) => `O .sha256 ou o .sig da ${t} passa de 4 KB.`,
  'swapped': (t) => `O Pickroute.exe da ${t} não é o que o .sha256 diz: pode ter sido trocado.`,
  'unsigned': (t) => `A ${t} não está assinada com a chave do projeto: a app recusa-a e o exe pode não ser nosso.`,
};
/** { title, text } da faixa, ou null quando a release está bem ou ainda não foi conferida. */
export function releaseAlert(w) {
  if (!w || w.ok !== false) return null;
  const t = w.tag || 'release';
  const why = String(w.why || '');
  const text = why.startsWith('missing:') ? `A ${t} não tem ${why.slice(8).split(',').join(', ')}.` : (RELEASE_WHY[why] || (() => 'A verificação falhou.'))(t);
  return {
    title: 'A release Latest do GitHub não passa na verificação',
    text: `${text} Os botões do site dão a versão do site/release.json, não esta. Vê a release no GitHub e o registo de segurança da conta; o que fazer está em docs/RELEASING.md.`,
  };
}
