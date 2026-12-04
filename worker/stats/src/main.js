// The stats Worker's entry (wrangler.jsonc main): only the handler. The Workers runtime takes every named export of the entry module
// as an entrypoint and refuses to start on a constant (index.js exports DAILY_ROWS and more for the tests and the dashboard).
export { default } from './index.js';
