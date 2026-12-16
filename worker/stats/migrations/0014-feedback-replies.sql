-- 1.2.4: the developer answers what people send from the app's form (src/replies.js). feedback_threads: one row per report sent
-- with a token, keyed by a SHA-256 of the token (never the token), with the report's rowid, day and kind, the contact the person
-- gave (deleted at 30 days or when closed), the version that fixed it, closed, how many messages each side wrote and the last time
-- something happened. feedback_msgs: the messages, numbered per talk, at most 20, deleted with their talk. A talk with nothing from
-- the developer goes with its report; one with a message or a fix 90 days after the last thing that happened.
-- The Worker makes the tables when missing (and they are in schema.sql), so this is only to have them before the first report.
-- From worker/stats, after a copy of the database:  npx wrangler@4.101.0 d1 execute cs2ipc-stats --remote --file migrations/0014-feedback-replies.sql
-- Safe to run twice. To undo: roll BOTH Workers back first, then DROP TABLE feedback_msgs; DROP TABLE feedback_threads; (reports keep
-- coming; the app then gets no answers). Never with the 1.2.4 Workers live: they make these tables once per isolate, and without them
-- a report gives 500, which the app doesn't send again.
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
