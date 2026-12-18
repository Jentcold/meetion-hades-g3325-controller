// Main window shell: waits for the Python bridge, keeps the state, routes between pages.
import { PAGES } from './pages.js';
import { toast } from './toast.js';

const $ = (s) => document.querySelector(s);

export const ctx = {
  api: null, state: null, page: 'home', scrollTo: null,
  go(page, anchor = null) { this.page = page; this.scrollTo = anchor; render(); },
  active() { return this.state.profiles.find((p) => p.id === this.state.active_id) || this.state.profiles[0]; },
  async call(name, ...args) {
    const r = await this.api[name](...args);
    if (r && r.ok === false) toast(r.error || 'Something went wrong', true);
    return r;
  },
  async refresh(rerender = true) {
    this.state = await this.api.get_state();
    if (rerender) render();
  },
};


function render() {
  document.querySelectorAll('nav button[data-page]').forEach((b) => b.classList.toggle('on', b.dataset.page === ctx.page));
  const el = $('#page');
  el.replaceChildren();
  PAGES[ctx.page](el, ctx);
}

async function pollStatus() {
  try {
    const v = await ctx.api.vendor_status();
    $('#vendor-banner').classList.toggle('show', !!v.running);
    const d = await ctx.api.device_status();
    $('#dev-dot').className = 'dot ' + (d.present ? 'ok' : 'warn');
    $('#dev-text').textContent = d.present ? (d.dry_run ? 'Mouse connected (test mode)' : 'Mouse connected') : 'Mouse not found';
  } catch { /* window closing */ }
}

async function start(api) {
  ctx.api = api;
  await ctx.refresh(false);
  document.querySelectorAll('nav button[data-page]').forEach((b) =>
    b.addEventListener('click', () => { ctx.page = b.dataset.page; render(); }));
  $('#close-vendor').addEventListener('click', async () => { await ctx.call('close_vendor'); pollStatus(); });
  const setup = () => $('#setup-banner').classList.toggle('show', !ctx.state.settings?.first_write_ok);
  $('#setup-ok').addEventListener('click', async () => { await ctx.call('set_setting', 'first_write_ok', true); await ctx.refresh(false); setup(); });
  setup();
  window.hadesRefresh = () => ctx.refresh();   // Python calls this after tray / auto-switch changes
  render();
  pollStatus();
  setInterval(pollStatus, 3000);
}

if (window.pywebview?.api) start(window.pywebview.api);
else window.addEventListener('pywebviewready', () => start(window.pywebview.api));
