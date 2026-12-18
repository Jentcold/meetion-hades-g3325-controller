// Pure helpers shared by the main window and the tray flyout (tested with node --test).
export const DPI_MIN = 200, DPI_MAX = 10000;
export const POLLING = [125, 250, 500, 1000];

export function validDpi(v) {
  return Number.isInteger(v) && ((v >= 200 && v <= 5000 && v % 100 === 0) || (v > 5000 && v <= 10000 && v % 200 === 0));
}

export function roundDpi(v) {
  v = Math.min(DPI_MAX, Math.max(DPI_MIN, v));
  return v <= 5000 ? Math.round(v / 100) * 100 : Math.min(DPI_MAX, Math.round(v / 200) * 200);
}

// Within 3% of the range of a snap value -> that value; otherwise the nearest valid step.
export function snap(value, snaps, min = DPI_MIN, max = DPI_MAX) {
  const win = (max - min) * 0.03;
  let best = null;
  for (const s of snaps) if (Math.abs(s - value) <= win && (best === null || Math.abs(s - value) < Math.abs(best - value))) best = s;
  return best ?? roundDpi(value);
}

export const pollingFromPos = (pos) => POLLING[Math.max(0, Math.min(3, Math.round(pos)))];
export const posFromPolling = (hz) => Math.max(0, POLLING.indexOf(hz));

const NAMED = { Enter: 40, Escape: 41, Backspace: 42, Tab: 43, Space: 44, Minus: 45, Equal: 46, BracketLeft: 47,
  BracketRight: 48, Backslash: 49, Semicolon: 51, Quote: 52, Backquote: 53, Comma: 54, Period: 55, Slash: 56,
  CapsLock: 57, PrintScreen: 70, ScrollLock: 71, Pause: 72, Insert: 73, Home: 74, PageUp: 75, Delete: 76, End: 77,
  PageDown: 78, ArrowRight: 79, ArrowLeft: 80, ArrowDown: 81, ArrowUp: 82, ControlLeft: 224, ShiftLeft: 225,
  AltLeft: 226, MetaLeft: 227, ControlRight: 228, ShiftRight: 229, AltRight: 230, MetaRight: 231 };

// KeyboardEvent.code -> HID usage id (null if unsupported).
export function hidUsage(code) {
  let m;
  if ((m = /^Key([A-Z])$/.exec(code))) return m[1].charCodeAt(0) - 61;
  if ((m = /^Digit([0-9])$/.exec(code))) return m[1] === '0' ? 39 : 29 + Number(m[1]);
  if ((m = /^F([1-9]|1[0-2])$/.exec(code))) return 57 + Number(m[1]);
  return NAMED[code] ?? null;
}

export function keyName(usage) {
  if (usage >= 4 && usage <= 29) return String.fromCharCode(usage + 61);
  if (usage >= 30 && usage <= 38) return String(usage - 29);
  if (usage === 39) return '0';
  if (usage >= 58 && usage <= 69) return 'F' + (usage - 57);
  const n = Object.entries(NAMED).find(([, v]) => v === usage);
  return n ? n[0].replace(/Left$/, '').replace(/Right$/, ' (right)') : `key ${usage}`;
}
