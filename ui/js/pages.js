// The six pages of the main window. Each page is a function (root element, ctx) that builds its DOM.
import { snap, validDpi, roundDpi, pollingFromPos, posFromPolling, POLLING, hidUsage, keyName } from './sliders.js';
import { toast } from './toast.js';
import { openColourPicker } from './colorpick.js';

// -- tiny DOM helper -----------------------------------------------------------
export function h(tag, attrs = {}, ...kids) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs || {})) {
    if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else if (k === 'class') el.className = v;
    else if (v === true) el.setAttribute(k, '');
    else if (v !== false && v != null) el.setAttribute(k, v);
  }
  for (const c of kids.flat()) if (c != null && c !== false) el.append(c instanceof Node ? c : document.createTextNode(c));
  return el;
}
const header = (title, hint) => [h('h1', {}, title), h('p', { class: 'hint' }, hint)];
export function fill(range) {
  const p = ((range.value - range.min) / (range.max - range.min)) * 100;
  range.style.setProperty('--fill', p + '%');
}
const hex = (c) => '#' + c.map((x) => x.toString(16).padStart(2, '0')).join('');
const rgb = (s) => [1, 3, 5].map((i) => parseInt(s.slice(i, i + 2), 16));

export const BUTTON_LABELS = { left: 'Left click', right: 'Right click', wheel_click: 'Wheel click', side_back: 'Side: back',
  side_forward: 'Side: forward', side_third: 'Side: third button', dpi_up: 'DPI +', dpi_down: 'DPI −' };
export const MOUSE_ACTIONS = { 240: 'Left click', 241: 'Right click', 242: 'Middle click', 244: 'Back', 243: 'Forward' };
// Choices copied from the old MeeTion app's button card (Mouse, Media, Windows, DPI, Macro functions).
export const MEDIA = { 387: 'Media player', 205: 'Play / pause', 183: 'Stop', 181: 'Next track', 182: 'Previous track',
  226: 'Mute', 233: 'Volume up', 234: 'Volume down', 404: 'My PC', 545: 'Search', 547: 'Browser home' };
const MEDIA_ORDER = [387, 205, 183, 181, 182, 226, 233, 234];
const WIN_MEDIA = [404, 545, 547];
// Windows shortcuts as key + modifiers (Ctrl 1, Shift 2, Alt 4, Win 8; keys are HID usages).
const SHORTCUTS = [['Desktop', 8, 0x07], ['Run', 8, 0x15], ['Maximise', 8, 0x52], ['Minimise', 8, 0x51],
  ['New', 1, 0x11], ['Cut', 1, 0x1B], ['Copy', 1, 0x06], ['Paste', 1, 0x19], ['Save', 1, 0x16], ['Print', 1, 0x13],
  ['Find', 1, 0x09], ['Undo', 1, 0x1D], ['Redo', 1, 0x1C], ['Select all', 1, 0x04]];
const DPI_ACTIONS = { 1: 'DPI up', 2: 'DPI down', 3: 'DPI loop' };
const MACRO_MODES = { 0: 'Runs once when pressed', 2: 'Loops until any button is pressed', 1: 'Loops until the button is released' };
const MODS = [[1, 'Ctrl'], [2, 'Shift'], [4, 'Alt'], [8, 'Win']];

export function describe(b, macros = []) {
  if (!b) return 'Disabled';
  switch (b.kind) {
    case 'mouse': return MOUSE_ACTIONS[b.value] || 'Mouse button';
    case 'key': case 'combo': {
      const sc = SHORTCUTS.find(([, m, v]) => m === b.mods && v === b.value);
      if (sc) return sc[0];
      return [...MODS.filter(([m]) => b.mods & m).map(([, n]) => n), keyName(b.value)].join(' + ');
    }
    case 'media': return MEDIA[b.value] || 'Media key';
    case 'dpi': return DPI_ACTIONS[b.value] || 'DPI';
    case 'macro': return 'Macro: ' + (macros.find((m) => m.slot === b.value)?.name || `slot ${b.value}`);
    case 'disabled': return 'Disabled';
    case 'fire': return `Fire: ${MOUSE_ACTIONS[b.value] || keyName(b.value)} ${b.mode ? '×' + b.mode : 'nonstop'}`;
    default: return 'Kept from the MeeTion app';
  }
}

const BROWSER_NAMES = { 'brave.exe': 'Brave', 'chrome.exe': 'Chrome', 'msedge.exe': 'Edge', 'firefox.exe': 'Firefox', 'opera.exe': 'Opera', 'opera_gx.exe': 'Opera GX', 'vivaldi.exe': 'Vivaldi' };
const browserName = (exe) => BROWSER_NAMES[exe] || exe;
// "Old School RuneScape - Play - Brave" -> "Old School RuneScape - Play" (the browser's own name is dropped)
const cleanTitle = (t) => t.replace(/\s+[-\u2013\u2014]\s+(Brave|Google Chrome|Microsoft\u200b? Edge|Mozilla Firefox|Opera|Vivaldi)(\s+[-\u2013\u2014].*)?$/i, '').trim();
export function gameLabel(g) {
  if (!g.includes('|')) return g;
  const [exe, words] = g.split('|');
  return `${browserName(exe)}: ${words}`;
}

