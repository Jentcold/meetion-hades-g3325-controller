// Clickable 3D model of the MeeTion Hades, built in code from the owner's photos.
// Units ~cm. Front of the mouse is -z, left side is -x, up is +y.
import * as THREE from '../vendor/three.module.min.js';

const L = 12.6;                       // length
const ACCENT = new THREE.Color('#e8462c');

// Half-width and height of the shell at t (0 = front tip, 1 = tail).
function halfWidth(t) {
  let w = 2.55 + 1.0 * Math.sin(Math.min(1, t / 0.72) * Math.PI / 2);   // narrow front, wide palm
  if (t < 0.06) w *= Math.sqrt(Math.max(0, 1 - ((0.06 - t) / 0.06) ** 2));
  if (t > 0.74) w *= Math.sqrt(Math.max(0, 1 - ((t - 0.74) / 0.26) ** 2));
  return w;
}
function height(t) {
  let h = 1.45 + 2.45 * Math.exp(-(((t - 0.62) / 0.36) ** 2));
  if (t < 0.06) h *= 0.75 + 0.25 * Math.sqrt(Math.max(0, 1 - ((0.06 - t) / 0.06) ** 2));
  if (t > 0.74) h *= Math.sqrt(Math.max(0, 1 - ((t - 0.74) / 0.26) ** 2)) * 0.85 + 0.15;
  return h;
}
// Point on the shell: a = 0 at the right bottom edge, PI/2 on top, PI at the left bottom edge.
function surf(t, a, lift = 0) {
  const w = halfWidth(t), h = height(t);
  const c = Math.cos(a), s = Math.sin(a);
  const y = h * Math.pow(Math.max(s, 0), 0.75);
  // flare the lower left side outward a little for the thumb rest
  const flare = a > 2.4 ? 0.35 * Math.sin((a - 2.4) / (Math.PI - 2.4) * Math.PI) * Math.sin(Math.PI * Math.min(1, Math.max(0, (t - 0.25) / 0.6))) : 0;
  const nx = c, ny = Math.max(s, 0.15);
  const n = Math.hypot(nx, ny);
  return new THREE.Vector3(w * c - flare + (lift * nx) / n, y + (lift * ny) / n, -L / 2 + t * L);
}

function patch(t0, t1, a0, a1, lift, segT = 28, segA = 20) {
  const pos = [], idx = [];
  for (let i = 0; i <= segT; i++) for (let j = 0; j <= segA; j++) {
    const p = surf(t0 + ((t1 - t0) * i) / segT, a0 + ((a1 - a0) * j) / segA, lift);
    pos.push(p.x, p.y, p.z);
  }
  for (let i = 0; i < segT; i++) for (let j = 0; j < segA; j++) {
    const k = i * (segA + 1) + j;
    idx.push(k, k + 1, k + segA + 1, k + 1, k + segA + 2, k + segA + 1);
  }
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setIndex(idx);
  g.computeVertexNormals();
  return g;
}

// A raised rounded button following the side of the shell.
function sideButton(t0, t1, a0, a1) {
  const g = patch(t0, t1, a0, a1, 0.12, 16, 6);
  return g;
}

