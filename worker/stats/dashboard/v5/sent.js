// O cartão "Enviados pela app" do Resumo: quantos problemas e ideias chegaram pelo formulário da app e quantos relatórios de crash,
// nos últimos 30 dias (/api/sent), com a ligação para cada página. Aparece sempre, também sem sessões e quando a contagem falha.
// Só números: o que vem da resposta passa por count() e nunca entra no HTML como texto.
import { num } from './model.js';

/** Um número inteiro e não negativo, ou null quando a resposta não traz um. */
export const count = (v) => (typeof v === 'number' && Number.isFinite(v) && v >= 0 ? Math.floor(v) : null);
const sum = (o, keys) => {
  if (!o || typeof o !== 'object') return null;
  const l = keys.map((k) => count(o[k]));
  return l.some((x) => x == null) ? null : l.reduce((a, b) => a + b, 0);
};

/** Os três números do cartão a partir da resposta de /api/sent (ou null quando falhou): cada um null quando não se leu. */
export function sentCounts(S) {
  const f = S && S.feedback, c = S && S.crashes;
  return {
    problems: count(f && f.problem),
    ideas: count(f && f.idea),
    crashes: sum(c, ['dotnet', 'native', 'hang']),
  };
}

/** O HTML do cartão. <S>: a resposta de /api/sent, ou null quando o pedido falhou. */
export function sentHtml(S) {
  const n = sentCounts(S);
  const cell = (v, label, sub, href) => `<div class="ps"><span class="ps-n">${num(v)}</span><span class="ps-l"><a href="${href}">${label}</a></span><span class="ps-s">${sub}</span></div>`;
  const failed = n.problems == null && n.ideas == null && n.crashes == null;
  return `<h2>Enviados pela app</h2><p class="lead">Últimos 30 dias</p>
    <div class="pr">${cell(n.problems, 'Problemas', 'pelo formulário Report a problem', '/feedback')}${cell(n.ideas, 'Ideias', 'pelo mesmo formulário', '/feedback')}${cell(n.crashes, 'Crashes', 'relatórios de quando a app fechou sozinha', '/crashes')}</div>
    ${failed ? '<p class="none">Não deu para ler as contagens agora. As páginas abrem na mesma.</p>' : ''}
    <p class="note">Cada texto, inteiro e com o .zip quando o há, em <a href="/feedback">Problemas</a>; os relatórios de crash em <a href="/crashes">Crashes</a>.</p>`;
}
