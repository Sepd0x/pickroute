-- 1.2.0: rows with an install ID keep the hour, not the exact time (src/index.js hourOf), and the feature ideas the day. Cloudflare
-- sees each request's IP and time; an exact time next to an install ID put that IP on the ID. This rounds what is already kept the
-- same way, and drops the ideas' send, vote and delete clicks kept under an install ID (contract.json notCounted).
-- From worker/stats, after a copy of the database:  npx wrangler@4.101.0 d1 execute cs2ipc-stats --remote --file migrations/0009-hours-not-times.sql
-- Safe to run twice. It can't be undone (that is the point): the copy made before is the way back.
UPDATE pings SET ts = (ts / 3600000) * 3600000 WHERE ts % 3600000 <> 0;
UPDATE iday SET ta = ((CAST(substr(ta, 1, instr(ta, '|') - 1) AS INTEGER) / 3600000) * 3600000) || substr(ta, instr(ta, '|')) WHERE instr(ta, '|') > 1;
UPDATE iday SET tm = ((CAST(substr(tm, 1, instr(tm, '|') - 1) AS INTEGER) / 3600000) * 3600000) || substr(tm, instr(tm, '|')) WHERE instr(tm, '|') > 1;
UPDATE ideas SET ts = (ts / 86400000) * 86400000 WHERE ts % 86400000 <> 0;
UPDATE idea_votes SET ts = (ts / 86400000) * 86400000 WHERE ts % 86400000 <> 0;
DELETE FROM clicks WHERE name IN ('IdeaSend_Click', 'IdeaVote_Click', 'IdeasForget_Click');
UPDATE iday SET j = json_remove(j, '$.k.IdeaSend_Click', '$.k.IdeaVote_Click', '$.k.IdeasForget_Click') WHERE j LIKE '%Idea%';
-- The live signal's table held install IDs next to the exact time. From 1.2.0 it holds a key made from the ID with the Workers'
-- secret LIVE_SALT (src/livekey.js), and the stats Worker makes the new table at the next signal. Run this after deploying both
-- Workers, with LIVE_SALT set on both (npx wrangler@4.101.0 secret put LIVE_SALT, then the same with -c wrangler.dashboard.jsonc): it only
-- says who is open now, so it fills again within 5 minutes.
DROP TABLE IF EXISTS live;
