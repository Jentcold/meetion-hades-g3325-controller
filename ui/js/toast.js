// Small status message in the bottom-right corner (main window only).
let timer;
export function toast(msg, err = false) {
  const t = document.querySelector('#toast');
  if (!t) return;
  t.textContent = msg;
  t.className = 'toast show' + (err ? ' err' : '');
  clearTimeout(timer);
  timer = setTimeout(() => (t.className = 'toast'), 2600);
}
