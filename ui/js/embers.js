// Animated embers behind the app: they rise from the glow under the mouse, sway, flicker and fade.
// Cheap: one canvas, ~60 dots, 30 fps, paused while the window is hidden; still for reduced motion.
const COLORS = ['255,122,42', '232,70,44', '255,176,74', '255,90,30'];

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
    p.c = COLORS[Math.floor(Math.random() * COLORS.length)];
    p.top = H * (0.15 + Math.random() * 0.45);                    // fades out by this height
    return p;
  };
  size();
  const ps = Array.from({ length: count }, () => spawn({}, true));
  const draw = (t) => {
    g.clearRect(0, 0, W, H);
    for (const p of ps) {
      const life = Math.max(0, Math.min(1, (p.y - p.top) / (H - p.top)));
      const flick = 0.75 + 0.25 * Math.sin(t * p.fr * 3 + p.ph);
      const a = 0.65 * life * flick;
      const x = p.x + Math.sin(t * p.fr + p.ph) * p.sway;
      g.fillStyle = `rgba(${p.c},${a.toFixed(3)})`;
      g.shadowColor = `rgba(${p.c},${(a * 0.8).toFixed(3)})`;
      g.shadowBlur = p.r * 4;
      g.beginPath(); g.arc(x, p.y, p.r, 0, 6.283); g.fill();
    }
  };
  addEventListener('resize', size);
  if (matchMedia('(prefers-reduced-motion: reduce)').matches) { draw(0); return; }
  let last = performance.now();
  const tick = (now) => {
    requestAnimationFrame(tick);
    if (document.hidden || now - last < 33) return;
    const dt = Math.min(0.1, (now - last) / 1000); last = now;
    for (const p of ps) { p.y -= p.vy * dt; if (p.y < p.top) spawn(p, false); }
    draw(now / 1000);
  };
  requestAnimationFrame(tick);
}
