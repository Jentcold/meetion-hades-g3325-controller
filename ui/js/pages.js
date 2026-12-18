// The six pages of the main window. Each page is a function (root element, ctx) that builds its DOM.
import { snap, validDpi, roundDpi, pollingFromPos, posFromPolling, POLLING, hidUsage, keyName } from './sliders.js';
import { toast } from './toast.js';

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
export const MEDIA = { 233: 'Volume up', 234: 'Volume down', 226: 'Mute', 205: 'Play / pause', 181: 'Next track', 182: 'Previous track' };
const DPI_ACTIONS = { 1: 'DPI up', 2: 'DPI down', 3: 'DPI cycle' };
const MACRO_MODES = { 0: 'Play the set number of times', 1: 'Repeat while held', 2: 'Press to start / stop' };
const MODS = [[1, 'Ctrl'], [2, 'Shift'], [4, 'Alt'], [8, 'Win']];

export function describe(b, macros = []) {
  if (!b) return 'Disabled';
  switch (b.kind) {
    case 'mouse': return MOUSE_ACTIONS[b.value] || 'Mouse button';
    case 'key': case 'combo': return [...MODS.filter(([m]) => b.mods & m).map(([, n]) => n), keyName(b.value)].join(' + ');
    case 'media': return MEDIA[b.value] || 'Media key';
    case 'dpi': return DPI_ACTIONS[b.value] || 'DPI';
    case 'macro': return 'Macro: ' + (macros.find((m) => m.slot === b.value)?.name || `slot ${b.value}`);
    case 'disabled': return 'Disabled';
    default: return 'Kept from the MeeTion app';
  }
}

// -- Profiles ------------------------------------------------------------------
function profiles(root, ctx) {
  const st = ctx.state;
  root.append(...header('Profiles', 'Pick a profile to send it to the mouse. Games you add switch to their profile automatically.'));
  const list = h('div', { class: 'list' });
  for (const p of st.profiles) {
    const on = p.id === st.active_id;
    list.append(h('div', { class: 'item' + (on ? ' on' : ''), onclick: async () => { await ctx.call('select_profile', p.id); ctx.refresh(); } },
      h('span', { class: 'grow' }, p.name),
      p.id === st.normal_id && h('span', { class: 'badge' }, 'Normal use'),
      p.games.length ? h('span', { class: 'hint', style: 'margin:0;color:var(--muted);font-size:12px' }, `${p.games.length} game${p.games.length > 1 ? 's' : ''}`) : null));
  }
  root.append(h('div', { class: 'card' }, list,
    h('div', { class: 'row', style: 'margin-top:12px' },
      h('button', { class: 'btn', onclick: async () => { const r = await ctx.call('new_profile', 'New profile'); if (r.ok) { await ctx.call('select_profile', r.id); ctx.refresh(); } } }, 'New profile (copy of this one)'))));

  const p = ctx.active();
  const name = h('input', { type: 'text', value: p.name, maxlength: 40, class: 'grow' });
  name.addEventListener('change', async () => { await ctx.call('save_profile', { id: p.id, name: name.value }); ctx.refresh(); });
  const games = h('div', { class: 'chips' }, p.games.length ? p.games.map((g) => h('span', { class: 'chip' }, g,
    h('span', { class: 'x', onclick: async () => { await ctx.call('set_games', p.id, p.games.filter((x) => x !== g)); ctx.refresh(); } }, '×')))
    : h('span', { style: 'color:var(--muted)' }, 'No games yet.'));
  const picker = h('select', {}, h('option', { value: '' }, 'Add a running program…'));
  ctx.api.running_programs().then((r) => (r.programs || []).forEach((e) => picker.append(h('option', { value: e }, e))));
  picker.addEventListener('change', async () => { if (picker.value) { await ctx.call('set_games', p.id, [...p.games, picker.value]); ctx.refresh(); } });
  const typed = h('input', { type: 'text', placeholder: 'or type a file name, e.g. valorant.exe' });
  typed.addEventListener('keydown', async (e) => {
    if (e.key === 'Enter' && typed.value.trim()) {
      const exe = typed.value.trim().toLowerCase();
      await ctx.call('set_games', p.id, [...p.games, exe.endsWith('.exe') ? exe : exe + '.exe']); ctx.refresh();
    }
  });
  root.append(h('div', { class: 'card' }, h('h2', {}, 'This profile'),
    h('div', { class: 'row' }, h('span', { style: 'width:90px' }, 'Name'), name),
    h('div', { class: 'row' }, h('span', { style: 'width:90px' }, 'Games'), h('div', { class: 'grow' }, games)),
    h('div', { class: 'row' }, h('span', { style: 'width:90px' }), picker, typed),
    h('div', { class: 'row', style: 'margin-top:16px' },
      p.id !== st.normal_id && h('button', { class: 'btn', onclick: async () => { await ctx.call('set_normal', p.id); ctx.refresh(); } }, 'Use for normal use'),
      h('span', { class: 'grow' }),
      p.id !== st.normal_id && h('button', { class: 'btn', onclick: async () => { if (confirm(`Delete "${p.name}"?`)) { await ctx.call('delete_profile', p.id); ctx.refresh(); } } }, 'Delete'))));
}