// The game picker: open programs (games first), a search box, and typing a file name as a fallback.
function openGamePicker(ctx, onPick) {
  const search = h('input', { type: 'text', placeholder: 'Search, or type a file name like valorant.exe', class: 'grow', 'aria-label': 'Search programs' });
  const list = h('div', { class: 'picker-list' });
  let progs = null;
  const close = () => { back.remove(); document.removeEventListener('keydown', esc); };
  const esc = (e) => { if (e.key === 'Escape') close(); };
  const pick = (exe) => { close(); onPick(exe); };
  const row = (p) => h('button', { class: 'item pick', onclick: () => (p.kind === 'browser' ? askWords(p) : pick(p.exe)) },
    h('span', { class: 'grow' }, p.title), h('span', { class: 'muted' }, p.kind === 'browser' ? 'only this site' : p.exe));
  // A browser tab or installed web app: switch only when the window title contains these words.
  const askWords = (p) => {
    const words = h('input', { type: 'text', class: 'grow', value: cleanTitle(p.title), 'aria-label': 'Words in the tab title' });
    const add = () => { const w = words.value.trim().toLowerCase(); if (w) pick(`${p.exe}|${w}`); };
    words.addEventListener('keydown', (e) => { if (e.key === 'Enter') add(); });
    list.replaceChildren(h('p', { class: 'hint', style: 'margin:0 0 10px' }, `Switch to this profile only when the ${browserName(p.exe)} window's title contains these words. Keep a word or two that's always in the site's title, like its name.`),
      h('div', { class: 'row' }, words, h('button', { class: 'btn primary', onclick: add }, 'Add')),
      h('button', { class: 'btn', style: 'margin-top:10px', onclick: draw }, 'Back'));
    words.focus(); words.select();
  };
  const draw = () => {
    const q = search.value.trim().toLowerCase();
    const hit = (p) => !q || p.title.toLowerCase().includes(q) || p.exe.includes(q);
    list.replaceChildren();
    if (!progs) { list.append(h('p', { class: 'muted' }, 'Looking for open programs…')); return; }
    const games = progs.filter((p) => p.kind === 'game' && hit(p)), apps = progs.filter((p) => p.kind === 'app' && hit(p));
    const tabs = progs.filter((p) => p.kind === 'browser' && hit(p));
    if (games.length) list.append(h('div', { class: 'sub' }, 'Games'), ...games.map(row));
    if (tabs.length) list.append(h('div', { class: 'sub', style: 'margin-top:12px' }, 'Browser games and web apps'), ...tabs.map(row));
    if (apps.length) list.append(h('div', { class: 'sub', style: 'margin-top:12px' }, 'Other open apps'), ...apps.map(row));
    if (!games.length && !apps.length && !tabs.length) list.append(h('p', { class: 'muted' }, q ? 'Nothing open matches.' : 'No open programs found. Start the game, then try again.'));
    if (q && /^[\w .()-]+$/.test(q)) list.append(h('button', { class: 'item pick', style: 'margin-top:12px', onclick: () => pick(q) },
      h('span', { class: 'grow' }, `Add "${q.endsWith('.exe') ? q : q + '.exe'}" by name`), h('span', { class: 'muted' }, 'for a game that isn\'t open')));
  };
  search.addEventListener('input', draw);
  search.addEventListener('keydown', (e) => { if (e.key === 'Enter') list.querySelector('.pick')?.click(); });
  const card = h('div', { class: 'card button-card', role: 'dialog', 'aria-label': 'Add a game' },
    h('div', { class: 'row' }, h('h1', { class: 'grow', style: 'margin:0' }, 'Add a game'),
      h('button', { class: 'icon-btn', 'aria-label': 'Close', onclick: close }, '✕')),
    h('p', { class: 'hint', style: 'margin:4px 0 14px' }, 'Start the game first, then pick it here. When it\'s in front, this profile switches on by itself.'),
    h('div', { class: 'row' }, search), list);
  const back = h('div', { class: 'modal-back', onclick: (e) => { if (e.target === back) close(); } }, card);
  document.addEventListener('keydown', esc);
  document.body.append(back);
  draw(); search.focus();
  ctx.api.running_programs().then((r) => { progs = r.programs || []; draw(); });
}

// -- Profiles ------------------------------------------------------------------
function profileSettings(root, ctx) {
  const st = ctx.state;
  const list = h('div', { class: 'list' });
  for (const p of st.profiles) {
    const on = p.id === st.active_id;
    list.append(h('div', { class: 'item' + (on ? ' on' : ''), onclick: async () => { await ctx.call('select_profile', p.id); ctx.refresh(); } },
      h('span', { class: 'grow' }, p.name),
      p.id === st.normal_id && h('span', { class: 'badge' }, 'Default'),
      p.games.length ? h('span', { class: 'hint', style: 'margin:0;color:var(--muted);font-size:12px' }, `${p.games.length} game${p.games.length > 1 ? 's' : ''}`) : null));
  }
  root.append(h('div', { class: 'card' }, h('h2', {}, 'Profiles'), h('p', { class: 'hint' }, 'The default profile is used whenever no linked game is open.'), list,
    h('div', { class: 'row', style: 'margin-top:12px' },
      h('button', { class: 'btn', onclick: async () => { const r = await ctx.call('new_profile', 'New profile'); if (r.ok) { await ctx.call('select_profile', r.id); ctx.refresh(); } } }, 'New profile (copy of this one)'))));

  const p = ctx.active();
  const name = h('input', { type: 'text', value: p.name, maxlength: 40, class: 'grow', 'aria-label': 'Profile name' });
  name.addEventListener('change', async () => { await ctx.call('save_profile', { id: p.id, name: name.value }); ctx.refresh(); });
  const games = h('div', { class: 'chips' }, p.games.length ? p.games.map((g) => h('span', { class: 'chip' }, gameLabel(g),
    h('span', { class: 'x', onclick: async () => { await ctx.call('set_games', p.id, p.games.filter((x) => x !== g)); ctx.refresh(); } }, '×')))
    : h('span', { style: 'color:var(--muted)' }, 'No games yet.'));
  const addGame = async (exe) => { exe = exe.trim().toLowerCase(); if (!exe) return; if (!exe.includes('|') && !exe.endsWith('.exe')) exe += '.exe';
    if (!p.games.includes(exe)) await ctx.call('set_games', p.id, [...p.games, exe]); ctx.refresh(); };
  const picker = h('button', { class: 'btn', onclick: () => openGamePicker(ctx, addGame) }, '+ Add a game');
  root.append(h('div', { class: 'card' }, h('h2', {}, `Profile: ${p.name}`), h('p', { class: 'hint' }, 'When a linked game is in front, this profile switches on by itself.'),
    h('div', { class: 'row' }, h('span', { style: 'width:90px' }, 'Name'), name),
    h('div', { class: 'row' }, h('span', { style: 'width:90px' }, 'Linked games'), h('div', { class: 'grow' }, games)),
    h('div', { class: 'row' }, h('span', { style: 'width:90px' }), picker),
    h('div', { class: 'row', style: 'margin-top:16px' },
      p.id !== st.normal_id && h('button', { class: 'btn', onclick: async () => { await ctx.call('set_normal', p.id); ctx.refresh(); } }, 'Make default'),
      h('span', { class: 'grow' }),
      p.id !== st.normal_id && h('button', { class: 'btn', onclick: async () => { if (await confirmCard({ title: `Delete "${p.name}"?`, text: 'Its buttons, DPI and lighting settings are removed. This can\'t be undone.' })) { await ctx.call('delete_profile', p.id); ctx.refresh(); } } }, 'Delete'))));
}

// A small dot hinting at each effect: your colours for effects that use them, a rainbow for the
// mouse's built-in ones, dark for Off.
function fxDot(e, lt) {
  const d = h('span', { class: 'fx-dot', 'aria-hidden': 'true' });
  const c = lt.colors.map(hex);
  d.style.background = /^off$/i.test(e.name) ? '#222'
    : !e.uses_colors ? 'conic-gradient(#f00, #ff0, #0f0, #0ff, #00f, #f0f, #f00)'
    : lt.same_color ? c[0] : `conic-gradient(${c.join(', ')}, ${c[0]})`;
  return d;
}

