// The mouse as a product photo with a clickable spot on each button.
// Spot positions are percentages of ui/img/mouse.png (diagonal back-left view; the front is top-left).
export const SPOTS = {
  left:         [14.7, 12.6],
  wheel_click:  [31.7, 5.4],
  dpi_up:       [42.3, 9.3],
  dpi_down:     [49.0, 12.6],
  right:        [61.0, 14.0],
  side_forward: [12.0, 27.2],
  side_back:    [23.3, 34.7],
  side_third:   [8.4, 38.3],
};

export function mountMouse(view, { names, labels, describe, onPick }) {
  const index = Object.fromEntries(Object.entries(names).map(([i, n]) => [n, Number(i)]));
  const stage = document.createElement('div');
  stage.className = 'mouse-stage';
  const img = document.createElement('img');
  img.src = 'img/mouse.png';
  img.alt = 'MeeTion Hades mouse';
  img.draggable = false;
  stage.append(img);
  const spots = {};
  for (const [name, [x, y]] of Object.entries(SPOTS)) {
    if (!(name in index)) continue;
    const b = document.createElement('button');
    b.className = 'spot' + (index[name] === 0 ? ' fixed' : '');
    b.style.left = x + '%';
    b.style.top = y + '%';
    b.setAttribute('aria-label', labels[name] || name);
    const tag = document.createElement('span');
    tag.className = 'spot-tag';
    b.append(tag);
    b.addEventListener('mouseenter', () => { tag.textContent = `${labels[name] || name}: ${index[name] === 0 ? 'fixed' : describe(index[name])}`; });
    b.addEventListener('click', () => onPick(index[name]));
    stage.append(b);
    spots[name] = b;
  }
  view.replaceChildren(stage);
  return {
    select(i) {
      for (const [name, b] of Object.entries(spots)) {
        const on = index[name] === Number(i);
        b.classList.toggle('on', on);
        if (on) b.firstChild.textContent = labels[name] || name;
      }
    },
    update() {},
    setLogoColor() {},
  };
}
