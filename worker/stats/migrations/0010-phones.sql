-- 1.2.0: "Did it work with your phone?" (POST /v1/phone, src/index.js phoneReport). phones: answers per UTC day by brand, model ('' when
-- not known; an iPhone is only "iPhone"), os (android or ios), osv (the Android or iOS version, '' when not known), link (usb, hotspot or
-- iphone_usb), ok (1 yes, 0 no), step (for a no, the Phone setup step it stopped on, '' when not known) and dev (the developer's PCs).
-- No install ID, no IP, no country, no time finer than the day. Kept 400 days (src/retain.js PHONE_DAYS), the older days deleted by the
-- dashboard Worker's daily cron. GET /v1/phones lists only the models with at least contract.json phone.minReports answers.
-- The Worker makes the table when missing (and it is in schema.sql), so this is only to have it before the first answer.
-- From worker/stats, after a copy of the database:  npx wrangler@4.101.0 d1 execute cs2ipc-stats --remote --file migrations/0010-phones.sql
-- Safe to run twice. To undo: DROP TABLE phones; (the Worker makes it again at the next answer).
CREATE TABLE IF NOT EXISTS phones (day TEXT NOT NULL, brand TEXT NOT NULL, model TEXT NOT NULL, os TEXT NOT NULL, osv TEXT NOT NULL, link TEXT NOT NULL, ok INTEGER NOT NULL, step TEXT NOT NULL, dev INTEGER NOT NULL DEFAULT 0, n INTEGER NOT NULL, PRIMARY KEY (day, brand, model, os, osv, link, ok, step, dev));