// -- Lighting ------------------------------------------------------------------
function lighting(root, ctx) {
  const p = ctx.active();
  const lt = structuredClone(p.lighting);
  const effects = ctx.state.effects;
  root.append(...header('Lighting', 'The logo shows one colour per DPI level, so you can tell which level you are on.'));
  const send = () => ctx.call('set_lighting', lt);
  const grid = h('div', { class: 'effects' });
  const speed = h('input', { type: 'range', min: 0, max: 4, step: 1, value: 4 - lt.speed });
  const bright = h('input', { type: 'range', min: 1, max: 4, step: 1, value: lt.brightness });
  const sync = () => {
    const e = effects[lt.effect] || effects[0];
    grid.querySelectorAll('.chip').forEach((c, i) => c.classList.toggle('on', i === lt.effect));
    speed.disabled = !e.uses_speed; bright.disabled = !e.uses_brightness;
    [speed, bright].forEach(fill);
  };
  effects.forEach((e, i) => grid.append(h('button', { class: 'chip', onclick: () => { lt.effect = i; sync(); send(); } }, e.name)));
  speed.addEventListener('input', () => { lt.speed = 4 - Number(speed.value); fill(speed); });
  speed.addEventListener('change', send);
  bright.addEventListener('input', () => { lt.brightness = Number(bright.value); fill(bright); });
  bright.addEventListener('change', send);
  root.append(h('div', { class: 'card' }, h('h2', {}, 'Effect'), grid,
    h('div', { class: 'row', style: 'margin-top:16px' }, h('span', { style: 'width:90px' }, 'Speed'), speed),
    h('div', { class: 'row' }, h('span', { style: 'width:90px' }, 'Brightness'), bright)));

  const sw = h('div', { class: 'swatches' });
  const same = h('input', { type: 'checkbox', checked: lt.same_color });
  const drawSwatches = () => {
    sw.replaceChildren();
    lt.colors.forEach((c, i) => {
      const inp = h('input', { type: 'color', value: hex(c), disabled: lt.same_color && i > 0 });
      inp.addEventListener('input', () => { lt.colors[i] = rgb(inp.value); if (lt.same_color) lt.colors = lt.colors.map(() => rgb(inp.value)); });
      inp.addEventListener('change', () => { drawSwatches(); send(); });
      sw.append(h('div', { class: 'swatch' }, inp, lt.same_color && i === 0 ? 'All levels' : `Level ${i + 1}`));
    });
  };
  same.addEventListener('change', () => { lt.same_color = same.checked; drawSwatches(); send(); });
  drawSwatches();
  root.append(h('div', { class: 'card' }, h('h2', {}, 'Colours'), sw,
    h('label', { class: 'check', style: 'margin-top:14px' }, same, 'Same colour on every DPI level')));
  sync();
}