// -- Lighting ------------------------------------------------------------------
// The controls are built once and used both on their own tab and (compact) in the Home box.
function lightingControls(ctx, compact = false) {
  const lt = structuredClone(ctx.active().lighting);
  const effects = ctx.state.effects;
  // Edits change a draft; nothing reaches the mouse or the profile until Save.
  const saveBtn = h('button', { class: 'btn primary', disabled: true }, 'Save');
  const undoBtn = h('button', { class: 'btn', disabled: true }, 'Undo changes');
  const state = h('span', { class: 'muted grow' });
  const send = (dirty = true) => {
    saveBtn.disabled = undoBtn.disabled = !dirty; state.textContent = dirty ? 'Not saved yet' : '';
    actionsRow?.classList.toggle('dirty', dirty);
  };
  let actionsRow;
  saveBtn.addEventListener('click', async () => {
    const r = await ctx.call('set_lighting', lt);
    if (r?.ok === false) return;
    await ctx.refresh(false);               // the whole app now shows the saved lighting
    send(false); state.textContent = 'Saved';
  });
  undoBtn.addEventListener('click', () => ctx.refresh());
  const speed = h('input', { type: 'range', min: 0, max: 4, step: 1, value: lt.speed, 'aria-label': 'Speed' });   // right = faster (seen on the real mouse)
  const bright = h('input', { type: 'range', min: 1, max: 4, step: 1, value: lt.brightness });
  let picker, colourSync, speedRow, brightRow;
  const sync = () => {
    const e = effects[lt.effect] || effects[0];
    if (compact) picker.value = lt.effect;
    else picker.querySelectorAll('.chip').forEach((c, i) => c.classList.toggle('on', i === lt.effect));
    speed.disabled = !e.uses_speed; bright.disabled = !e.uses_brightness;
    if (speedRow) { speedRow.style.display = e.uses_speed ? '' : 'none'; brightRow.style.display = e.uses_brightness ? '' : 'none'; }
    [speed, bright].forEach(fill);
    colourSync?.();
  };
  if (compact) {
    picker = h('select', { class: 'grow' }, effects.map((e, i) => h('option', { value: i }, e.name)));
    picker.addEventListener('change', () => { lt.effect = Number(picker.value); sync(); send(); });
  } else {
    picker = h('div', { class: 'effects' });
    effects.forEach((e, i) => picker.append(h('button', { class: 'chip', onclick: () => { lt.effect = i; sync(); send(); } }, fxDot(e, lt), e.name)));
  }
  speed.addEventListener('input', () => { lt.speed = Number(speed.value); fill(speed); });
  speed.addEventListener('change', send);
  bright.addEventListener('input', () => { lt.brightness = Number(bright.value); fill(bright); });
  bright.addEventListener('change', send);
  const lw = compact ? 'width:74px' : 'width:90px';
  // Like the old app, an effect shows only the controls it uses.
  speedRow = h('div', { class: 'row', style: compact ? '' : 'margin-top:16px' }, h('span', { style: lw }, 'Speed'), speed);
  brightRow = h('div', { class: 'row', style: compact ? '' : 'margin-top:16px' }, h('span', { style: lw }, 'Brightness'), bright);
  const effect = [compact ? h('div', { class: 'row' }, h('span', { style: lw }, 'Effect'), picker) : picker, speedRow, brightRow];

  // Colours: all 8 slots the mouse cycles through, only for effects that use your own colours.
  const slots = ctx.state.color_slots || [0, 1, 2, 3, 4, 5, 6, 7];
  const sw = h('div', { class: 'swatches' + (compact ? ' small' : '') });
  const same = h('input', { type: 'checkbox', checked: lt.same_color });
  const note = h('p', { class: 'muted', style: 'margin:8px 0 0' }, 'This effect uses the mouse\'s built-in colours.');
  const drawSwatches = () => {
    sw.replaceChildren();
    slots.forEach((slot, n) => {
      const inp = h('button', { class: 'colour-btn', disabled: lt.same_color && n > 0, 'aria-label': `Colour ${n + 1}: ${hex(lt.colors[slot])}`, title: hex(lt.colors[slot]) });
      inp.style.background = hex(lt.colors[slot]);
      const put = (c) => { lt.colors[slot] = c; if (lt.same_color) lt.colors = lt.colors.map(() => [...c]); };
      inp.addEventListener('click', () => {
        const before = structuredClone(lt.colors);
        openColourPicker(inp, lt.colors[slot], {
          onInput: (c) => { inp.style.background = hex(c); if (lt.same_color) sw.querySelectorAll('.colour-btn').forEach((b) => { b.style.background = hex(c); }); },
          onDone: (c) => { lt.colors = before; put(c); drawSwatches(); send(); },
        });
      });
      sw.append(h('div', { class: 'swatch' }, inp, compact ? null : (lt.same_color && n === 0 ? 'All' : `${n + 1}`)));
    });
  };
  same.addEventListener('change', () => {
    lt.same_color = same.checked;
    if (same.checked) lt.colors = lt.colors.map(() => [...lt.colors[slots[0]]]);
    drawSwatches(); send();
  });
  const sameRow = h('label', { class: 'check', style: 'margin-top:12px' }, same, 'Use one colour');
  const syncColours = () => {
    const own = (effects[lt.effect] || effects[0]).uses_colors;
    sw.style.display = own ? '' : 'none'; sameRow.style.display = own ? '' : 'none'; note.style.display = own ? 'none' : '';
  };
  drawSwatches();
  sync();
  syncColours();
  colourSync = syncColours;
  const colours = [sw, sameRow, note];
  const actions = actionsRow = h('div', { class: 'row save-row' + (compact ? '' : ' page-lighting-save') }, state, undoBtn, saveBtn);
  if (!compact) state.textContent = 'All changes saved';
  return { effect, colours, actions };
}

function lighting(root, ctx) {
  root.append(...header('Lighting', 'Pick an effect and the colours it uses.'));
  const c = lightingControls(ctx);
  root.append(h('div', { class: 'card' }, h('h2', {}, 'Effect'), ...c.effect), h('div', { class: 'card' }, h('h2', {}, 'Effect colours'), ...c.colours), c.actions);
}

