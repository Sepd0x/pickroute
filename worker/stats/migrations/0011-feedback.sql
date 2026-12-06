-- 1.2.0 (src/feedback.js): what people send from the app's form (Log > Report a problem): a problem or an idea, and the .zip of Save bug
-- report when ticked, in this database (no other service). feedback_ids: a hash of the form's ID with the day, for FEEDBACK_PER_ID a day; feedback_store:
-- the bytes of .zip files kept (capped at FEEDBACK_STORE); budget rows <day>:feedback and <day>:fbzip capped at FEEDBACK_CAP and FEEDBACK_ZIPS.
-- The stats Worker makes them when missing (and they are in schema.sql), so this only has them in place before the first report.
-- From worker/stats (owner), after a copy of the database:  npx wrangler@4.101.0 d1 execute cs2ipc-stats --remote --file migrations/0011-feedback.sql
-- Safe to run twice. To undo: DROP TABLE feedback; DROP TABLE feedback_ids; DROP TABLE feedback_store; (the Worker makes them again at the next report).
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
