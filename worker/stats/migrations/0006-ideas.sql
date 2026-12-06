-- Feature ideas (src/ideas.js): the ideas people send from the app, their votes, and the ideas' own daily write budget.
-- ideas: the text after cleaning (no links, e-mails, IPs or long numbers), its state (new, planned, done, wont), hidden, merged into
-- another idea, the vote count, the app version it came from and a 16-byte SHA-256 of the sender's ideas ID (author, cleared by
-- Delete my votes). idea_votes: one row per idea and voter (the same hash), so an install votes once. No IP, country or name.
-- The triggers cap the budget row <day>:ideas at IDEAS_ROWS, and votes' share of it, <day>:ivotes, at IDEAS_VOTE_ROWS; Delete my votes has its own row, <day>:iforget (IDEAS_FORGET_ROWS). The Worker makes all of this when missing (and it is in schema.sql),
-- so this is only to have it before the first request.
-- From worker/stats, after a copy of the database:  npx wrangler@4.101.0 d1 execute cs2ipc-stats --remote --file migrations/0006-ideas.sql
-- Safe to run twice. To undo: DROP TABLE idea_votes; DROP TABLE ideas; DROP TRIGGER budget_ideas_insert; DROP TRIGGER budget_ideas_update; DROP TRIGGER budget_ivotes_insert; DROP TRIGGER budget_ivotes_update; DROP TRIGGER budget_iforget_insert; DROP TRIGGER budget_iforget_update;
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
