-- 1.2.0: Delete my stats without reading everyone's rows, and its queue (src/forget.js).
-- clicks, counts and errors had an index on the day alone, so finding one install's rows of a day read the whole day, everyone's
-- rows, for each Delete my stats (and for each one that was refused). The new indexes are on (day, id): the same rows are found by
-- the day and the ID together, and the dashboard's reads by day use them as they used the old ones (the day is still first).
-- The old indexes go, so each row still has the same number of index entries and the write costs the Worker counts stay as they are.
-- forget_queue: the IDs whose Delete my stats was asked; the dashboard Worker's cron deletes their rows and then the queue's row.
--
-- Order: run this BEFORE deploying the Workers that use the queue (the Workers make the table when it is missing, but not the indexes).
-- Making an index writes one entry per row of its table: with a large database, run it early in the UTC day.
-- Before (from worker/stats), a backup of the production database to a folder outside git (it has install IDs):
--   npx wrangler@4.101.0 d1 export cs2ipc-stats --remote --output <backup folder>/backup-d1-YYYY-MM-DD-before-0012.sql
-- Then:
--   npx wrangler@4.101.0 d1 execute cs2ipc-stats --remote --file migrations/0012-day-id-indexes.sql
-- Safe to run twice. To undo: CREATE INDEX IF NOT EXISTS clicks_day ON clicks (day); CREATE INDEX IF NOT EXISTS counts_day ON counts (day);
-- CREATE INDEX IF NOT EXISTS errors_day ON errors (day); DROP INDEX IF EXISTS clicks_day_id; DROP INDEX IF EXISTS counts_day_id;
-- DROP INDEX IF EXISTS errors_day_id; (the queue's table stays: the Workers use it.)
CREATE INDEX IF NOT EXISTS clicks_day_id ON clicks (day, id);
CREATE INDEX IF NOT EXISTS counts_day_id ON counts (day, id);
CREATE INDEX IF NOT EXISTS errors_day_id ON errors (day, id);
DROP INDEX IF EXISTS clicks_day;
DROP INDEX IF EXISTS counts_day;
DROP INDEX IF EXISTS errors_day;
CREATE TABLE IF NOT EXISTS forget_queue (id TEXT PRIMARY KEY, first TEXT NOT NULL, at TEXT NOT NULL) WITHOUT ROWID;
