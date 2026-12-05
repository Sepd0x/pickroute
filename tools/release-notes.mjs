// The VirusTotal line of a version's release notes (docs/release-<version>.md, which the Release workflow publishes).
// site-pages.mjs --release writes it from site/release.json, the same result as the README and the site, so it is never typed
// by hand. The notes on GitHub take it with: gh release edit v<version> --notes-file docs/release-<version>.md

export const vtLine = (rel) =>
  `VirusTotal: flagged by [${rel.virustotal.flagged} of ${rel.virustotal.engines} engines](https://www.virustotal.com/gui/file/${rel.sha256}/detection).`;

// The notes with their one VirusTotal line: the line already there is replaced, otherwise it goes at the end.
export function withVt(notes, rel) {
  if (!/^[0-9a-f]{64}$/.test(rel.sha256 || '')) throw new Error('release.json: no SHA-256');
  const text = notes.replace(/\r\n/g, '\n');
  const line = vtLine(rel);
  return /^VirusTotal: .*$/m.test(text) ? text.replace(/^VirusTotal: .*$/m, () => line) : `${text.replace(/\n*$/, '')}\n\n${line}\n`;
}
