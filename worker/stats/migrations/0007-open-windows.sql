-- 1.2.0: how many apps are open, GET /v1/open?ch=stable|test on the stats Worker (src/latest.js).
-- An open app sends it every 30 minutes (one when it opens), only with Check for updates and Count my daily update check both on.
-- open_windows: the requests per 30-minute UTC window (at: the window's start, in ms since 1970) and channel (stable or test), a
-- number and nothing else: no IP, no country, no version, no ID, nothing per request. The Worker adds 1 in one statement and stops at
-- its cap (OPEN_CAP, 100 a window and channel). The dashboard Worker's daily cron deletes windows older than 90 days.
-- The Worker makes the table when missing (and it is in schema.sql), so this is only to have it before the first request.
-- From worker/stats, after a copy of the database:  npx wrangler@4.101.0 d1 execute cs2ipc-stats --remote --file migrations/0007-open-windows.sql
-- Safe to run twice. To undo: DROP TABLE open_windows; (apps then keep sending, and the Worker makes it again).
CREATE TABLE IF NOT EXISTS open_windows (at INTEGER NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (at, ch)) WITHOUT ROWID;