function build(logoColor) {
  const group = new THREE.Group();
  const bodyMat = new THREE.MeshStandardMaterial({ color: 0x18191c, roughness: 0.55, metalness: 0.15, side: THREE.DoubleSide });
  const btnMat = () => new THREE.MeshStandardMaterial({ color: 0x26292e, roughness: 0.4, metalness: 0.2, side: THREE.DoubleSide, emissive: 0x000000 });
  const edgeMat = new THREE.LineBasicMaterial({ color: 0x4a4f57 });
  const add = (name, geo, mat) => {
    const m = new THREE.Mesh(geo, mat); m.name = name; group.add(m);
    if (name !== 'body' && name !== 'logo') m.add(new THREE.LineSegments(new THREE.EdgesGeometry(geo, 40), edgeMat));
    return m;
  };

  // Body: palm shell behind the main buttons, the sides under them, and a base plate.
  add('body', patch(0, 1, 0, Math.PI, 0, 80, 48), bodyMat);
  const outline = new THREE.Shape();
  for (let i = 0; i <= 80; i++) { const t = i / 80, p = surf(t, 0); i ? outline.lineTo(p.x, p.z) : outline.moveTo(p.x, p.z); }
  for (let i = 80; i >= 0; i--) { const t = i / 80, p = surf(t, Math.PI); outline.lineTo(p.x, p.z); }
  const base = new THREE.Mesh(new THREE.ShapeGeometry(outline), new THREE.MeshStandardMaterial({ color: 0x0c0c0d, side: THREE.DoubleSide }));
  base.rotation.x = Math.PI / 2; base.position.y = 0.01; base.name = 'base'; group.add(base);

  // Main buttons: split down the middle, with a channel for the wheel.
  add('right', patch(0.02, 0.42, 0.70, Math.PI / 2 - 0.10, 0.07), btnMat());
  add('left', patch(0.02, 0.42, Math.PI / 2 + 0.10, Math.PI - 0.70, 0.07), btnMat());

  // Wheel.
  const wt = 0.17, wp = surf(wt, Math.PI / 2);
  const wheel = add('wheel_click', new THREE.CylinderGeometry(0.62, 0.62, 0.42, 32), btnMat());
  wheel.rotation.z = Math.PI / 2; wheel.position.set(0, wp.y + 0.05, wp.z);
  const ribs = new THREE.Mesh(new THREE.TorusGeometry(0.63, 0.04, 6, 40), new THREE.MeshStandardMaterial({ color: 0x2b2e33 }));
  ribs.rotation.y = Math.PI / 2; wheel.add(ribs);

  // DPI buttons behind the wheel (front one = DPI +).
  [['dpi_up', 0.285], ['dpi_down', 0.355]].forEach(([name, t]) => {
    const p = surf(t, Math.PI / 2);
    const b = add(name, new THREE.BoxGeometry(0.62, 0.22, 0.62), btnMat());
    b.position.set(0, p.y + 0.06, p.z);
    b.rotation.x = -0.12;
  });

  // Left side: two long buttons along the upper edge, the third below them and a little forward.
  add('side_forward', sideButton(0.22, 0.36, 2.40, 2.60), btnMat());
  add('side_back', sideButton(0.375, 0.52, 2.40, 2.60), btnMat());
  add('side_third', sideButton(0.25, 0.35, 2.72, 2.88), btnMat());

  // Logo on the palm: a small glowing hexagon.
  const lp = surf(0.7, Math.PI / 2, 0.02);
  const logo = add('logo', new THREE.CircleGeometry(0.55, 6), new THREE.MeshStandardMaterial({
    color: 0x000000, emissive: new THREE.Color(logoColor), emissiveIntensity: 1.4 }));
  logo.position.set(0, lp.y + 0.01, lp.z);
  logo.rotation.x = -Math.PI / 2 - 0.08;
  logo.rotation.z = Math.PI / 6;

  const c = new THREE.Box3().setFromObject(group).getCenter(new THREE.Vector3());
  group.position.sub(c);
  return group;
}

const MODEL_URL = '../models/hades.glb';   // the owner's mesh, if present; otherwise the built-in model

// Tag every mesh with the button it belongs to (its own name or a parent's), and give buttons their own material.
function tagButtons(root, index) {
  const pickable = [];
  root.traverse((o) => {
    if (!o.isMesh) return;
    let a = o;
    while (a && !(a.name in index)) a = a.parent;
    if (!a) return;
    o.userData.button = a.name;
    o.material = (Array.isArray(o.material) ? o.material[0] : o.material).clone();
    if (!o.material.emissive) o.material = new THREE.MeshStandardMaterial({ color: o.material.color || 0x26292e });
    pickable.push(o);
  });
  return pickable;
}

async function loadMesh() {
  const head = await fetch(MODEL_URL, { method: 'HEAD' }).catch(() => null);
  if (!head || !head.ok) return null;
  const { GLTFLoader } = await import('../vendor/loaders/GLTFLoader.js');
  const gltf = await new GLTFLoader().loadAsync(MODEL_URL);
  const g = gltf.scene;
  // centre it on the floor, longest side ~12.6 units like the built-in model
  const box = new THREE.Box3().setFromObject(g), size = box.getSize(new THREE.Vector3());
  const s = 12.6 / Math.max(size.x, size.y, size.z);
  g.scale.setScalar(s);
  const c = new THREE.Box3().setFromObject(g).getCenter(new THREE.Vector3());
  g.position.sub(c);
  return g;
}

