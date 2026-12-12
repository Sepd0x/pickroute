-- 1.2.3: how many new installs get the app running, GET /v1/first?ch=stable|test on the stats Worker (src/latest.js).
-- A new install sends it once, at its first start (again at the next start if it didn't arrive), whatever its answer to the usage stats,
-- only with Check for updates and Count my daily update check both on.
-- first_days: the requests per UTC day and channel (stable or test), a number and nothing else: no IP, no country, no version, no ID,
-- nothing per request. The Worker adds 1 in one statement and stops at its cap (FIRST_CAP, 100 a day and channel). The dashboard
-- Worker's daily cron deletes days older than 400.
-- The Worker makes the table when missing (and it is in schema.sql), so this is only to have it before the first request.
-- From worker/stats, after a copy of the database:  npx wrangler@4.101.0 d1 execute cs2ipc-stats --remote --file migrations/0013-first-opens.sql
-- Safe to run twice. To undo: DROP TABLE first_days; (apps then keep sending, and the Worker makes it again).
CREATE TABLE IF NOT EXISTS first_days (day TEXT NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, ch)) WITHOUT ROWID;
