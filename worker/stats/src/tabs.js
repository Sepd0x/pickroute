// The tabs at the top of every dashboard page, in the same order everywhere. The static pages (dashboard/v5, sug, v4) carry the same
// list written out in their HTML (test/abas-feedback.test.mjs checks they match); the pages made here (/feedback, /crashes) use topBar.

export const TABS = [
  { href: '/dashboard', name: 'Resumo' },
  { href: '/sugestoes', name: 'Sugestões' },
  { href: '/feedback', name: 'Problemas', title: 'Problemas e ideias enviados pelo formulário da app' },
  { href: '/crashes', name: 'Crashes', title: 'Relatórios de crash enviados pela app' },
  { href: '/data', name: 'Dados', title: 'Todos os números, para quem faz a app' },
];

/** The links of the tab bar, with <current> (a path from TABS) marked as the page. Only fixed text: nothing from outside goes in. */
export function tabLinks(current) {
  return TABS.map((t) => `<a href="${t.href}"${t.href === current ? ' aria-current="page"' : ''}${t.title ? ` title="${t.title}"` : ''}>${t.name}</a>`).join('');
}

// What /feedback and /crashes add over home.css (its tokens and fonts, light and dark): one column, the list of reports. No colour
// of their own: every one is a var(--…) of home.css.
export const REPORT_CSS = `main.rep{display:block;max-width:960px}
.rep h1{font-size:20px;margin:0 0 4px}.rep h2{font-size:15px;margin:24px 0 4px}
.rep p.note{color:var(--ink3);margin:0 0 16px}
ul.sum{display:flex;gap:16px;flex-wrap:wrap;padding:0;list-style:none;margin:0 0 20px}
article{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:12px 14px;margin:0 0 10px;box-shadow:var(--shadow)}
article header{display:flex;gap:10px;flex-wrap:wrap;align-items:baseline;color:var(--ink3)}
.k{font-weight:600}
pre{white-space:pre-wrap;overflow-wrap:anywhere}`;

/** The Resumo's top bar (dashboard/v5/home.css: .top, .brand, .tabs), for a page made by the Worker. */
export function topBar(current) {
  return `<header class="top">
  <div class="top-in">
    <a class="brand" href="/dashboard"><img class="mark" src="/d/logo.svg" alt="" width="22" height="22"><span class="bn">Pickroute</span></a>
    <nav class="tabs" aria-label="Páginas">${tabLinks(current)}</nav>
  </div>
</header>`;
}
