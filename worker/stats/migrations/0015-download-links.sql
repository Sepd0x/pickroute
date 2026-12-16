-- 1.2.4: the download links that say where they were put, GET /get?from=<place>[&v=<tag>] on the stats Worker (src/get.js). The Worker
-- answers with a 302 to the exe on GitHub and adds 1 to the day's count of that place.
-- gets: one row per UTC day and place (a name from src/get.js FROM, "other" for anything else, "none" without one), a number and nothing
-- else: no IP, no country, no version, no ID, nothing per request. Under the website's share of the day's budget (day:site, SITE_ROWS).
-- The Worker makes the table when missing (and it is in schema.sql), so this is only to have it before the first request.
-- From worker/stats, after a copy of the database:  npx wrangler@4.101.0 d1 execute cs2ipc-stats --remote --file migrations/0015-download-links.sql
-- Safe to run twice. To undo: DROP TABLE gets; (the links keep working, and the Worker makes it again).
CREATE TABLE IF NOT EXISTS gets (day TEXT NOT NULL, src TEXT NOT NULL, n INTEGER NOT NULL, PRIMARY KEY (day, src)) WITHOUT ROWID;