// -- DPI & polling ---------------------------------------------------------------
function dpi(root, ctx) {
  const p = ctx.active();
  const levels = [...p.dpi_levels];
  let active = p.dpi_active;
  const snaps = ctx.state.snap_values;
  root.append(...header('DPI & Polling', 'Sliders stick to your favourite values (Settings → snap values). You can also type an exact number.'));
  const send = () => ctx.call('set_dpi', levels, active);
  const rows = h('div', {});
  const count = h('select', {}, [1, 2, 3, 4, 5, 6, 7, 8].map((n) => h('option', { value: n, selected: n === active }, `${n} level${n > 1 ? 's' : ''}`)));
  const draw = () => {
    rows.replaceChildren();
    levels.forEach((v, i) => {
      const range = h('input', { type: 'range', min: 200, max: 10000, step: 1, value: v, disabled: i >= active });
      const num = h('input', { type: 'number', min: 200, max: 10000, step: v < 5000 ? 100 : 200, value: v, disabled: i >= active });
      range.addEventListener('input', () => { levels[i] = snap(Number(range.value), snaps); num.value = levels[i]; fill(range); });
      range.addEventListener('change', () => { range.value = levels[i]; fill(range); send(); });
      num.addEventListener('change', () => {
        const n = Number(num.value);
        if (!validDpi(n)) { toast('Use steps of 100 up to 5000, and 200 above that', true); num.value = levels[i] = roundDpi(n); }
        else levels[i] = n;
        range.value = levels[i]; fill(range); send();
      });
      fill(range);
      rows.append(h('div', { class: 'row dpi-row' + (i >= active ? ' off' : '') }, h('span', { class: 'lvl' + (i < active ? ' active' : '') }, i + 1), range, num));
    });
  };
  count.addEventListener('change', () => { active = Number(count.value); draw(); send(); });
  draw();
  root.append(h('div', { class: 'card' }, h('div', { class: 'row', style: 'margin-bottom:12px' }, h('h2', { class: 'grow', style: 'margin:0' }, 'DPI levels'), count), rows));

  const poll = h('input', { type: 'range', min: 0, max: 3, step: 1, value: posFromPolling(p.polling_hz) });
  const label = h('span', { class: 'lvl', style: 'width:80px;text-align:right' }, `${p.polling_hz} Hz`);
  poll.addEventListener('input', () => { label.textContent = pollingFromPos(poll.value) + ' Hz'; fill(poll); });
  poll.addEventListener('change', () => ctx.call('set_polling', pollingFromPos(poll.value)));
  fill(poll);
  root.append(h('div', { class: 'card' }, h('h2', {}, 'Polling rate'),
    h('div', { class: 'row' }, poll, label), h('div', { class: 'stops', style: 'margin-right:92px' }, POLLING.map((x) => h('span', {}, x)))));
}

