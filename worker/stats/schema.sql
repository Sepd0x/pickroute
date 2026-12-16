-- Pseudonymous usage stats (worker/stats). No IP column: the Worker keeps no IP (and logs none); it takes only the country Cloudflare works out, and reads the address during a request only to limit abuse (a hash of it goes to Cloudflare's rate limiter, written nowhere).
-- id: random, made on the PC, never from the PC or the user. Kept per install until beta.7, new every day in beta.8, kept per install again
-- since beta.9 (counts id_install marks those). Delete my stats in the app deletes every row under it.
-- A database made before the country column needs it once: ALTER TABLE pings ADD COLUMN country TEXT;
CREATE TABLE IF NOT EXISTS pings (day TEXT NOT NULL, ts INTEGER NOT NULL, id TEXT NOT NULL, app TEXT NOT NULL, os TEXT, mode TEXT, link TEXT, minutes INTEGER, dev INTEGER NOT NULL DEFAULT 0, country TEXT);
CREATE INDEX IF NOT EXISTS pings_id_ts ON pings (id, ts);
CREATE INDEX IF NOT EXISTS pings_day ON pings (day);
CREATE TABLE IF NOT EXISTS clicks (day TEXT NOT NULL, id TEXT NOT NULL, name TEXT NOT NULL, n INTEGER NOT NULL, dev INTEGER NOT NULL DEFAULT 0);
-- 1.2.0 (migrations/0012-day-id-indexes.sql): clicks, counts and errors by day and install ID, in place of the index on the day alone.
-- Delete my stats finds an install's rows of a day without reading everyone else's; the reads by day use the same index.
CREATE INDEX IF NOT EXISTS clicks_day_id ON clicks (day, id);
CREATE TABLE IF NOT EXISTS counts (day TEXT NOT NULL, id TEXT NOT NULL, name TEXT NOT NULL, n INTEGER NOT NULL, dev INTEGER NOT NULL DEFAULT 0);
CREATE INDEX IF NOT EXISTS counts_day_id ON counts (day, id);
-- v4 (migrations/0001-v4-indexes.sql, kept here too: a database made from this file alone lacked them and the dashboard read more): the counters by day and name, and the installs with a kept ID
CREATE INDEX IF NOT EXISTS counts_day_name ON counts (day, name);
CREATE INDEX IF NOT EXISTS counts_install ON counts (id) WHERE name = 'id_install';
CREATE TABLE IF NOT EXISTS errors (day TEXT NOT NULL, id TEXT NOT NULL, app TEXT NOT NULL, type TEXT NOT NULL, at TEXT NOT NULL, n INTEGER NOT NULL, dev INTEGER NOT NULL DEFAULT 0);
CREATE INDEX IF NOT EXISTS errors_day_id ON errors (day, id);
-- 1.2.0 (src/forget.js): the IDs whose Delete my stats was asked and whose rows the dashboard Worker's cron is still deleting.
-- first: the oldest day the ID has a report on; at: the UTC day it was asked. The row goes when nothing is left under the ID.
CREATE TABLE IF NOT EXISTS forget_queue (id TEXT PRIMARY KEY, first TEXT NOT NULL, at TEXT NOT NULL) WITHOUT ROWID;
-- Rows written each day (src/index.js DAILY_ROWS): a flood of fresh ids can't use up D1's daily writes. day:live is the
-- live signal's share of the day (LIVE_ROWS) and day:forget the budget of Delete my stats (FORGET_ROWS). The triggers keep each row
-- under its cap inside the write itself, so requests at the same moment can't pass it together. Same text as src/index.js
-- BUDGET_TRIGGERS; the Worker also makes them when they are missing.
CREATE TABLE IF NOT EXISTS budget (day TEXT PRIMARY KEY, rows INTEGER NOT NULL);
CREATE TRIGGER IF NOT EXISTS budget_cap_insert BEFORE INSERT ON budget WHEN NEW.rows > CASE WHEN NEW.day LIKE '%:live' THEN 12000 WHEN NEW.day LIKE '%:forget' THEN 2000 WHEN NEW.day LIKE '%:all' THEN 45000 ELSE 40000 END BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_cap_update BEFORE UPDATE ON budget WHEN NEW.rows > CASE WHEN NEW.day LIKE '%:live' THEN 12000 WHEN NEW.day LIKE '%:forget' THEN 2000 WHEN NEW.day LIKE '%:all' THEN 45000 ELSE 40000 END BEGIN SELECT RAISE(ABORT, 'over budget'); END;
-- beta.9. Clicks on the app's screens: a 24x16 grid cell, kind c (click), d (dead: nothing there to click) or r (rage: 3+ in 1 s).
-- Added up per day and version, with no install ID, so the map can never be split per install. Made by the Worker if missing.
CREATE TABLE IF NOT EXISTS heat (day TEXT NOT NULL, app TEXT NOT NULL, screen TEXT NOT NULL, kind TEXT NOT NULL, cell TEXT NOT NULL, n INTEGER NOT NULL, dev INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (day, app, screen, kind, cell, dev));
-- beta.9. The live signal: one row per install, written over every 5 minutes while the app is open. The dashboard only counts it.
-- 1.2.0: id is an HMAC of the install ID with the Workers' secret LIVE_SALT, never the ID (src/livekey.js); real = 1 once a report
-- of the install showed a minute, an account or a click.
CREATE TABLE IF NOT EXISTS live (id TEXT PRIMARY KEY, ts INTEGER NOT NULL, app TEXT NOT NULL, mode TEXT, link TEXT, screen TEXT, cs2 INTEGER, prot INTEGER, tray INTEGER, dev INTEGER NOT NULL DEFAULT 0, real INTEGER NOT NULL DEFAULT 0);
CREATE INDEX IF NOT EXISTS live_ts ON live (ts);
-- beta.9. The environment report (POST /v1/env): no install ID and no country, only counts per day of each value (Windows language,
-- window and scale bands, Windows build, phone brand and Android version, 4G/5G). k = reports counts the reports. Made by the Worker if missing.
CREATE TABLE IF NOT EXISTS env (day TEXT NOT NULL, k TEXT NOT NULL, v TEXT NOT NULL, n INTEGER NOT NULL, dev INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (day, k, v, dev));
-- 1.2.0 (migrations/0010-phones.sql): "Did it work with your phone?" (POST /v1/phone): no install ID, no IP and no country, only counts per
-- day of brand, model ('' unknown), os, its version ('' unknown), link, yes or no and the Phone setup step of a no ('' unknown).
-- Kept 400 days (src/retain.js PHONE_DAYS). Same text as src/index.js PHONES_TABLE; made by the Worker if missing.
CREATE TABLE IF NOT EXISTS phones (day TEXT NOT NULL, brand TEXT NOT NULL, model TEXT NOT NULL, os TEXT NOT NULL, osv TEXT NOT NULL, link TEXT NOT NULL, ok INTEGER NOT NULL, step TEXT NOT NULL, dev INTEGER NOT NULL DEFAULT 0, n INTEGER NOT NULL, PRIMARY KEY (day, brand, model, os, osv, link, ok, step, dev));
-- The website's visit counter (POST /v1/site): no ID, no IP, no cookie, only counts per day of page, referrer host,
-- country and event (view or download). Its own share of the day's budget (day:site, SITE_ROWS in src/index.js) with its own
-- triggers, next to the two above. Made by the Worker if missing. 20,000 (3,000 stopped the counter at 750 visits a day);
-- a database made before keeps the old text of these two (CREATE TRIGGER IF NOT EXISTS): migrations/0003-site-budget.sql replaces them.
CREATE TABLE IF NOT EXISTS site (day TEXT NOT NULL, page TEXT NOT NULL, ref TEXT NOT NULL, country TEXT NOT NULL, event TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, page, ref, country, event));
CREATE TRIGGER IF NOT EXISTS budget_site_insert BEFORE INSERT ON budget WHEN NEW.day LIKE '%:site' AND NEW.rows > 20000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_site_update BEFORE UPDATE ON budget WHEN NEW.day LIKE '%:site' AND NEW.rows > 20000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
-- 1.2.4 (migrations/0015-download-links.sql): the download links that say where they were put (GET /get?from=..., src/get.js): one row
-- per UTC day and place (a name from a fixed list, "other" or "none"), a number and nothing else: no IP, no country, no ID. Under the
-- website's budget (day:site). Same text as src/get.js GETS_TABLE; made by the Worker if missing.
CREATE TABLE IF NOT EXISTS gets (day TEXT NOT NULL, src TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, src)) WITHOUT ROWID;
-- 1.2.4 (migrations/0015-download-links.sql): the download links that say where they were put (GET /get?from=..., src/get.js): one row
-- per UTC day and place (a name from a fixed list, "other" or "none"), a number and nothing else: no IP, no country, no ID. Under the
-- website's budget (day:site). Same text as src/get.js GETS_TABLE; made by the Worker if missing.
CREATE TABLE IF NOT EXISTS gets (day TEXT NOT NULL, src TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, src)) WITHOUT ROWID;
-- Reports from installs with nothing before today: at most NEW_ROWS of the day (day:new), so the
-- installs already here keep the rest even through a flood of made-up reports. Made by the Worker if missing.
CREATE TRIGGER IF NOT EXISTS budget_new_insert BEFORE INSERT ON budget WHEN NEW.day LIKE '%:new' AND NEW.rows > 30000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_new_update BEFORE UPDATE ON budget WHEN NEW.day LIKE '%:new' AND NEW.rows > 30000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
-- Delete my stats from IDs with nothing before today: at most FORGET_NEW_ROWS of FORGET_ROWS (src/index.js); the Worker makes it if missing
CREATE TRIGGER IF NOT EXISTS budget_forgetnew_insert BEFORE INSERT ON budget WHEN NEW.day LIKE '%:forget-new' AND NEW.rows > 500 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_forgetnew_update BEFORE UPDATE ON budget WHEN NEW.day LIKE '%:forget-new' AND NEW.rows > 500 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
-- 1.2.0: the live signal of an install with no report before today has its own share (day:live-new, LIVE_NEW_ROWS), apart from day:live.
CREATE TRIGGER IF NOT EXISTS budget_livenew_insert BEFORE INSERT ON budget WHEN NEW.day LIKE '%:live-new' AND NEW.rows > 6000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_livenew_update BEFORE UPDATE ON budget WHEN NEW.day LIKE '%:live-new' AND NEW.rows > 6000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
-- Written by the dashboard Worker's cron (src/dashboard.js scheduled), no ID in either. gh_daily: once a day a picture of
-- GitHub's public numbers (kind repo: stars, forks, watchers, issues; kind asset: tag/file and its download count), so downloads
-- and stars per day are the difference between two days. live_hourly: every 10 minutes the live signal is counted and the
-- highest of each UTC hour kept (dev 0 everyone, dev 1 only the developer's PCs).
CREATE TABLE IF NOT EXISTS gh_daily (day TEXT NOT NULL, kind TEXT NOT NULL, name TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, kind, name));
CREATE TABLE IF NOT EXISTS live_hourly (hour INTEGER NOT NULL, dev INTEGER NOT NULL DEFAULT 0, n INTEGER NOT NULL, game INTEGER NOT NULL, prot INTEGER NOT NULL, PRIMARY KEY (hour, dev));
-- Written by the dashboard Worker (src/memo.js): its added-up answers (the summary, the GitHub history, the live
-- peaks), one row per question, so a page load reads one row instead of every report again. Never an install ID. Made by the Worker if missing.
CREATE TABLE IF NOT EXISTS memo (k TEXT PRIMARY KEY, at INTEGER NOT NULL, stamp TEXT, v TEXT NOT NULL);
-- src/roll.js, migrations/0002-iday.sql: one row per install-day for each day that has ended, with what the
-- dashboard's summary needs of it already added up, so the summary reads that row instead of the day's reports, counters, clicks and
-- errors. A copy made by the dashboard Worker's cron (it can be dropped and made again); it has the install ID the other tables
-- have, so Delete my stats (src/index.js forget, by iday_id) and the 90-day cleanup (src/dashboard.js prune) remove it too.
-- iday_done: the days written, oldest first. Made by the Workers if missing.
CREATE TABLE IF NOT EXISTS iday (day TEXT NOT NULL, id TEXT NOT NULL, dev INTEGER NOT NULL DEFAULT 0, ms INTEGER, ta TEXT, tm TEXT, country TEXT, lk INTEGER, os TEXT, r INTEGER NOT NULL DEFAULT 0, kept INTEGER NOT NULL DEFAULT 0, j TEXT NOT NULL, PRIMARY KEY (day, id, dev));
CREATE INDEX IF NOT EXISTS iday_id ON iday (id);
CREATE TABLE IF NOT EXISTS iday_done (day TEXT PRIMARY KEY);
-- 1.1.0 (src/latest.js, migrations/0004-update-checks.sql): the app's daily update check (GET /v1/latest).
-- update_checks: requests per UTC day and channel, a number only (no IP, country, version or ID). release_tags: the newest stable and
-- test tags, from the dashboard Worker's cron. Same text as src/latest.js; made by the Workers if missing.
CREATE TABLE IF NOT EXISTS update_checks (day TEXT NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, ch)) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS release_tags (ch TEXT PRIMARY KEY, tag TEXT, at INTEGER NOT NULL) WITHOUT ROWID;
-- 1.2.0 (src/latest.js, migrations/0007-open-windows.sql): how many apps are open (GET /v1/open, every 30 minutes from an open app).
-- open_windows: requests per 30-minute UTC window (at: its start, in ms) and channel, a number only (no IP, country, version or ID),
-- stopped at OPEN_CAP. Windows older than 90 days are deleted by the dashboard Worker's daily cron. Same text as src/latest.js; made by the Worker if missing.
CREATE TABLE IF NOT EXISTS open_windows (at INTEGER NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (at, ch)) WITHOUT ROWID;
-- 1.2.3 (src/latest.js, migrations/0013-first-opens.sql): how many new installs get the app running (GET /v1/first, once from a new
-- install's first start). first_days: requests per UTC day and channel, a number only (no IP, country, version or ID), stopped at FIRST_CAP.
-- Days older than 400 are deleted by the dashboard Worker's daily cron. Same text as src/latest.js; made by the Worker if missing.
CREATE TABLE IF NOT EXISTS first_days (day TEXT NOT NULL, ch TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, ch)) WITHOUT ROWID;
-- 1.2.0 (src/release-watch.js, migrations/0009-release-watch.sql): one row, the last check of the release GitHub marks Latest by the
-- dashboard Worker's cron: fp (what was checked: the release and its three files), ok (signed with the project's key), tag, why
-- (when not), at (when it was checked). No user data. Same text as src/release-watch.js; made by the Worker if missing.
CREATE TABLE IF NOT EXISTS release_watch (id INTEGER PRIMARY KEY CHECK (id = 1), fp TEXT NOT NULL, ok INTEGER NOT NULL, tag TEXT, why TEXT, at INTEGER NOT NULL) WITHOUT ROWID;
-- 4 Dec. 2026 (1.1.2, src/crash.js, migrations/0005-crash-reports.sql): crash reports people chose to send (POST /v1/crash). No install ID,
-- no IP, no country: the version, the kind (dotnet, native, hang), the summary (type@place) and the text the app cleaned. Kept 90 days
-- (deleted with each new report). crash_day: reports per UTC day, stopped at CRASH_CAP by its triggers. Same text as src/crash.js; made by the Worker if missing.
CREATE TABLE IF NOT EXISTS crash_reports (day TEXT NOT NULL, ts INTEGER NOT NULL, app TEXT NOT NULL, kind TEXT NOT NULL, summary TEXT NOT NULL, text TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS crash_reports_day ON crash_reports (day);
CREATE TABLE IF NOT EXISTS crash_day (day TEXT PRIMARY KEY, n INTEGER NOT NULL) WITHOUT ROWID;
CREATE TRIGGER IF NOT EXISTS crash_cap_insert BEFORE INSERT ON crash_day WHEN NEW.n > 100 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS crash_cap_update BEFORE UPDATE ON crash_day WHEN NEW.n > 100 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TABLE IF NOT EXISTS crash_seen (day TEXT NOT NULL, app TEXT NOT NULL, kind TEXT NOT NULL, summary TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, app, kind, summary)) WITHOUT ROWID;
-- 1.2.0: the route's requests a UTC day (<day>:crash, CRASH_REQUESTS) and the different summaries a day (<day>:crashseen, kept by
-- the trigger so a request reads one row, not the day's crash_seen), in the budget table. Same text as src/crash.js.
CREATE TRIGGER IF NOT EXISTS budget_crash_insert BEFORE INSERT ON budget WHEN NEW.day LIKE '%:crash' AND NEW.rows > 1000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_crash_update BEFORE UPDATE ON budget WHEN NEW.day LIKE '%:crash' AND NEW.rows > 1000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS crash_seen_count AFTER INSERT ON crash_seen BEGIN INSERT INTO budget (day, rows) VALUES (NEW.day || ':crashseen', 1) ON CONFLICT (day) DO UPDATE SET rows = rows + 1; END;
-- 1.2.0: the rows of versions that can't be one (kept as 0.0.0-other, src/versions.js) a day, for CRASH_SEEN_OTHER. The Worker makes it too.
CREATE TRIGGER IF NOT EXISTS crash_seen_other AFTER INSERT ON crash_seen WHEN NEW.app = '0.0.0-other' BEGIN INSERT INTO budget (day, rows) VALUES (NEW.day || ':crashother', 1) ON CONFLICT (day) DO UPDATE SET rows = rows + 1; END;
-- 1.2.0: the reports already counted in crash_seen (a hash of each, CRASH_ONCE_DAYS), so the app trying one again isn't counted twice. The Worker makes it too.
CREATE TABLE IF NOT EXISTS crash_once (h TEXT PRIMARY KEY, day TEXT NOT NULL) WITHOUT ROWID;
-- Feature ideas (src/ideas.js, migrations/0006-ideas.sql): the ideas sent from the app, one vote per install (a hash of a random ideas ID,
-- not the usage stats ID), and the budget row <day>:ideas capped at IDEAS_ROWS (votes' share <day>:ivotes at IDEAS_VOTE_ROWS). Same text as src/ideas.js; made by the Stats Worker if missing.
CREATE TABLE IF NOT EXISTS ideas (n INTEGER PRIMARY KEY, ts INTEGER NOT NULL, t TEXT NOT NULL, norm TEXT NOT NULL, s TEXT NOT NULL DEFAULT 'new', hidden INTEGER NOT NULL DEFAULT 0, merged INTEGER, k INTEGER NOT NULL DEFAULT 0, author TEXT, app TEXT);
CREATE UNIQUE INDEX IF NOT EXISTS ideas_norm ON ideas (norm);
CREATE INDEX IF NOT EXISTS ideas_ts ON ideas (ts);
CREATE INDEX IF NOT EXISTS ideas_author ON ideas (author);
CREATE INDEX IF NOT EXISTS ideas_list ON ideas (k DESC, n) WHERE hidden = 0 AND merged IS NULL;
CREATE TABLE IF NOT EXISTS idea_votes (n INTEGER NOT NULL, voter TEXT NOT NULL, ts INTEGER NOT NULL, PRIMARY KEY (n, voter)) WITHOUT ROWID;
CREATE INDEX IF NOT EXISTS idea_votes_voter ON idea_votes (voter);
CREATE TRIGGER IF NOT EXISTS budget_ideas_insert BEFORE INSERT ON budget WHEN NEW.day LIKE '%:ideas' AND NEW.rows > 5000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_ideas_update BEFORE UPDATE ON budget WHEN NEW.day LIKE '%:ideas' AND NEW.rows > 5000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_ivotes_insert BEFORE INSERT ON budget WHEN NEW.day LIKE '%:ivotes' AND NEW.rows > 3000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_ivotes_update BEFORE UPDATE ON budget WHEN NEW.day LIKE '%:ivotes' AND NEW.rows > 3000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_iforget_insert BEFORE INSERT ON budget WHEN NEW.day LIKE '%:iforget' AND NEW.rows > 2000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_iforget_update BEFORE UPDATE ON budget WHEN NEW.day LIKE '%:iforget' AND NEW.rows > 2000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
-- What people send from the app's form (src/feedback.js, migrations/0011-feedback.sql): a problem or an idea, and the .zip of Save bug report
-- when ticked. No install ID (feedback_ids keeps a hash of the form's ID with the day, for FEEDBACK_PER_ID, gone the next day), no IP, no country; kept
-- FEEDBACK_KEEP_DAYS. feedback_store: the bytes of .zip files kept, by the triggers, capped at FEEDBACK_STORE. Same text as src/feedback.js; made by the Worker if missing.
CREATE TABLE IF NOT EXISTS feedback (day TEXT NOT NULL, ts INTEGER NOT NULL, app TEXT NOT NULL, kind TEXT NOT NULL, win TEXT NOT NULL, text TEXT NOT NULL, zip BLOB, zip_size INTEGER NOT NULL);
CREATE INDEX IF NOT EXISTS feedback_day ON feedback (day);
CREATE TABLE IF NOT EXISTS feedback_ids (day TEXT NOT NULL, h TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, h)) WITHOUT ROWID;
CREATE TRIGGER IF NOT EXISTS feedback_id_insert BEFORE INSERT ON feedback_ids WHEN NEW.n > 3 BEGIN SELECT RAISE(ABORT, 'over id'); END;
CREATE TRIGGER IF NOT EXISTS feedback_id_update BEFORE UPDATE ON feedback_ids WHEN NEW.n > 3 BEGIN SELECT RAISE(ABORT, 'over id'); END;
CREATE TABLE IF NOT EXISTS feedback_store (k TEXT PRIMARY KEY, bytes INTEGER NOT NULL) WITHOUT ROWID;
CREATE TRIGGER IF NOT EXISTS feedback_store_insert BEFORE INSERT ON feedback_store WHEN NEW.bytes > 100000000 BEGIN SELECT RAISE(ABORT, 'over store'); END;
CREATE TRIGGER IF NOT EXISTS feedback_store_update BEFORE UPDATE ON feedback_store WHEN NEW.bytes > 100000000 BEGIN SELECT RAISE(ABORT, 'over store'); END;
CREATE TRIGGER IF NOT EXISTS feedback_bytes_in AFTER INSERT ON feedback BEGIN INSERT INTO feedback_store (k, bytes) VALUES ('zip', NEW.zip_size) ON CONFLICT (k) DO UPDATE SET bytes = bytes + NEW.zip_size; END;
CREATE TRIGGER IF NOT EXISTS feedback_bytes_out AFTER DELETE ON feedback BEGIN UPDATE feedback_store SET bytes = MAX(0, bytes - OLD.zip_size) WHERE k = 'zip'; END;
CREATE TRIGGER IF NOT EXISTS budget_feedback_insert BEFORE INSERT ON budget WHEN NEW.day LIKE '%:feedback' AND NEW.rows > 40 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_feedback_update BEFORE UPDATE ON budget WHEN NEW.day LIKE '%:feedback' AND NEW.rows > 40 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_fbzip_insert BEFORE INSERT ON budget WHEN NEW.day LIKE '%:fbzip' AND NEW.rows > 20 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_fbzip_update BEFORE UPDATE ON budget WHEN NEW.day LIKE '%:fbzip' AND NEW.rows > 20 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_fbkb_insert BEFORE INSERT ON budget WHEN NEW.day LIKE '%:fbkb' AND NEW.rows > 3000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_fbkb_update BEFORE UPDATE ON budget WHEN NEW.day LIKE '%:fbkb' AND NEW.rows > 3000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
-- 1.2.4: the developer's answers to the form's reports (src/replies.js, migrations/0014-feedback-replies.sql). Same text as src/replies.js; made by the Worker if missing.
CREATE TABLE IF NOT EXISTS feedback_threads (h TEXT PRIMARY KEY, report INTEGER NOT NULL, day TEXT NOT NULL, kind TEXT NOT NULL, contact TEXT, fixed TEXT, closed INTEGER NOT NULL DEFAULT 0, dev INTEGER NOT NULL DEFAULT 0, you INTEGER NOT NULL DEFAULT 0, lastwho TEXT, last INTEGER NOT NULL) WITHOUT ROWID;
CREATE INDEX IF NOT EXISTS feedback_threads_report ON feedback_threads (report);
CREATE INDEX IF NOT EXISTS feedback_threads_last ON feedback_threads (last);
CREATE INDEX IF NOT EXISTS feedback_threads_state ON feedback_threads (closed, lastwho, last);
CREATE TABLE IF NOT EXISTS feedback_msgs (h TEXT NOT NULL, n INTEGER NOT NULL, ts INTEGER NOT NULL, who TEXT NOT NULL, text TEXT NOT NULL, PRIMARY KEY (h, n)) WITHOUT ROWID;
CREATE TRIGGER IF NOT EXISTS feedback_msgs_cap BEFORE INSERT ON feedback_msgs WHEN NEW.n > 20 BEGIN SELECT RAISE(ABORT, 'over thread'); END;
CREATE TRIGGER IF NOT EXISTS feedback_threads_you BEFORE UPDATE ON feedback_threads WHEN NEW.you > 3 BEGIN SELECT RAISE(ABORT, 'over answers'); END;
CREATE TRIGGER IF NOT EXISTS feedback_threads_gone AFTER DELETE ON feedback_threads BEGIN DELETE FROM feedback_msgs WHERE h = OLD.h; END;
CREATE TRIGGER IF NOT EXISTS budget_fbans_insert BEFORE INSERT ON budget WHEN NEW.day LIKE '%:fbans' AND NEW.rows > 200 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_fbans_update BEFORE UPDATE ON budget WHEN NEW.day LIKE '%:fbans' AND NEW.rows > 200 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