export function mountMouse(view, { names, labels, describe, onPick, logoColor = [232, 70, 44] }) {
  const canvas = document.createElement('canvas');
  canvas.style.cssText = 'width:100%;height:100%;display:block;cursor:grab';
  view.replaceChildren(canvas);
  const tip = document.createElement('div');
  tip.className = 'hotspot';
  tip.style.cssText = 'display:none;pointer-events:none';
  view.append(tip);

  const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, alpha: true });
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  renderer.toneMappingExposure = 1.25;
  renderer.setPixelRatio(Math.min(2, window.devicePixelRatio));
  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera(30, 1, 0.1, 200);
  const VIEW_DIR = new THREE.Vector3(-20, 9.5, -16).normalize();   // diagonal front-left, slightly above
  scene.add(new THREE.HemisphereLight(0xdde3ea, 0x101010, 1.1));
  const key = new THREE.DirectionalLight(0xffffff, 2.0); key.position.set(-6, 10, -4); scene.add(key);
  const rim = new THREE.DirectionalLight(0xe8462c, 0.45); rim.position.set(6, 3, 8); scene.add(rim);

  const rgb = (c) => `rgb(${c[0]},${c[1]},${c[2]})`;
  const index = Object.fromEntries(Object.entries(names).map(([i, n]) => [n, Number(i)]));
  const holder = new THREE.Group();
  scene.add(holder);
  let mouse = null, pickable = [], radius = 7;
  const use = (model) => {
    holder.clear();
    mouse = model;
    holder.add(mouse);
    pickable = tagButtons(mouse, index);
    radius = new THREE.Box3().setFromObject(mouse).getBoundingSphere(new THREE.Sphere()).radius;
    lastW = 0;                                       // re-fit the camera
    paint();
  };

  let hovered = null, selected = null;
  const paint = () => pickable.forEach((m) => {
    const b = m.userData.button;
    const on = b === selected, hov = b === hovered && index[b] !== 0;
    m.material.emissive.copy(on || hov ? ACCENT : new THREE.Color(0));
    m.material.emissiveIntensity = on ? 0.55 : hov ? 0.25 : 0;
  });

  // Drag to rotate (limited to +/-35 degrees), click to pick.
  let yaw = 0, pitch = 0, drag = null;
  const ray = new THREE.Raycaster(), ndc = new THREE.Vector2();
  const hit = (e) => {
    const r = canvas.getBoundingClientRect();
    ndc.set(((e.clientX - r.left) / r.width) * 2 - 1, -((e.clientY - r.top) / r.height) * 2 + 1);
    ray.setFromCamera(ndc, camera);
    const h = ray.intersectObject(holder, true).find((x) => x.object.visible);
    return h?.object.userData.button || null;
  };
  canvas.addEventListener('pointerdown', (e) => { drag = { x: e.clientX, y: e.clientY, yaw, pitch, moved: false }; canvas.setPointerCapture(e.pointerId); });
  canvas.addEventListener('pointermove', (e) => {
    if (drag) {
      const dx = e.clientX - drag.x, dy = e.clientY - drag.y;
      if (Math.abs(dx) + Math.abs(dy) > 4) drag.moved = true;
      const lim = (35 * Math.PI) / 180;
      yaw = Math.max(-lim, Math.min(lim, drag.yaw + dx * 0.008));
      pitch = Math.max(-0.25, Math.min(0.25, drag.pitch + dy * 0.004));
      canvas.style.cursor = 'grabbing';
      return;
    }
    const b = hit(e);
    if (b !== hovered) { hovered = b; paint(); }
    canvas.style.cursor = b ? 'pointer' : 'grab';
    if (b) {
      const i = index[b];
      tip.textContent = `${labels[b] || b}: ${i === 0 ? 'fixed' : describe(i)}`;
      const r = view.getBoundingClientRect();
      tip.style.left = e.clientX - r.left + 'px'; tip.style.top = e.clientY - r.top - 26 + 'px'; tip.style.display = '';
    } else tip.style.display = 'none';
  });
  canvas.addEventListener('pointerup', (e) => {
    const wasDrag = drag?.moved;
    drag = null; canvas.style.cursor = 'grab';
    if (!wasDrag) { const b = hit(e); if (b) onPick(index[b]); }
  });
  canvas.addEventListener('pointerleave', () => { hovered = null; tip.style.display = 'none'; paint(); });

  // Fit the whole model in whatever space the page gives the view.
  let lastW = 0, lastH = 0;
  const resize = () => {
    const w = view.clientWidth, h = view.clientHeight;
    if (!w || !h || (w === lastW && h === lastH)) return;
    lastW = w; lastH = h;
    renderer.setSize(w, h, false);
    camera.aspect = w / h;
    const vFov = (camera.fov * Math.PI) / 180, hFov = 2 * Math.atan(Math.tan(vFov / 2) * camera.aspect);
    const dist = (radius * 0.86) / Math.sin(Math.min(vFov, hFov) / 2);
    camera.position.copy(VIEW_DIR).multiplyScalar(dist);
    camera.lookAt(0, 0, 0);
    camera.updateProjectionMatrix();
  };
  const loop = () => {
    if (!view.isConnected) { renderer.dispose(); return; }
    resize();
    holder.rotation.y += (yaw - holder.rotation.y) * 0.2;
    holder.rotation.x += (pitch - holder.rotation.x) * 0.2;
    renderer.render(scene, camera);
    requestAnimationFrame(loop);
  };

  use(build(rgb(logoColor)));
  loop();
  loadMesh().then((g) => { if (g) use(g); }).catch((err) => console.warn('Could not load models/hades.glb:', err));

  return {
    select(i) { selected = names[i] ?? null; paint(); },
    update() { /* tooltip text is computed on hover */ },
    setLogoColor(c) { mouse?.getObjectByName('logo')?.material?.emissive?.set(rgb(c)); },
  };
}
