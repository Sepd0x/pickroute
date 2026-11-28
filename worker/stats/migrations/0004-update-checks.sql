-- 28 Nov. 2026 (1.1.0, package U): the app's daily update check, GET /v1/latest on the stats Worker (src/latest.js).
-- update_checks: the requests per UTC day and channel (stable or test), a number and nothing else: no IP, no country, no version,
-- no ID, nothing per request. The Worker adds 1 in one statement and stops at its cap (LATEST_CAP, 10,000 a day and channel).
-- release_tags: the newest stable and test tags, written by the dashboard Worker's cron every 10 minutes from GitHub's releases.
-- Both are made by the Workers when missing (and are in schema.sql), so this is only to have them before the first request.
-- From worker/stats (owner), after a copy of the database:  npx wrangler d1 execute cs2ipc-stats --remote --file migrations/0004-update-checks.sql
-- Safe to run twice. To undo: DROP TABLE update_checks; DROP TABLE release_tags; (the app then asks GitHub, as before 1.1.0).
CREATE TABLE IF NOT EXISTS update_checks (day TEXT NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, ch)) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS release_tags (ch TEXT PRIMARY KEY, tag TEXT, at INTEGER NOT NULL) WITHOUT ROWID;
