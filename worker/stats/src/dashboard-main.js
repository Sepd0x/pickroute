// The dashboard Worker's entry (wrangler.dashboard.jsonc main): only the handler (fetch and scheduled). The Workers runtime takes
// every named export of the entry module as an entrypoint and refuses to start on a constant (dashboard.js exports DAILY_CRON and more).
export { default } from './dashboard.js';
