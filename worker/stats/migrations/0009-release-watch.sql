-- 1.2.0: the watch on the release GitHub marks Latest (src/release-watch.js), from the dashboard Worker's cron every 10 minutes.
-- release_watch: one row (id 1) with the last answer: fp (the release and its three files, so they are only downloaded again when
-- one changes), ok (1 when the .sha256 matches GitHub's digest of Pickroute.exe and its .sig is the project's signature), tag, why
-- (the reason when not) and at (when it was checked). No user data. The dashboard shows a red band while ok is 0.
-- The Worker makes the table when missing (and it is in schema.sql), so this is only to have it before the first run.
-- From worker/stats, after a copy of the database:  npx wrangler@4.101.0 d1 execute cs2ipc-stats --remote --file migrations/0009-release-watch.sql
-- Safe to run twice. To undo: DROP TABLE release_watch; (the cron makes it again at its next run).
CREATE TABLE IF NOT EXISTS release_watch (id INTEGER PRIMARY KEY CHECK (id = 1), fp TEXT NOT NULL, ok INTEGER NOT NULL, tag TEXT, why TEXT, at INTEGER NOT NULL) WITHOUT ROWID;