// Tap along with the mouse: each tap marks a colour change; the median gap is the time per colour.
// The chosen effect is shown on the mouse (not saved) while measuring; closing puts the saved lighting back.
export const ANIMATED = (e) => !/^(static|off)$/i.test(e.name);
function openTimingCard(ctx, effect, onDone) {
  const saved = ctx.active().lighting;
  const lt = { ...structuredClone(saved), effect, speed: saved.effect === effect ? saved.speed : 2 };
  const e = ctx.state.effects[effect];
  ctx.api.preview_lighting(lt);
  const taps = [];
  const count = h('div', { class: 'tap-count' }, '0 taps');
  const save = h('button', { class: 'btn primary', disabled: true }, 'Use this timing');
  const tapBtn = h('button', { class: 'tap-pad' }, 'Tap here (or press Space) each time the mouse changes colour');
  const gaps = () => taps.slice(1).map((t, i) => (t - taps[i]) / 1000);
  const tap = () => {
    const now = performance.now();
    if (taps.length && now - taps[taps.length - 1] > 30000) taps.length = 0;   // a long pause starts over
    taps.push(now);
    const g = gaps().sort((a, b) => a - b), mid = g[Math.floor(g.length / 2)];
    count.textContent = `${taps.length} tap${taps.length > 1 ? 's' : ''}` + (g.length ? ` · about ${mid.toFixed(2)} s per colour` : '');
    save.disabled = g.length < 4;
  };
  tapBtn.addEventListener('click', tap);
  const key = (ev) => { if (ev.code === 'Space') { ev.preventDefault(); tap(); } else if (ev.key === 'Escape') close(); };
  const close = () => { back.remove(); document.removeEventListener('keydown', key); ctx.api.end_preview(); };
  save.addEventListener('click', async () => {
    const r = await ctx.call('set_light_timing', lt.effect, lt.speed, gaps());
    if (r.ok) { close(); toast(`${e.name}: ${r.seconds.toFixed(2)} s per colour`); onDone?.(); }
  });
  const card = h('div', { class: 'card button-card', role: 'dialog', 'aria-label': 'Measure the light speed' },
    h('div', { class: 'row' }, h('h1', { class: 'grow', style: 'margin:0' }, `Measure ${e.name}`),
      h('button', { class: 'icon-btn', 'aria-label': 'Close', onclick: close }, '✕')),
    h('p', { class: 'hint', style: 'margin:4px 0 14px' }, `Your mouse is showing ${e.name} now${e.uses_speed ? ' at the middle speed' : ''}. Tap in time with it for 6 to 10 colour changes; a missed or extra tap is fine. ${e.uses_speed ? 'One measurement covers every speed. ' : ''}Closing this puts your saved lighting back.`),
    tapBtn, count,
    h('div', { class: 'row', style: 'justify-content:flex-end;margin-top:14px' },
      h('button', { class: 'btn', onclick: () => { taps.length = 0; count.textContent = '0 taps'; save.disabled = true; } }, 'Start over'), save));
  const back = h('div', { class: 'modal-back', onclick: (ev) => { if (ev.target === back) close(); } }, card);
  document.addEventListener('keydown', key);
  document.body.append(back);
  tapBtn.focus();
}

// -- DPI & polling ---------------------------------------------------------------
// Home: one slider whose only stops are the profile's DPI levels; dragging switches the mouse's level.
export function dpiSlider(ctx, onLevel) {
  const p = ctx.active();
  const lv = p.dpi_levels.slice(0, p.dpi_active);
  let cur = Math.max(1, Math.min(p.dpi_current || 1, lv.length));
  const range = h('input', { type: 'range', min: 200, max: 10000, step: 1, value: lv[cur - 1], 'aria-label': 'DPI' });
  const label = h('span', { class: 'val' });
  const nearest = (v) => lv.reduce((best, x, i) => (Math.abs(x - v) < Math.abs(lv[best] - v) ? i : best), 0) + 1;
  const show = () => { range.value = lv[cur - 1]; label.textContent = `${lv[cur - 1]} DPI`; fill(range); };
  range.addEventListener('input', () => { cur = nearest(Number(range.value)); show(); });
  range.addEventListener('change', () => { show(); ctx.call('set_current_dpi', cur); onLevel?.(cur); });
  // The mouse's own DPI buttons: followDpi() announces the level the mouse reports.
  const follow = (e) => {
    if (!range.isConnected) { window.removeEventListener('hades-dpi', follow); return; }
    if (document.activeElement === range) return;            // don't fight a drag in progress
    cur = Math.max(1, Math.min(e.detail, lv.length)); show();
  };
  window.addEventListener('hades-dpi', follow);
  show();
  return h('div', { class: 'row' }, range, label);
}

// Ask the mouse every 0.7 s which DPI level it is on (only while the window is visible),
// so the slider moves when you press the DPI buttons on the mouse.
export function followDpi(ctx) {
  setInterval(async () => {
    if (document.hidden || !ctx.state) return;
    try {
      const r = await ctx.api.read_current_dpi();
      if (!r?.changed) return;
      ctx.active().dpi_current = r.level;
      window.dispatchEvent(new CustomEvent('hades-dpi', { detail: r.level }));
    } catch { /* mouse unplugged: the status dot already says so */ }
  }, 700);
}

export function pollingSlider(ctx) {
  const p = ctx.active();
  const poll = h('input', { type: 'range', min: 0, max: 3, step: 1, value: posFromPolling(p.polling_hz), 'aria-label': 'Polling rate' });
  const label = h('span', { class: 'val' }, `${p.polling_hz} Hz`);
  poll.addEventListener('input', () => { label.textContent = pollingFromPos(poll.value) + ' Hz'; fill(poll); });
  poll.addEventListener('change', () => ctx.call('set_polling', pollingFromPos(poll.value)));
  fill(poll);
  return [h('div', { class: 'row' }, poll, label), h('div', { class: 'stops', style: 'margin-right:96px' }, POLLING.map((x) => h('span', {}, x)))];
}

// Settings: the DPI levels the slider and the mouse's DPI buttons step through.
function levelEditor(ctx) {
  const p = ctx.active();
  const levels = [...p.dpi_levels];
  let active = p.dpi_active;
  const send = () => ctx.call('set_dpi', levels, active);
  const rows = h('div', { class: 'levels' });
  const count = h('select', {}, [1, 2, 3, 4, 5, 6, 7, 8].map((n) => h('option', { value: n, selected: n === active }, `${n} level${n > 1 ? 's' : ''}`)));
  const draw = () => {
    rows.replaceChildren(...levels.map((v, i) => {
      const num = h('input', { type: 'number', min: 200, max: 10000, step: v < 5000 ? 100 : 200, value: v, disabled: i >= active, 'aria-label': `Level ${i + 1}` });
      num.addEventListener('change', () => {
        const n = Number(num.value);
        if (!validDpi(n)) { toast('Use steps of 100 up to 5000, and 200 above that', true); levels[i] = roundDpi(n); num.value = levels[i]; }
        else levels[i] = n;
        send();
      });
      return h('label', { class: 'level' + (i >= active ? ' off' : '') }, h('span', {}, `Level ${i + 1}`), num);
    }));
  };
  count.addEventListener('change', () => { active = Number(count.value); draw(); send(); });
  draw();
  return h('div', { class: 'card', id: 'dpi-levels' }, h('div', { class: 'row', style: 'margin-bottom:12px' }, h('h2', { class: 'grow', style: 'margin:0' }, 'DPI levels'), count),
    h('p', { class: 'hint' }, 'The DPI slider on Home and the DPI buttons on the mouse step through these.'), rows);
}

