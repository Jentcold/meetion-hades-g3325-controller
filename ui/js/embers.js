// Animated embers behind the app: they rise from the glow under the mouse, sway, flicker and fade.
// The glow and the embers take the colour of the saved mouse lighting (setGlow).
// Cheap: one canvas, ~60 dots, 30 fps, paused while the window is hidden; still for reduced motion.
const glow = { animate: true, mode: 'colors', list: [[232, 70, 44]], cur: [232, 70, 44], idx: 0, held: 0, hold: 4, hue: 24 };
const OFF = [70, 70, 78];
// Seconds per colour. The mouse can't report its lights, so the owner measures one speed of an effect
// by tapping (Lighting page); the effect's speed byte scales it to the other speeds. Unmeasured
// effects use a rough guess of 0.12 s per unit of the speed byte.
export function holdSeconds(effect, speed, measured) {
  const v = effect?.speed_values || [];
  const at = (s) => v[Math.max(0, Math.min(s, v.length - 1))] || 1;
  if (measured && !v.length) return measured.seconds;
  if (measured) return measured.seconds * at(speed) / at(measured.speed);
  return v.length ? at(speed) * 0.12 : 2;
}

// lighting: the active profile's saved lighting; effects: the effect table from the app state
// Settings switch: off = theme colour, embers stand still.
export function setAnimate(on) { glow.animate = on !== false; }

export function setGlow(lighting, effects, slots = [0, 1, 2, 3, 4, 5, 6, 7], timing = {}) {
  const e = effects?.[lighting?.effect];
  const sig = JSON.stringify(lighting);
  const restart = glow.sig !== undefined && glow.sig !== sig;     // saved new lighting: the mouse starts over
  glow.sig = sig;
  const hold = Math.max(0.08, holdSeconds(e, lighting?.speed ?? 2, timing?.[String(lighting?.effect)]));
  glow.hold = hold; glow.hue = 360 / (hold * 8);
  if (!glow.animate) { glow.mode = 'still'; return; }
  if (!e || /^off$/i.test(e.name)) { glow.mode = 'off'; return; }
  if (/^static$/i.test(e.name)) { glow.mode = 'colors'; glow.list = [lighting.colors[0]]; glow.idx = 0; return; }   // Static doesn't change
  if (!e.uses_colors) { glow.mode = 'rainbow'; if (restart) glow.t0 = performance.now() / 1000; return; }   // effects with the mouse's built-in colours
  const cols = lighting.same_color ? [lighting.colors[0]] : slots.map((i) => lighting.colors[i]);
  // keep the mouse's order (repeats included) so the background steps through the same sequence
  glow.mode = 'colors'; glow.list = cols.length ? cols : [[232, 70, 44]]; glow.idx %= glow.list.length;
  if (glow.list.every((c) => c.join() === glow.list[0].join())) glow.list = [glow.list[0]];
  if (restart) { glow.idx = 0; glow.held = 0; glow.cur = [...glow.list[0]]; }
}

function hsl(h) {                                   // hue 0..360 -> rgb at full saturation
  const f = (n) => { const k = (n + h / 30) % 12; return 255 * (0.5 - 0.5 * Math.max(-1, Math.min(k - 3, 9 - k, 1))); };
  return [f(0), f(8), f(4)];
}

function stepGlow(dt, t) {
  let target;
  if (glow.mode === 'off') target = OFF;
  else if (glow.mode === 'still') target = [232, 70, 44];
  else if (glow.mode === 'rainbow') target = hsl(((t - (glow.t0 || 0)) * glow.hue) % 360);
  else {
    glow.held += dt;
    if (glow.held > glow.hold && glow.list.length > 1) { glow.held = 0; glow.idx = (glow.idx + 1) % glow.list.length; }
    target = glow.list[glow.idx];
  }
  const k = Math.min(1, dt * 3 / glow.hold);
  glow.cur = glow.cur.map((v, i) => v + (target[i] - v) * k);
  const c = glow.cur.map((v) => Math.round(v)).join(',');
  document.documentElement.style.setProperty('--glow', c);
  return glow.cur;
}

const tint = (c, f) => c.map((v) => Math.round(Math.min(255, v * f + (f > 1 ? 30 : 0)))).join(',');

export function startEmbers(count = 60) {
  const cv = document.createElement('canvas');
  cv.className = 'embers';
  cv.setAttribute('aria-hidden', 'true');
  document.body.prepend(cv);
  const g = cv.getContext('2d');
  let W = 0, H = 0, dpr = 1;
  const size = () => {
    dpr = Math.min(window.devicePixelRatio || 1, 2);
    W = innerWidth; H = innerHeight;
    cv.width = W * dpr; cv.height = H * dpr;
    g.setTransform(dpr, 0, 0, dpr, 0, 0);
  };
  const gauss = () => (Math.random() + Math.random() + Math.random() - 1.5) / 1.5;
  const spawn = (p, anywhere) => {
    p.x = W / 2 + gauss() * W * 0.32;
    p.y = anywhere ? Math.random() * H : H + 10;
    p.r = [1, 1, 1.3, 1.7, 2.2][Math.floor(Math.random() * 5)];
    p.vy = 12 + Math.random() * 26 + (2.4 - p.r) * 6;           // px per second; small ones rise faster
    p.sway = 6 + Math.random() * 14; p.ph = Math.random() * 6.28; p.fr = 0.6 + Math.random() * 1.4;
    p.c = [0.8, 1, 1.15, 1.3][Math.floor(Math.random() * 4)];     // shade of the glow colour
    p.top = H * (0.15 + Math.random() * 0.45);                    // fades out by this height
    return p;
  };
  size();
  const ps = Array.from({ length: count }, () => spawn({}, true));
  const draw = (t) => {
    g.clearRect(0, 0, W, H);
    const shades = { 0.8: tint(glow.cur, 0.8), 1: tint(glow.cur, 1), 1.15: tint(glow.cur, 1.15), 1.3: tint(glow.cur, 1.3) };
    for (const p of ps) {
      const col = shades[p.c];
      const life = Math.max(0, Math.min(1, (p.y - p.top) / (H - p.top)));
      const flick = 0.75 + 0.25 * Math.sin(t * p.fr * 3 + p.ph);
      const a = 0.65 * life * flick;
      const x = p.x + Math.sin(t * p.fr + p.ph) * p.sway;
      g.fillStyle = `rgba(${col},${a.toFixed(3)})`;
      g.shadowColor = `rgba(${col},${(a * 0.8).toFixed(3)})`;
      g.shadowBlur = p.r * 4;
      g.beginPath(); g.arc(x, p.y, p.r, 0, 6.283); g.fill();
    }
  };
  addEventListener('resize', size);
  if (matchMedia('(prefers-reduced-motion: reduce)').matches) {
    setInterval(() => { stepGlow(1, 0); draw(0); }, 1000);    // no movement; colour still follows the lighting
    return;
  }
  let last = performance.now();
  const tick = (now) => {
    requestAnimationFrame(tick);
    if (document.hidden || now - last < 33) return;
    const dt = Math.min(0.1, (now - last) / 1000); last = now;
    if (glow.animate) for (const p of ps) { p.y -= p.vy * dt; if (p.y < p.top) spawn(p, false); }
    stepGlow(dt, now / 1000);
    draw(now / 1000);
  };
  requestAnimationFrame(tick);
}
