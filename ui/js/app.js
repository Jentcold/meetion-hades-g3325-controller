// Main window shell: waits for the Python bridge, keeps the state, draws the top bar and routes between pages.
import { PAGES, h, followDpi } from './pages.js';
import { toast } from './toast.js';
import { startEmbers, setGlow, setAnimate } from './embers.js';

const $ = (s) => document.querySelector(s);
const PAGE_NAMES = { home: '', buttons: 'Buttons', macros: 'Macros', lighting: 'Lighting', settings: 'Settings' };

export const ctx = {
  api: null, state: null, page: 'home', scrollTo: null,
  go(page, anchor = null) { this.page = page; this.scrollTo = anchor; render(); },
  active() { return this.state.profiles.find((p) => p.id === this.state.active_id) || this.state.profiles[0]; },
  async call(name, ...args) {
    const r = await this.api[name](...args);
    if (r && r.ok === false) toast(r.error || 'Something went wrong', true);
    else if (/^(set_|select_|save_|new_|delete_|pause_)/.test(name)) { this.state = await this.api.get_state(); drawPill(); }   // keep every page in step
    return r;
  },
  async refresh(rerender = true) {
    this.state = await this.api.get_state();
    drawPill();
    if (rerender) render();
  },
};

// The background glow and embers follow the saved lighting of the active profile.
const syncGlow = () => { if (ctx.state) setAnimate(ctx.state.settings?.animate_bg); if (ctx.state) setGlow(ctx.active().lighting, ctx.state.effects, ctx.state.color_slots, ctx.state.light_timing); };

function render() {
  document.querySelectorAll('#menu button[data-page]').forEach((b) => b.classList.toggle('on', b.dataset.page === ctx.page));
  $('#page-name').textContent = PAGE_NAMES[ctx.page] ? '/ ' + PAGE_NAMES[ctx.page] : '';
  document.body.dataset.page = ctx.page;
  const el = $('#page');
  el.replaceChildren();
  PAGES[ctx.page](el, ctx);
}

// -- top bar: hamburger menu ---------------------------------------------------
function setMenu(open) {
  $('#menu').hidden = !open;
  $('#menu-btn').setAttribute('aria-expanded', String(open));
}

// -- top bar: profile pill (shows about 5 profiles, scrolls the rest) ---------------
function drawPill() {
  syncGlow();                                  // runs after every state update
  const st = ctx.state;
  $('#pill-name').textContent = ctx.active().name;
  $('#pill-list').replaceChildren(...st.profiles.map((p) => h('button', {
    role: 'option', 'aria-selected': String(p.id === st.active_id), class: p.id === st.active_id ? 'on' : '',
    onclick: async () => { setPill(false); await ctx.call('select_profile', p.id); ctx.refresh(); } },
    h('span', { class: 'grow' }, p.name), p.id === st.normal_id ? h('span', { class: 'badge' }, 'Default') : null)));
}
function setPill(open) {
  $('#pill-list').hidden = !open;
  $('#pill-btn').setAttribute('aria-expanded', String(open));
}

async function pollStatus() {
  try {
    const v = await ctx.api.vendor_status();
    $('#vendor-banner').classList.toggle('show', !!v.running);
    const d = await ctx.api.device_status();
    const dot = $('#dev-dot');
    dot.className = 'pill-dot ' + (d.present ? 'ok' : 'warn');
    dot.title = d.present ? (d.dry_run ? 'Mouse connected (test mode)' : 'Mouse connected') : 'Mouse not found';
  } catch { /* window closing */ }
}

function fitToWindow() {
  const z = Math.max(0.72, Math.min(1, innerWidth / 1200, innerHeight / 740));
  document.documentElement.style.zoom = z.toFixed(3);
}
addEventListener('resize', fitToWindow);
fitToWindow();

async function start(api) {
  ctx.api = api;
  await ctx.refresh(false);
  $('#home-link').addEventListener('click', () => { setMenu(false); ctx.go('home'); });
  $('#menu-btn').addEventListener('click', (e) => { e.stopPropagation(); setPill(false); setMenu($('#menu').hidden); });
  document.querySelectorAll('#menu button[data-page]').forEach((b) =>
    b.addEventListener('click', () => { setMenu(false); ctx.go(b.dataset.page); }));
  $('#pill-btn').addEventListener('click', (e) => { e.stopPropagation(); setMenu(false); setPill($('#pill-list').hidden); });
  document.addEventListener('click', (e) => {
    if (!e.target.closest('#menu')) setMenu(false);
    if (!e.target.closest('#profile-pill')) setPill(false);
  });
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape') { setMenu(false); setPill(false); } });
  $('#win-min').addEventListener('click', () => api.win_minimize());
  $('#win-max').addEventListener('click', () => api.win_toggle_maximize());
  $('#win-close').addEventListener('click', () => api.win_close());
  $('.topbar').addEventListener('dblclick', (e) => { if (!e.target.closest('button')) api.win_toggle_maximize(); });
  $('#close-vendor').addEventListener('click', async () => { await ctx.call('close_vendor'); pollStatus(); });
  const setup = () => $('#setup-banner').classList.toggle('show', !ctx.state.settings?.first_write_ok);
  $('#setup-ok').addEventListener('click', async () => { await ctx.call('set_setting', 'first_write_ok', true); await ctx.refresh(false); setup(); });
  setup();
  window.hadesRefresh = () => ctx.refresh();   // Python calls this after tray / auto-switch changes
  render();
  pollStatus();
  setInterval(pollStatus, 3000);
  followDpi(ctx);
  startEmbers();
}

if (window.pywebview?.api) start(window.pywebview.api);
else window.addEventListener('pywebviewready', () => start(window.pywebview.api));
