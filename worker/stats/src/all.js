// The sum of the day budgets (budget row <day>:all): every report, live signal, environment report, idea, vote and crash report adds its
// writes here too, and a trigger stops the row at ALL_ROWS. Each route has its own cap; this one holds when several are flooded on the
// same day, so D1 never reaches its free 100,000 writes and refuses everything (the crons and the dashboard too) until midnight UTC.
// What stays outside it, each with its own cap: the website's visits (index.js SITE_ROWS), the update check, the open-app signal and the first-start count
// (latest.js LATEST_CAP, OPEN_CAP, FIRST_CAP), Delete my stats and Delete my votes (never refused because other routes were busy), and the crons.
// test/orcamentos.test.mjs adds them all up.
export const ALL_ROWS = 45000;
export const allKey = (day) => `${day}:all`;