// -- Buttons ---------------------------------------------------------------------
export function bindingEditor(ctx, index, onSaved) {
  const p = ctx.active();
  const cur = p.buttons[index] || { kind: 'disabled', value: 0, mods: 0, mode: 0 };
  const b = { kind: cur.kind === 'combo' ? 'key' : cur.kind, value: cur.value, mods: cur.mods, mode: cur.mode };
  const box = h('div', {});
  const macros = ctx.macros || [];
  const KINDS = { mouse: 'Mouse button', key: 'Keyboard key', media: 'Media key', dpi: 'DPI', macro: 'Macro', disabled: 'Disabled' };
  const kind = h('select', {}, Object.entries(KINDS).map(([k, n]) => h('option', { value: k, selected: k === b.kind }, n)),
    !KINDS[b.kind] && h('option', { value: b.kind, selected: true }, 'Kept from the MeeTion app'));
  const detail = h('div', { style: 'margin-top:10px' });
  const save = async () => { const r = await ctx.call('set_binding', index, b); if (r.ok) { await ctx.refresh(false); onSaved?.(); } };
  const opts = (map, sel) => Object.entries(map).map(([v, n]) => h('option', { value: v, selected: Number(v) === sel }, n));
  const drawDetail = () => {
    detail.replaceChildren();
    if (b.kind === 'mouse') {
      const s = h('select', {}, opts(MOUSE_ACTIONS, b.value));
      if (!MOUSE_ACTIONS[b.value]) b.value = 240;
      s.addEventListener('change', () => { b.value = Number(s.value); save(); });
      detail.append(s);
    } else if (b.kind === 'key') {
      const cap = h('button', { class: 'btn' }, b.value ? describe({ kind: 'key', value: b.value, mods: b.mods }) : 'Click, then press a key');
      cap.addEventListener('keydown', (e) => {
        e.preventDefault();
        const u = hidUsage(e.code);
        if (u == null || (u >= 224 && u <= 231)) return;      // wait for a non-modifier key
        b.value = u;
        b.mods = (e.ctrlKey ? 1 : 0) | (e.shiftKey ? 2 : 0) | (e.altKey ? 4 : 0) | (e.metaKey ? 8 : 0);
        cap.textContent = describe({ kind: 'key', value: b.value, mods: b.mods });
        save();
      });
      detail.append(cap, h('p', { class: 'hint', style: 'margin:8px 0 0' }, 'Hold Ctrl, Shift, Alt or Win with the key for a shortcut.'));
    } else if (b.kind === 'media') {
      if (!MEDIA[b.value]) b.value = 205;
      const s = h('select', {}, opts(MEDIA, b.value));
      s.addEventListener('change', () => { b.value = Number(s.value); save(); });
      detail.append(s);
    } else if (b.kind === 'dpi') {
      if (!DPI_ACTIONS[b.value]) b.value = 1;
      const s = h('select', {}, opts(DPI_ACTIONS, b.value));
      s.addEventListener('change', () => { b.value = Number(s.value); save(); });
      detail.append(s);
    } else if (b.kind === 'macro') {
      if (!macros.length) { detail.append(h('p', { class: 'hint' }, 'Make a macro on the Macros page first.')); return; }
      if (!macros.some((m) => m.slot === b.value)) b.value = macros[0].slot;
      const s = h('select', {}, macros.map((m) => h('option', { value: m.slot, selected: m.slot === b.value }, m.name)));
      const mode = h('select', {}, opts(MACRO_MODES, b.mode));
      s.addEventListener('change', () => { b.value = Number(s.value); save(); });
      mode.addEventListener('change', () => { b.mode = Number(mode.value); save(); });
      detail.append(s, h('div', { style: 'margin-top:8px' }, mode));
    }
  };
  kind.addEventListener('change', () => {
    b.kind = kind.value; b.mods = 0; b.mode = 0;
    drawDetail();
    if (['dpi', 'media', 'mouse', 'disabled'].includes(b.kind) || (b.kind === 'macro' && macros.length)) save();
  });
  drawDetail();
  box.append(kind, detail);
  return box;
}

