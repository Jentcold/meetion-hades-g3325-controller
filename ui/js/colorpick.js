// The app's own colour picker (the Windows one gets cut off at the window edge):
// a colour square, a hue bar, a hex box, quick colours and the colours you used recently.
const RECENT_KEY = 'hades.recentColours';
const QUICK = ['#ff0000', '#ff5a00', '#ffb000', '#ffff00', '#00ff40', '#00ffd0', '#0080ff', '#a000ff', '#ff00a0', '#ffffff'];

export const toHex = (c) => '#' + c.map((x) => Math.round(x).toString(16).padStart(2, '0')).join('');
export const fromHex = (s) => [1, 3, 5].map((i) => parseInt(s.slice(i, i + 2), 16));

export function hsvToRgb(h, s, v) {
  const f = (n) => { const k = (n + h / 60) % 6; return v * 255 * (1 - s * Math.max(0, Math.min(k, 4 - k, 1))); };
  return [f(5), f(3), f(1)].map(Math.round);
}

export function rgbToHsv([r, g, b]) {
  r /= 255; g /= 255; b /= 255;
  const mx = Math.max(r, g, b), d = mx - Math.min(r, g, b);
  let h = 0;
  if (d) h = mx === r ? ((g - b) / d) % 6 : mx === g ? (b - r) / d + 2 : (r - g) / d + 4;
  return [(h * 60 + 360) % 360, mx ? d / mx : 0, mx];
}

export function recentColours() {
  try { return JSON.parse(localStorage.getItem(RECENT_KEY)) || []; } catch { return []; }
}

export function rememberColour(hex, store = localStorage) {
  const list = [hex, ...recentColours().filter((x) => x !== hex)].slice(0, 10);
  try { store.setItem(RECENT_KEY, JSON.stringify(list)); } catch { /* storage off: nothing to remember */ }
  return list;
}

const el = (tag, cls, attrs = {}) => Object.assign(document.createElement(tag), cls ? { className: cls } : {}, attrs);

// Opens next to `anchor`. onInput(rgb) while choosing; onDone(rgb) when closed with a new colour.
export function openColourPicker(anchor, rgb, { onInput, onDone }) {
  document.querySelector('.cpick')?.remove();
  let [h, s, v] = rgbToHsv(rgb);
  const start = toHex(rgb);
  const pop = el('div', 'cpick', { role: 'dialog', ariaLabel: 'Pick a colour' });
  const sq = el('div', 'cpick-sq'); const dot = el('div', 'cpick-dot'); sq.append(dot);
  const hue = el('input', 'cpick-hue', { type: 'range', min: 0, max: 359, ariaLabel: 'Hue' });
  const hexIn = el('input', 'cpick-hex', { type: 'text', maxLength: 7, ariaLabel: 'Hex colour', spellcheck: false });
  const prev = el('div', 'cpick-prev');
  const chips = (title, list) => {
    const row = el('div', 'cpick-row');
    list.forEach((x) => { const b = el('button', 'cpick-chip', { title: x, ariaLabel: `Use ${x}` }); b.style.background = x; b.onclick = () => set(fromHex(x)); row.append(b); });
    return [el('div', 'cpick-label', { textContent: title }), row];
  };
  const recent = recentColours();
  const draw = (fromHexBox = false) => {
    const cur = hsvToRgb(h, s, v);
    sq.style.background = `linear-gradient(to top, #000, transparent), linear-gradient(to right, #fff, hsl(${h} 100% 50%))`;
    dot.style.left = `${s * 100}%`; dot.style.top = `${(1 - v) * 100}%`; dot.style.background = toHex(cur);
    hue.value = h; prev.style.background = toHex(cur);
    if (!fromHexBox) hexIn.value = toHex(cur);
    onInput?.(cur);
  };
  const set = (c) => { [h, s, v] = rgbToHsv(c); if (!s) h = Number(hue.value); draw(); };
  const fromPoint = (e) => {
    const r = sq.getBoundingClientRect();
    s = Math.max(0, Math.min(1, (e.clientX - r.left) / r.width));
    v = 1 - Math.max(0, Math.min(1, (e.clientY - r.top) / r.height));
    draw();
  };
  sq.addEventListener('pointerdown', (e) => { sq.setPointerCapture(e.pointerId); fromPoint(e); });
  sq.addEventListener('pointermove', (e) => { if (e.buttons) fromPoint(e); });
  hue.addEventListener('input', () => { h = Number(hue.value); draw(); });
  hexIn.addEventListener('input', () => { if (/^#?[0-9a-f]{6}$/i.test(hexIn.value)) { [h, s, v] = rgbToHsv(fromHex('#' + hexIn.value.replace('#', ''))); draw(true); } });
  const close = (keep = true) => {
    pop.remove(); document.removeEventListener('pointerdown', outside, true); document.removeEventListener('keydown', key, true);
    const cur = hsvToRgb(h, s, v);
    if (!keep) { onInput?.(fromHex(start)); return; }
    if (toHex(cur) !== start) { rememberColour(toHex(cur)); onDone?.(cur); }
  };
  const outside = (e) => { if (!pop.contains(e.target) && e.target !== anchor) close(true); };
  const key = (e) => { if (e.key === 'Escape') { e.stopPropagation(); close(false); } else if (e.key === 'Enter') close(true); };
  const bar = el('div', 'cpick-bar'); bar.append(prev, hue);
  pop.append(sq, bar, hexIn, ...chips('Quick colours', QUICK), ...(recent.length ? chips('Recently used', recent) : []));
  pop.append(el('button', 'btn primary cpick-done', { textContent: 'Done', onclick: () => close(true) }));
  document.body.append(pop);
  // place it beside the swatch, always fully inside the window
  const a = anchor.getBoundingClientRect(), W = pop.offsetWidth, H = pop.offsetHeight, m = 8;
  let x = a.left, y = a.bottom + 6;
  if (y + H > innerHeight - m) y = a.top - H - 6;
  x = Math.max(m, Math.min(x, innerWidth - W - m)); y = Math.max(m, Math.min(y, innerHeight - H - m));
  pop.style.left = x + 'px'; pop.style.top = y + 'px';
  draw();
  setTimeout(() => { document.addEventListener('pointerdown', outside, true); document.addEventListener('keydown', key, true); });
  hexIn.focus();
}
