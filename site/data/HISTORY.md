# Data updates: every revision

Pickroute's data updates are signed data the app already knows how to read: parts turned off, numbers within the limits built into
the app, and entries added to the lists that change with Valve and Steam. They can't install software, run scripts or change the
Pickroute executable. The app checks each revision's signature, its files' SHA-256 and sizes, its versions and its expiry date, and
never goes back to an older revision. How it works: [docs/DATA-UPDATES.md](../../docs/DATA-UPDATES.md).

Each line is added by `node tools/data-key.mjs sign` when a revision is signed. Manifest: the first 16 hex of the SHA-256 of its
`manifest.json`.

| Revision | Published | For versions | Expires | What changes | Manifest |
|---|---|---|---|---|---|
| 0 | 2026-12-07 | all | never | The data each version comes with (no data update) | built in |
