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
export function setAnimate(on) { const was = glow.animate; glow.animate = on !== false; if (was !== glow.animate) wake(); }

export function setGlow(lighting, effects, slots = [0, 1, 2, 3, 4, 5, 6, 7], timing = {}) {
  const e = effects?.[lighting?.effect];
  const sig = JSON.stringify(lighting);
  const restart = glow.sig !== undefined && glow.sig !== sig;     // saved new lighting: the mouse starts over
  glow.sig = sig;
  if (restart || !glow.woke) { glow.woke = true; queueMicrotask(() => wake()); }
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

function targetColour(t) {
  if (glow.mode === 'off') return OFF;
  if (glow.mode === 'still') return [232, 70, 44];
  if (glow.mode === 'rainbow') return hsl(((t - (glow.t0 || 0)) * glow.hue) % 360);
  return glow.list[glow.idx];
}

function stepGlow(dt, t) {
  if (glow.mode === 'colors') {
    glow.held += dt;
    if (glow.held > glow.hold && glow.list.length > 1) { glow.held = 0; glow.idx = (glow.idx + 1) % glow.list.length; }
  }
  const target = targetColour(t);
  const k = Math.min(1, dt * 3 / glow.hold);
  glow.cur = glow.cur.map((v, i) => v + (target[i] - v) * k);
  return glow.cur;
}

// The rest of the page (the mouse photo's glow, the tap pad) reads the colour from a CSS variable.
// Changing it makes the browser repaint the whole page, so it changes at most twice a second.
let published = null, publishedAt = 0;
function publish(now, force) {
  const c = glow.cur.map((v) => Math.round(v));
  if (!force && (now - publishedAt < 500 || (published && c.every((v, i) => Math.abs(v - published[i]) < 6)))) return;
  published = c; publishedAt = now;
  document.documentElement.style.setProperty('--glow', c.join(','));
}

const tint = (c, f) => c.map((v) => Math.round(Math.min(255, v * f + (f > 1 ? 30 : 0))));
const SHADES = [0.8, 1, 1.15, 1.3];
const near = (a, b, d) => a && b && a.every((v, i) => Math.abs(v - b[i]) < d);

// Everything moving is drawn on one canvas behind the page, so the cards and text never repaint:
// the glow is a small pre-drawn picture stretched to fill the window, the embers are pre-drawn dots.
export function startEmbers(count = 60) {
  const cv = document.createElement('canvas');
  cv.className = 'embers';
  cv.setAttribute('aria-hidden', 'true');
  document.body.prepend(cv);
  const g = cv.getContext('2d');
  let W = 0, H = 0;
  const SCALE = 0.5;                                              // drawn at half size and stretched: soft, and a quarter of the pixels
  const size = () => {
    W = innerWidth; H = innerHeight;
    cv.width = Math.ceil(W * SCALE); cv.height = Math.ceil(H * SCALE);
    g.setTransform(SCALE, 0, 0, SCALE, 0, 0); spriteCol = null;
  };
  const gauss = () => (Math.random() + Math.random() + Math.random() - 1.5) / 1.5;
  const spawn = (p, anywhere) => {
    p.x = W / 2 + gauss() * W * 0.32;
    p.y = anywhere ? Math.random() * H : H + 10;
    p.r = [1, 1, 1.3, 1.7, 2.2][Math.floor(Math.random() * 5)];
    p.vy = 12 + Math.random() * 26 + (2.4 - p.r) * 6;           // px per second; small ones rise faster
    p.sway = 6 + Math.random() * 14; p.ph = Math.random() * 6.28; p.fr = 0.6 + Math.random() * 1.4;
    p.s = Math.floor(Math.random() * SHADES.length);              // shade of the glow colour
    p.top = H * (0.15 + Math.random() * 0.45);                    // fades out by this height
    return p;
  };
  // pre-drawn pictures, redrawn only when the colour has moved
  const glowPic = document.createElement('canvas'); glowPic.width = 96; glowPic.height = 64;
  const dots = SHADES.map(() => { const c = document.createElement('canvas'); c.width = c.height = 24; return c; });
  let spriteCol = null;
  const redrawPictures = () => {
    const c = glow.cur.map(Math.round);
    if (near(spriteCol, c, 3)) return;
    spriteCol = c;
    const gg = glowPic.getContext('2d');                          // ellipse 58% x 62% centred at 50% 64%
    gg.clearRect(0, 0, 96, 64);
    gg.save(); gg.translate(48, 64 * 0.64); gg.scale(0.58 * 96, 0.62 * 64);
    const rg = gg.createRadialGradient(0, 0, 0, 0, 0, 1);
    rg.addColorStop(0, `rgba(${c},.30)`); rg.addColorStop(0.45, `rgba(${c},.11)`); rg.addColorStop(0.78, `rgba(${c},0)`);
    gg.fillStyle = rg; gg.fillRect(-2, -2, 4, 4); gg.restore();
    SHADES.forEach((f, i) => {
      const col = tint(c, f), d = dots[i].getContext('2d');
      d.clearRect(0, 0, 24, 24);
      const r = d.createRadialGradient(12, 12, 0, 12, 12, 12);
      r.addColorStop(0, `rgba(${col},1)`); r.addColorStop(0.18, `rgba(${col},.95)`);
      r.addColorStop(0.3, `rgba(${col},.35)`); r.addColorStop(1, `rgba(${col},0)`);
      d.fillStyle = r; d.fillRect(0, 0, 24, 24);
    });
  };
  size();
  const ps = Array.from({ length: count }, () => spawn({}, true));
  const draw = (t) => {
    redrawPictures();
    g.globalAlpha = 1;
    g.clearRect(0, 0, W, H);
    g.drawImage(glowPic, 0, 0, W, H);
    if (glow.mode === 'off') return;
    for (const p of ps) {
      const life = Math.max(0, Math.min(1, (p.y - p.top) / (H - p.top)));
      const a = 0.65 * life * (0.75 + 0.25 * Math.sin(t * p.fr * 3 + p.ph));
      if (a < 0.01) continue;
      const x = p.x + Math.sin(t * p.fr + p.ph) * p.sway, d = p.r * 6;
      g.globalAlpha = a;
      g.drawImage(dots[p.s], x - d, p.y - d, d * 2, d * 2);
    }
  };
  const still = matchMedia('(prefers-reduced-motion: reduce)').matches;
  // The loop only runs while something moves: animation on, window visible.
  const moving = () => glow.animate && !still && !document.hidden;
  let last = performance.now(), running = false, timer = 0;
  const tick = (now) => {
    if (!moving()) { running = false; return; }
    requestAnimationFrame(tick);
    if (now - last < 50) return;                                  // 20 frames a second is plenty for drifting dots
    const dt = Math.min(0.1, (now - last) / 1000); last = now;
    for (const p of ps) { p.y -= p.vy * dt; if (p.y < p.top) spawn(p, false); }
    stepGlow(dt, now / 1000);
    draw(now / 1000);
    publish(now);
  };
  // Not moving: draw one still frame now and again only when the colour changes.
  const kick = () => {
    if (moving()) {
      if (!running) { running = true; last = performance.now(); requestAnimationFrame(tick); }
      return;
    }
    clearTimeout(timer);
    timer = setTimeout(() => { glow.cur = [...targetColour(0)]; draw(0); publish(performance.now(), true); }, 30);
  };
  wake = kick;
  addEventListener('resize', () => { size(); kick(); });
  document.addEventListener('visibilitychange', kick);
  kick();
}
let wake = () => {};
