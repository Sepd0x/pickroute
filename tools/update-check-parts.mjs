// Used by tools/docs-facts.test.mjs and tools/site-audit.test.mjs.
// The daily update check's count has its own basis, legitimate interest
// (GDPR art. 6(1)(f)), said only where the update check is explained; the usage stats keep consent. This takes those parts out.
export const withoutUpdateCheck = (s) => s
  .replace(/### Update check\n[\s\S]*?(?=<details>)/, '')
  .replace(/## The update check\n[\s\S]*?(?=## What stays on your PC)/, '')
  // the switch's name as the page says it: English, or the app's own Brazilian Portuguese, Spanish, German, Polish, Russian and Turkish label
  .replace(/<li>(?:(?!<\/li>)[\s\S])*?(?:Count my daily update check|Contar minha busca diária de atualizações|Contar mi comprobación diaria de actualizaciones|Meine tägliche Update-Prüfung mitzählen|Licz moje codzienne sprawdzanie aktualizacji|Учитывать мою ежедневную проверку обновлений|Günlük güncelleme denetimimi say)(?:(?!<\/li>)[\s\S])*?<\/li>/g, '')
  .replace(/^- Update check \(since 1\.1\.0\):.*$/m, '')
  .replace(/^\s*"The update check asks our server.*$/gm, '')
  // the same paragraph as the safety guide says it from 1.2.3 (the translation tables' key and its translation)
  .replace(/^\s*"Apart from the usage stats, the app sends an anonymous signal with no ID to check for updates[^\n]*legitimate interest.*$/gm, '');