// -- Buttons ---------------------------------------------------------------------
// An in-app confirm card (instead of the plain Windows pop-up). Resolves true if confirmed.
export function confirmCard({ title, text, yes = 'Delete', danger = true }) {
  return new Promise((done) => {
    const finish = (v) => { back.remove(); document.removeEventListener('keydown', key); done(v); };
    const key = (e) => { if (e.key === 'Escape') finish(false); };
    const yesBtn = h('button', { class: 'btn ' + (danger ? 'danger' : 'primary'), onclick: () => finish(true) }, yes);
    const card = h('div', { class: 'card confirm-card', role: 'alertdialog', 'aria-label': title },
      h('h1', {}, title), h('p', { class: 'hint', style: 'margin:6px 0 18px' }, text),
      h('div', { class: 'row', style: 'justify-content:flex-end' }, h('button', { class: 'btn', onclick: () => finish(false) }, 'Cancel'), yesBtn));
    const back = h('div', { class: 'modal-back', onclick: (e) => { if (e.target === back) finish(false); } }, card);
    document.addEventListener('keydown', key);
    document.body.append(back);
    yesBtn.focus();
  });
}

async function deleteMacro(ctx, m) {
  const users = ctx.state.profiles.reduce((n, p) => n + Object.values(p.buttons).filter((b) => b.kind === 'macro' && b.value === m.slot).length, 0);
  const ok = await confirmCard({ title: `Delete "${m.name}"?`,
    text: users ? `${users === 1 ? 'One button plays' : users + ' buttons play'} this macro. ${users === 1 ? 'It' : 'They'} will be switched off.` : 'No button uses it. This can\'t be undone.' });
  if (!ok) return false;
  const r = await ctx.call('delete_macro', m.slot);
  if (r.ok) toast(r.buttons_cleared ? `Macro deleted; ${r.buttons_cleared} button${r.buttons_cleared > 1 ? 's' : ''} switched off` : 'Macro deleted');
  return r.ok;
}

// The button card: click a button and this opens over the page, like the old app's key card,
// with each kind of function as a tab and its choices as tiles.
const TABS = [['mouse', 'Mouse'], ['fire', 'Fire'], ['key', 'Keyboard'], ['media', 'Media'], ['windows', 'Windows'], ['dpi', 'DPI'], ['macro', 'Macro'], ['disabled', 'Off']];

function tabOf(b) {
  if (b.kind === 'combo' || b.kind === 'key') return SHORTCUTS.some(([, m, v]) => m === b.mods && v === b.value) ? 'windows' : 'key';
  if (b.kind === 'media') return WIN_MEDIA.includes(b.value) ? 'windows' : 'media';
  return TABS.some(([k]) => k === b.kind) ? b.kind : 'mouse';
}

export function openButtonCard(ctx, index, onSaved) {
  const nm = ctx.state.buttons[index];
  const cur = ctx.active().buttons[index] || { kind: 'disabled', value: 0, mods: 0, mode: 0 };
  let b = { ...cur };
  let tab = tabOf(cur);
  const macros = ctx.macros || [];
  const now = h('span', { class: 'muted' });
  const tabs = h('div', { class: 'seg', role: 'tablist' });
  const body = h('div', { class: 'card-body' });
  const save = async (nb) => {
    b = { kind: nb.kind, value: nb.value ?? 0, mods: nb.mods ?? 0, mode: nb.mode ?? 0 };
    const r = await ctx.call('set_binding', index, b);
    if (r.ok) { await ctx.refresh(false); onSaved?.(); }
    draw();
  };
  const tile = (label, on, pickIt, sub) => h('button', { class: 'tile' + (on ? ' on' : ''), onclick: pickIt }, label, sub ? h('small', {}, sub) : null);
  const tiles = (...xs) => h('div', { class: 'tiles' }, ...xs);
  const draw = () => {
    now.textContent = 'Now: ' + describe(b, macros);
    tabs.replaceChildren(...TABS.map(([k, n]) => h('button', { class: 'seg-btn' + (k === tab ? ' on' : ''), role: 'tab', onclick: () => { tab = k; draw(); } }, n)));
    body.replaceChildren();
    if (!TABS.some(([k]) => k === b.kind) && b.kind !== 'combo')
      body.append(h('p', { class: 'hint' }, 'This button has a setting from the MeeTion app that this app keeps as it is. Pick anything below to replace it.'));
    if (tab === 'mouse') body.append(tiles(...Object.entries(MOUSE_ACTIONS).map(([v, n]) =>
      tile(n, b.kind === 'mouse' && b.value === Number(v), () => save({ kind: 'mouse', value: Number(v) })))));
    else if (tab === 'media') body.append(tiles(...MEDIA_ORDER.map((v) =>
      tile(MEDIA[v], b.kind === 'media' && b.value === v, () => save({ kind: 'media', value: v })))));
    else if (tab === 'windows') body.append(tiles(
      ...WIN_MEDIA.map((v) => tile(MEDIA[v], b.kind === 'media' && b.value === v, () => save({ kind: 'media', value: v }))),
      ...SHORTCUTS.map(([n, m, v]) => tile(n, (b.kind === 'key' || b.kind === 'combo') && b.mods === m && b.value === v,
        () => save({ kind: 'key', value: v, mods: m }), [...MODS.filter(([x]) => m & x).map(([, t]) => t), keyName(v)].join(' + ')))));
    else if (tab === 'dpi') body.append(tiles(...Object.entries(DPI_ACTIONS).map(([v, n]) =>
      tile(n, b.kind === 'dpi' && b.value === Number(v), () => save({ kind: 'dpi', value: Number(v) })))));
    else if (tab === 'fire') {
      // The old app's Fire function: press something several times quickly (a burst) per click.
      const f = b.kind === 'fire' ? { ...b } : { kind: 'fire', value: 240, mods: 10, mode: 3 };
      const isFire = b.kind === 'fire';
      const fire = (patch) => save({ ...f, ...patch });
      const cap = h('button', { class: 'tile' + (isFire && !MOUSE_ACTIONS[f.value] ? ' on' : '') },
        isFire && !MOUSE_ACTIONS[f.value] ? keyName(f.value) : 'A key…', h('small', {}, 'Click, then press it'));
      cap.addEventListener('keydown', (e) => {
        e.preventDefault(); e.stopPropagation();
        const u = hidUsage(e.code);
        if (u != null && !(u >= 224 && u <= 231)) fire({ value: u });
      });
      const rate = h('input', { type: 'range', min: 1, max: 100, step: 1, value: Math.min(100, f.mods || 10), 'aria-label': 'Time between shots' });
      const rateLbl = h('span', { class: 'val' }, `${rate.value} ms`);
      rate.addEventListener('input', () => { rateLbl.textContent = `${rate.value} ms`; fill(rate); });
      rate.addEventListener('change', () => fire({ mods: Number(rate.value) }));
      fill(rate);
      const shots = [2, 3, 4, 5, 10];
      const custom = h('input', { type: 'number', min: 1, max: 255, value: f.mode || 3, style: 'width:72px', 'aria-label': 'Number of shots' });
      custom.addEventListener('change', () => fire({ mode: Math.max(1, Math.min(255, Number(custom.value) || 1)) }));
      body.append(
        h('p', { class: 'hint', style: 'margin:0 0 12px' }, 'Each press fires a quick burst — handy in shooters.'),
        h('div', { class: 'sub' }, 'What it presses'),
        tiles(...[240, 241, 242].map((v) => tile(MOUSE_ACTIONS[v], isFire && f.value === v, () => fire({ value: v }))), cap),
        h('div', { class: 'sub', style: 'margin-top:14px' }, 'Shots per press'),
        tiles(...shots.map((n) => tile(`${n} shots`, isFire && f.mode === n, () => fire({ mode: n }))),
          tile('Nonstop', isFire && f.mode === 0, () => fire({ mode: 0 }), 'While held'),
          h('label', { class: 'tile' + (isFire && f.mode && !shots.includes(f.mode) ? ' on' : '') }, 'Other', custom)),
        h('div', { class: 'sub', style: 'margin-top:14px' }, 'Time between shots'),
        h('div', { class: 'row' }, rate, rateLbl));
    }
    else if (tab === 'disabled') body.append(tiles(tile('Do nothing', b.kind === 'disabled', () => save({ kind: 'disabled' }), 'The button is switched off')));
    else if (tab === 'key') {
      const isKey = b.kind === 'key' || b.kind === 'combo';
      const cap = h('button', { class: 'capture' }, isKey && b.value ? describe(b) : 'Click here, then press a key');
      cap.addEventListener('focus', () => { if (!(isKey && b.value)) cap.textContent = 'Press a key…'; });
      cap.addEventListener('keydown', (e) => {
        e.preventDefault(); e.stopPropagation();
        const u = hidUsage(e.code);
        if (u == null || (u >= 224 && u <= 231)) return;      // wait for a non-modifier key
        save({ kind: 'key', value: u, mods: (e.ctrlKey ? 1 : 0) | (e.shiftKey ? 2 : 0) | (e.altKey ? 4 : 0) | (e.metaKey ? 8 : 0) });
      });
      body.append(cap, h('p', { class: 'hint', style: 'margin:10px 0 0' }, 'Hold Ctrl, Shift, Alt or Win together with the key to make a shortcut.'));
    } else if (tab === 'macro') {
      if (!macros.length) {
        body.append(h('p', { class: 'hint' }, 'You have no macros yet.'),
          h('button', { class: 'btn primary', onclick: () => { close(); ctx.openMacro = 'new'; ctx.go('macros'); } }, 'Make a macro'));
      } else {
        const isMac = b.kind === 'macro';
        body.append(h('div', { class: 'sub' }, 'Macro'), tiles(...macros.map((m) =>
          tile(m.name, isMac && b.value === m.slot, () => save({ kind: 'macro', value: m.slot, mode: isMac ? b.mode : 0 })))),
        h('div', { class: 'sub', style: 'margin-top:14px' }, 'How it runs'), tiles(...Object.entries(MACRO_MODES).map(([v, n]) =>
          tile(n, isMac && b.mode === Number(v), () => save({ kind: 'macro', value: isMac ? b.value : macros[0].slot, mode: Number(v) })))));
      }
    }
  };
  const close = () => { back.remove(); document.removeEventListener('keydown', esc); onSaved?.(); };
  const esc = (e) => { if (e.key === 'Escape') close(); };
  const card = h('div', { class: 'card button-card', role: 'dialog', 'aria-label': BUTTON_LABELS[nm] || nm },
    h('div', { class: 'row' }, h('h1', { class: 'grow', style: 'margin:0' }, BUTTON_LABELS[nm] || nm),
      h('button', { class: 'icon-btn', 'aria-label': 'Close', onclick: () => close() }, '✕')),
    now, tabs, body,
    h('div', { class: 'row', style: 'justify-content:flex-end;margin-top:18px' }, h('button', { class: 'btn primary', onclick: () => close() }, 'Done')));
  const back = h('div', { class: 'modal-back', onclick: (e) => { if (e.target === back) close(); } }, card);
  document.addEventListener('keydown', esc);
  draw();
  document.body.append(back);
}

