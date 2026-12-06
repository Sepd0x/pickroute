-- 1.2.0: changes to the day budgets (src/index.js, src/all.js, src/crash.js). Run it before or right after deploying the stats Worker.
-- 1. The sum of the day budgets, <day>:all (ALL_ROWS): reports, live signals, environment reports, ideas, votes and crash reports add
--    their writes to it too, so several routes flooded on the same day stop there instead of D1 reaching its free 100,000 writes. The
--    budget triggers made before stop every unknown row at 40,000 (the ELSE of their CASE), which would stop <day>:all early: they are
--    dropped and made again with <day>:all in the CASE. Without this migration the sum stops at 40,000: safe, only tighter.
-- 2. The live signal of an install with no report before today has its own share, <day>:live-new (LIVE_NEW_ROWS, these triggers).
-- 3. POST /v1/crash counts its requests a UTC day (<day>:crash, stopped at CRASH_REQUESTS by its triggers) and the day's different
--    summaries in <day>:crashseen (kept by the trigger on crash_seen), so a request reads one row instead of counting crash_seen.
--    The Worker makes the crash triggers when missing, once per isolate.
-- From worker/stats, after a copy of the database:  npx wrangler@4.101.0 d1 execute cs2ipc-stats --remote --file migrations/0008-budgets.sql
-- Safe to run twice. To undo 2: DROP TRIGGER budget_crash_insert; DROP TRIGGER budget_crash_update; DROP TRIGGER crash_seen_count;
DROP TRIGGER IF EXISTS budget_cap_insert;
DROP TRIGGER IF EXISTS budget_cap_update;
CREATE TRIGGER IF NOT EXISTS budget_cap_insert BEFORE INSERT ON budget WHEN NEW.rows > CASE WHEN NEW.day LIKE '%:live' THEN 12000 WHEN NEW.day LIKE '%:forget' THEN 2000 WHEN NEW.day LIKE '%:all' THEN 45000 ELSE 40000 END BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_cap_update BEFORE UPDATE ON budget WHEN NEW.rows > CASE WHEN NEW.day LIKE '%:live' THEN 12000 WHEN NEW.day LIKE '%:forget' THEN 2000 WHEN NEW.day LIKE '%:all' THEN 45000 ELSE 40000 END BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_livenew_insert BEFORE INSERT ON budget WHEN NEW.day LIKE '%:live-new' AND NEW.rows > 6000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_livenew_update BEFORE UPDATE ON budget WHEN NEW.day LIKE '%:live-new' AND NEW.rows > 6000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_crash_insert BEFORE INSERT ON budget WHEN NEW.day LIKE '%:crash' AND NEW.rows > 1000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS budget_crash_update BEFORE UPDATE ON budget WHEN NEW.day LIKE '%:crash' AND NEW.rows > 1000 BEGIN SELECT RAISE(ABORT, 'over budget'); END;
CREATE TRIGGER IF NOT EXISTS crash_seen_count AFTER INSERT ON crash_seen BEGIN INSERT INTO budget (day, rows) VALUES (NEW.day || ':crashseen', 1) ON CONFLICT (day) DO UPDATE SET rows = rows + 1; END;
