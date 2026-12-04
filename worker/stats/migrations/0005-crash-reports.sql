-- 4 Dec. 2026 (1.1.2, src/crash.js): crash reports people chose to send in the app (POST /v1/crash on the stats Worker), and their
-- day budget (crash_day, at most CRASH_CAP a UTC day, stopped by the triggers). No install ID, no IP, no country; kept 90 days.
-- The stats Worker makes them when missing (and they are in schema.sql), so this only has them in place before the first report.
-- From worker/stats (owner), after a copy of the database:  npx wrangler d1 execute cs2ipc-stats --remote --file migrations/0005-crash-reports.sql
-- Safe to run twice. To undo: DROP TABLE crash_reports; DROP TABLE crash_day; (the Worker makes them again at the next report).
CREATE TABLE IF NOT EXISTS crash_reports (day TEXT NOT NULL, ts INTEGER NOT NULL, app TEXT NOT NULL, kind TEXT NOT NULL, summary TEXT NOT NULL, text TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS crash_reports_day ON crash_reports (day);
CREATE TABLE IF NOT EXISTS crash_day (day TEXT PRIMARY KEY, n INTEGER NOT NULL) WITHOUT ROWID;
CREATE TRIGGER IF NOT EXISTS crash_cap_insert BEFORE INSERT ON crash_day WHEN NEW.n > 100 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS crash_cap_update BEFORE UPDATE ON crash_day WHEN NEW.n > 100 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