function buttons(root, ctx) {
  root.append(...header('Buttons', 'Click a button on the mouse, or in the list, to change what it does. Left click and scrolling stay fixed so the mouse always works.'));
  const view = h('div', { class: 'mouse-view' });
  const list = h('div', { class: 'list' });
  const names = ctx.state.buttons;
  let mouse = null;
  const draw = () => {
    list.replaceChildren(...Object.entries(names).map(([i, nm]) => h('div', { class: 'item', onclick: () => pick(i) },
      h('span', { class: 'grow' }, BUTTON_LABELS[nm]),
      h('span', { class: 'muted' }, Number(i) === 0 ? 'fixed' : describe(ctx.active().buttons[i], ctx.macros)))));
    mouse?.update?.();
  };
  const pick = (i) => { if (Number(i) === 0) { toastFixed(); return; } openButtonCard(ctx, Number(i), draw); };
  root.append(h('div', { class: 'mouse-wrap' }, view, h('div', { class: 'card', style: 'margin:0' }, list)));
  ctx.macros = ctx.macros || [];
  draw();
  ctx.api.macros().then((r) => { ctx.macros = r.macros || []; draw(); });
  import('./mouse.js')
    .then((m) => { mouse = m.mountMouse(view, { names, labels: BUTTON_LABELS, describe: (i) => describe(ctx.active().buttons[i], ctx.macros), onPick: pick }); })
    .catch(() => {});
}

function toastFixed() { import('./toast.js').then((t) => t.toast('Left click can\'t be changed, so the mouse always works.')); }

const TRASH = () => { const t = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); t.setAttribute('viewBox', '0 0 24 24'); t.setAttribute('width', '16'); t.setAttribute('height', '16'); t.setAttribute('aria-hidden', 'true');
  t.innerHTML = '<path d="M4 7h16M10 11v6M14 11v6M6 7l1 12a2 2 0 0 0 2 2h6a2 2 0 0 0 2-2l1-12M9 7V4h6v3" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/>'; return t; };

// -- Macros ----------------------------------------------------------------------
function stepLabel([t, v]) {
  if (t === 0) return `wait ${v} ms`;
  const what = t <= 2 ? keyName(v) : MOUSE_ACTIONS[v] || `mouse ${v}`;
  return `${what} ${t % 2 ? 'down' : 'up'}`;
}