function buttons(root, ctx) {
  root.append(...header('Buttons', 'Click a button on the mouse to change what it does. Left click and scrolling stay fixed so the mouse always works.'));
  const view = h('div', { id: 'mouse3d' }, h('div', { class: 'hotspots' }));
  const panel = h('div', { class: 'card', style: 'margin:0' });
  const names = ctx.state.buttons;
  let sel = 2;
  const drawPanel = () => {
    const nm = names[sel];
    panel.replaceChildren(h('h2', {}, BUTTON_LABELS[nm] || nm),
      sel === 0 ? h('p', { class: 'hint' }, 'Left click can\'t be changed.') : bindingEditor(ctx, sel, () => { drawPanel(); mouse?.update?.(); }));
    mouse?.select?.(sel);
  };
  let mouse = null;
  const choose = (i) => { sel = Number(i); drawPanel(); };
  root.append(h('div', { class: 'mouse-wrap' }, view, panel));
  ctx.api.macros().then((r) => { ctx.macros = r.macros || []; drawPanel(); });
  import('./mouse3d.js')
    .then((m) => { mouse = m.mountMouse(view, { names, labels: BUTTON_LABELS, describe: (i) => describe(ctx.active().buttons[i], ctx.macros), onPick: choose, logoColor: ctx.active().lighting.colors[0] }); mouse.select(sel); })
    .catch(() => {
      const list = h('div', { class: 'list', style: 'padding:16px' });
      Object.entries(names).forEach(([i, nm]) => list.append(h('div', { class: 'item', onclick: () => choose(i) }, h('span', { class: 'grow' }, BUTTON_LABELS[nm]),
        h('span', { style: 'color:var(--muted)' }, Number(i) === 0 ? 'fixed' : describe(ctx.active().buttons[i], ctx.macros)))));
      view.replaceChildren(list);
    });
}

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
        h('span', { class: 'grow' }, m.name), h('span', { style: 'color:var(--muted);font-size:12px' }, `${m.steps.filter((s) => s[0] === 1 || s[0] === 3).length} presses`)))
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
        h('button', { class: 'btn small', onclick: () => { m.steps.splice(i, 1); drawSteps(); } }, '×'))));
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
        m.slot && h('button', { class: 'btn', onclick: async () => { if (confirm('Delete this macro?')) { await ctx.call('delete_macro', m.slot); editCard.replaceChildren(); cur = null; load(); } } }, 'Delete'),
        h('button', { class: 'btn primary', onclick: async () => {
          m.name = name.value || 'Macro'; m.repeat = Math.max(1, Number(repeat.value) || 1);
          const r = await ctx.call('save_macro', m);
          if (r.ok) { m.slot = r.slot; toast('Saved to the mouse'); edit(m); }
        } }, 'Save to mouse')));
    drawSteps();
  };
  load();
}

// -- Settings --------------------------------------------------------------------
function settings(root, ctx) {
  root.append(...header('Settings', ''));
  const s = ctx.state.settings || {};
  const auto = h('input', { type: 'checkbox', checked: !!s.autostart });
  auto.addEventListener('change', () => ctx.call('set_setting', 'autostart', auto.checked));
  const pause = h('input', { type: 'checkbox', checked: !!ctx.state.paused });
  pause.addEventListener('change', async () => { await ctx.call('pause_autoswitch', pause.checked); ctx.refresh(false); });
  root.append(h('div', { class: 'card' },
    h('label', { class: 'check' }, auto, 'Start with Windows (in the tray, no window)'),
    h('label', { class: 'check', style: 'margin-top:10px' }, pause, 'Pause automatic game profiles')));

  const snaps = [...ctx.state.snap_values];
  const chips = h('div', { class: 'chips' });
  const save = async () => { const r = await ctx.call('set_snap_values', snaps); if (r.ok) { await ctx.refresh(false); draw(); } };
  const draw = () => chips.replaceChildren(...ctx.state.snap_values.map((v) => h('span', { class: 'chip' }, v,
    h('span', { class: 'x', onclick: () => { snaps.splice(snaps.indexOf(v), 1); save(); } }, '×'))));
  const add = h('input', { type: 'number', min: 200, max: 10000, step: 100, placeholder: 'e.g. 1800' });
  add.addEventListener('keydown', (e) => {
    if (e.key !== 'Enter') return;
    const v = Number(add.value);
    if (!validDpi(v)) { toast('Use steps of 100 up to 5000, and 200 above that', true); return; }
    snaps.push(v); add.value = ''; save();
  });
  draw();
  root.append(h('div', { class: 'card' }, h('h2', {}, 'DPI snap values'),
    h('p', { class: 'hint' }, 'DPI sliders stick to these values when you drag near them.'), chips,
    h('div', { class: 'row', style: 'margin-top:12px' }, add, h('span', { style: 'color:var(--muted)' }, 'press Enter to add'))));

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

export const PAGES = { profiles, lighting, dpi, buttons, macros, settings };
