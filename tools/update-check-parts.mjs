// Used by tools/docs-facts.test.mjs and tools/site-audit.test.mjs.
// 28 Nov. 2026 (package U, publish/plano-28nov/U-contagem.md): the daily update check's count has its own basis, legitimate interest
// (GDPR art. 6(1)(f)), said only where the update check is explained; the usage stats keep consent. This takes those parts out.
export const withoutUpdateCheck = (s) => s
  .replace(/### Update check\n[\s\S]*?(?=<details>)/, '')
  .replace(/## The update check\n[\s\S]*?(?=## What stays on your PC)/, '')
  .replace(/<li>(?:(?!<\/li>)[\s\S])*?Count my daily update check(?:(?!<\/li>)[\s\S])*?<\/li>/g, '')
  .replace(/^- Update check \(since 1\.1\.0\):.*$/m, '')
  .replace(/^\s*"The update check asks our server.*$/gm, '');