function macros(root, ctx) {
  root.append(...header('Macros', 'Macros live on the mouse, so they work in every game, even without this app running. Up to 12.'));
  const listCard = h('div', { class: 'card' });
  const editCard = h('div', { class: 'card' });
  root.append(listCard, editCard);
  let all = [];
  let cur = null;
  const load = async () => {
    all = (await ctx.api.macros()).macros || [];
    ctx.macros = all;
    listCard.replaceChildren(h('h2', {}, `Your macros (${all.length} of 12)`),
      h('div', { class: 'list' }, all.length ? all.map((m) => h('div', { class: 'item' + (cur?.slot === m.slot ? ' on' : ''), onclick: () => edit(structuredClone(m)) },
        h('span', { class: 'grow' }, m.name), h('span', { style: 'color:var(--muted);font-size:12px' }, `${m.steps.filter((s) => s[0] === 1 || s[0] === 3).length} presses`),
        h('button', { class: 'icon-btn trash', 'aria-label': `Delete ${m.name}`, title: 'Delete',
          onclick: async (e) => { e.stopPropagation(); if (await deleteMacro(ctx, m)) { if (cur?.slot === m.slot) { editCard.replaceChildren(); cur = null; } load(); } } }, TRASH())))
        : h('span', { style: 'color:var(--muted)' }, 'No macros yet.')),
      h('div', { class: 'row', style: 'margin-top:12px' }, h('button', { class: 'btn primary', disabled: all.length >= 12, onclick: () => edit({ name: 'New macro', steps: [], repeat: 1 }) }, 'New macro')));
  };
  const edit = (m) => {
    cur = m;
    load();
    let recording = false, last = null;
    const timing = h('input', { type: 'checkbox', checked: true });
    const name = h('input', { type: 'text', value: m.name, maxlength: 40, class: 'grow' });
    const repeat = h('input', { type: 'number', min: 1, max: 65535, value: m.repeat });
    const steps = h('div', { class: 'steps' });
    const pad = h('div', { tabindex: 0, class: 'card', style: 'margin:0;text-align:center;color:var(--muted);cursor:pointer;outline:none' }, 'Click here, then press Record');
    const recBtn = h('button', { class: 'btn' }, 'Record');
    const drawSteps = () => {
      steps.replaceChildren(...m.steps.map((s, i) => h('div', { class: 'step' + (s[0] === 0 ? ' delay' : '') },
        h('span', { class: 'grow' }, stepLabel(s)),
        s[0] === 0 && (() => { const d = h('input', { type: 'number', min: 10, step: 10, value: s[1], style: 'width:80px' }); d.addEventListener('change', () => { s[1] = Math.max(10, Math.round(Number(d.value) / 10) * 10); drawSteps(); }); return d; })(),
        h('button', { class: 'icon-btn trash small', 'aria-label': 'Remove this step', title: 'Remove step', onclick: () => { m.steps.splice(i, 1); drawSteps(); } }, TRASH()))));
      if (!m.steps.length) steps.append(h('span', { style: 'color:var(--muted)' }, 'No steps yet.'));
    };
    const add = (t, v) => {
      const now = performance.now();
      if (timing.checked && last !== null) { const ms = Math.round((now - last) / 10) * 10; if (ms > 0) m.steps.push([0, ms]); }
      last = now; m.steps.push([t, v]); drawSteps(); steps.scrollTop = steps.scrollHeight;
    };
    const held = new Set();
    pad.addEventListener('keydown', (e) => { if (!recording) return; e.preventDefault(); const u = hidUsage(e.code); if (u != null && !held.has(u)) { held.add(u); add(1, u); } });
    pad.addEventListener('keyup', (e) => { if (!recording) return; e.preventDefault(); const u = hidUsage(e.code); if (u != null) { held.delete(u); add(2, u); } });
    const MB = { 0: 240, 1: 242, 2: 241, 3: 244, 4: 243 };
    pad.addEventListener('mousedown', (e) => { if (recording && MB[e.button]) { e.preventDefault(); add(3, MB[e.button]); } });
    pad.addEventListener('mouseup', (e) => { if (recording && MB[e.button]) add(4, MB[e.button]); });
    pad.addEventListener('contextmenu', (e) => e.preventDefault());
    recBtn.addEventListener('click', () => {
      recording = !recording;
      recBtn.replaceChildren(recording ? h('span', { class: 'rec' }) : '', recording ? ' Stop' : 'Record');
      pad.textContent = recording ? 'Recording — press keys or click here' : 'Click here, then press Record';
      if (recording) { last = null; pad.focus(); }
    });
    editCard.replaceChildren(h('h2', {}, m.slot ? 'Edit macro' : 'New macro'),
      h('div', { class: 'row' }, h('span', { style: 'width:70px' }, 'Name'), name),
      h('div', { class: 'row' }, recBtn, h('label', { class: 'check' }, timing, 'Record the pauses between presses'),
        h('span', { class: 'grow' }), h('button', { class: 'btn small', onclick: () => { m.steps.push([0, 50]); drawSteps(); } }, '+ pause')),
      h('div', { style: 'margin:12px 0' }, pad), steps,
      h('div', { class: 'row', style: 'margin-top:12px' }, h('span', {}, 'Play'), repeat, h('span', {}, 'time(s) per press'), h('span', { class: 'grow' }),
        m.slot && h('button', { class: 'btn danger-ghost', onclick: async () => { if (await deleteMacro(ctx, m)) { editCard.replaceChildren(); cur = null; load(); } } }, TRASH(), ' Delete macro'),
        h('button', { class: 'btn primary', onclick: async () => {
          m.name = name.value || 'Macro'; m.repeat = Math.max(1, Number(repeat.value) || 1);
          const r = await ctx.call('save_macro', m);
          if (r.ok) { m.slot = r.slot; toast('Saved to the mouse'); edit(m); }
        } }, 'Save to mouse')));
    drawSteps();
  };
  const want = ctx.openMacro; ctx.openMacro = null;
  if (want === 'new') edit({ name: 'New macro', steps: [], repeat: 1 });
  else if (want) ctx.api.macros().then((r) => { const m = (r.macros || []).find((x) => x.slot === want); if (m) edit(structuredClone(m)); });
  else load();
}

// -- Settings --------------------------------------------------------------------
function settings(root, ctx) {
  root.append(...header('Settings', 'Profiles, linked games, DPI levels and app options.'));
  profileSettings(root, ctx);
  root.append(levelEditor(ctx));
  if (ctx.scrollTo) { const t = root.querySelector(ctx.scrollTo); ctx.scrollTo = null; t?.scrollIntoView(); }
  const s = ctx.state.settings || {};
  const auto = h('input', { type: 'checkbox', checked: !!s.autostart });
  auto.addEventListener('change', () => ctx.call('set_setting', 'autostart', auto.checked));
  const pause = h('input', { type: 'checkbox', checked: !!ctx.state.paused });
  pause.addEventListener('change', async () => { await ctx.call('pause_autoswitch', pause.checked); ctx.refresh(false); });
  // Background: on/off, and how fast each effect changes colour on the real mouse.
  const anim = h('input', { type: 'checkbox', checked: s.animate_bg !== false });
  anim.addEventListener('change', () => ctx.call('set_setting', 'animate_bg', anim.checked));
  const tlist = h('div', { class: 'list tight' });
  const drawTimes = () => tlist.replaceChildren(...ctx.state.effects.map((e, i) => [e, i]).filter(([e]) => ANIMATED(e)).map(([e, i]) => {
    const t = ctx.state.light_timing?.[String(i)];
    return h('div', { class: 'item', style: 'cursor:default' }, h('span', { class: 'grow' }, e.name),
      h('span', { class: 'muted' }, t ? `${t.seconds.toFixed(2)} s per colour${t.measured ? '' : ' (built in)'}` : 'estimated'),
      h('button', { class: 'btn small', onclick: () => openTimingCard(ctx, i, async () => { await ctx.refresh(false); drawTimes(); }) }, t?.measured ? 'Measure again' : 'Measure'));
  }));
  drawTimes();
  root.append(h('div', { class: 'card', id: 'background' }, h('h2', {}, 'Background'),
    h('label', { class: 'check' }, anim, 'Animate the background with the mouse lighting'),
    h('p', { class: 'hint', style: 'margin:12px 0 8px' }, 'The app can\'t see your mouse\'s lights, so it uses these timings to keep the background in step. Measure an effect if it drifts.'),
    tlist));

  // Tray panel shortcut: click the box, press the new combination.
  const pretty = (c) => c.split('+').map((p) => (p.length > 1 ? p[0].toUpperCase() + p.slice(1) : p.toUpperCase())).join(' + ');
  const KEYS = { Control: 'ctrl', Alt: 'alt', Shift: 'shift', Meta: 'win' };
  const hk = h('button', { class: 'capture hotkey', 'aria-label': 'Tray panel shortcut' }, pretty(s.tray_hotkey || 'ctrl+alt+h'));
  hk.addEventListener('focus', () => { hk.textContent = 'Press the new shortcut…'; });
  hk.addEventListener('blur', () => { hk.textContent = pretty(ctx.state.settings?.tray_hotkey || 'ctrl+alt+h'); });
  hk.addEventListener('keydown', async (e) => {
    e.preventDefault();
    if (e.key === 'Escape') { hk.blur(); return; }
    if (KEYS[e.key]) return;                                       // wait for the main key
    const key = /^Key[A-Z]$/.test(e.code) ? e.code.slice(3) : /^Digit\d$/.test(e.code) ? e.code.slice(5) : /^F\d{1,2}$/.test(e.key) ? e.key : null;
    const mods = [e.ctrlKey && 'ctrl', e.altKey && 'alt', e.shiftKey && 'shift', e.metaKey && 'win'].filter(Boolean);
    if (!key) { toast('Use a letter, number or F1–F12 with Ctrl, Alt, Shift or Win', true); return; }
    if (!mods.length) { toast('Hold Ctrl, Alt, Shift or Win with the key', true); return; }
    const r = await ctx.call('set_hotkey', [...mods, key.toLowerCase()].join('+'));
    if (r.ok) { toast('Shortcut changed to ' + pretty(r.hotkey)); hk.blur(); hk.textContent = pretty(r.hotkey); }
  });
  root.append(h('div', { class: 'card' }, h('h2', {}, 'Tray panel shortcut'),
    h('p', { class: 'hint', style: 'margin:0 0 10px' }, 'Opens or closes the quick panel from anywhere. Click the box and press a new shortcut to change it.'), hk));
  root.append(h('div', { class: 'card' },
    h('label', { class: 'check' }, auto, 'Start with Windows (in the tray, no window)'),
    h('label', { class: 'check', style: 'margin-top:10px' }, pause, 'Pause automatic game profiles')));

  // Hidden developer switch: Ctrl+Shift+D on this page shows it.
  const dry = h('input', { type: 'checkbox', checked: !!s.dry_run });
  dry.addEventListener('change', () => ctx.call('set_setting', 'dry_run', dry.checked));
  const dev = h('div', { class: 'card', style: s.dry_run ? '' : 'display:none' },
    h('label', { class: 'check' }, dry, 'Test mode: log commands instead of sending them to the mouse'));
  root.append(dev);
  const onKey = (e) => { if (e.ctrlKey && e.shiftKey && e.code === 'KeyD') dev.style.display = ''; };
  document.addEventListener('keydown', onKey);
  new MutationObserver((_, o) => { if (!root.contains(dev)) { document.removeEventListener('keydown', onKey); o.disconnect(); } }).observe(root, { childList: true });
}

// -- Home ------------------------------------------------------------------------
// One screen with everything: double-click a box's title to open its own tab.
function box(ctx, title, page, ...kids) {
  return h('section', { class: 'card box' },
    h('h2', { class: 'box-title', title: 'Double-click to open the full page', ondblclick: () => ctx.go(...page.split('#').map((x, i) => (i ? '#' + x : x))) }, title), ...kids);
}

function home(root, ctx) {
  const names = ctx.state.buttons;
  let sel = null, mouse = null;

  // Buttons box: every button and what it does; picking one opens its card.
  const list = h('div', { class: 'list tight' });
  const drawButtons = () => {
    list.replaceChildren(...Object.entries(names).map(([i, nm]) => h('div', { class: 'item', onclick: () => pick(i) },
      h('span', { class: 'grow' }, BUTTON_LABELS[nm]),
      h('span', { class: 'muted' }, Number(i) === 0 ? 'fixed' : describe(ctx.active().buttons[i], ctx.macros)))));
    mouse?.update?.();
  };
  const pick = (i) => { if (Number(i) === 0) { toastFixed(); return; } openButtonCard(ctx, Number(i), drawButtons); };

  // Macros box: the list; opening one goes to the Macros tab.
  const mlist = h('div', { class: 'list tight' });
  const drawMacros = () => mlist.replaceChildren(...(ctx.macros.length ? ctx.macros.map((m) => h('div', { class: 'item', onclick: () => { ctx.openMacro = m.slot; ctx.go('macros'); } },
    h('span', { class: 'grow' }, m.name), h('span', { class: 'muted' }, `slot ${m.slot}`))) : [h('span', { class: 'muted' }, 'No macros yet.')]),
    h('button', { class: 'btn small', style: 'margin-top:8px', onclick: () => { ctx.openMacro = 'new'; ctx.go('macros'); } }, 'New macro'));

  const light = lightingControls(ctx, true);
  const view = h('div', { class: 'home-mouse' });

  root.append(h('div', { class: 'home' },
    view,
    h('div', { class: 'col left' },
      box(ctx, 'Buttons', 'buttons', list),
      box(ctx, 'Macros', 'macros', mlist)),
    h('div', { class: 'col right' },
      box(ctx, 'DPI & polling', 'settings#dpi-levels', h('div', { class: 'sub' }, 'DPI'), dpiSlider(ctx), h('div', { class: 'sub' }, 'Polling rate'), ...pollingSlider(ctx)),
      box(ctx, 'Lighting', 'lighting', ...light.effect, ...light.colours, light.actions))));

  ctx.macros = ctx.macros || [];
  drawButtons(); drawMacros();
  ctx.api.macros().then((r) => { ctx.macros = r.macros || []; drawButtons(); drawMacros(); });
  import('./mouse.js')
    .then((m) => { mouse = m.mountMouse(view, { names, labels: BUTTON_LABELS, describe: (i) => describe(ctx.active().buttons[i], ctx.macros), onPick: pick, logoColor: ctx.active().lighting.colors[0] }); })
    .catch(() => {});
}

export const PAGES = { home, buttons, lighting, macros, settings };
