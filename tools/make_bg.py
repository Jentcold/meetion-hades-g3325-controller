"""Generate ui/img/bg.svg: dark angled panels, an ember glow, a faint MeeTion M and scattered embers."""
import random
from pathlib import Path

OUT = Path(__file__).resolve().parents[1] / "ui" / "img" / "bg.svg"


def main() -> None:
    rnd = random.Random(7)
    embers = []
    for _ in range(0):          # embers are animated now (ui/js/embers.js)
        x = rnd.gauss(800, 380)
        y = 1000 - abs(rnd.gauss(0, 330))
        r = rnd.choice([1, 1, 1.4, 1.8, 2.4])
        o = round(rnd.uniform(0.15, 0.7) * (y / 1000), 2)
        c = rnd.choice(["#ff7a2a", "#e8462c", "#ffb04a", "#ff5a1e"])
        embers.append(f'<circle cx="{x:.0f}" cy="{y:.0f}" r="{r}" fill="{c}" opacity="{o}"/>')
    # MeeTion M emblem geometry (same as meetion-m.svg), scaled up as a watermark
    m = ("M24 2.5 L45 10 L38.5 28.5 L24 40 L9.5 28.5 L3 10 Z M24 6.8 L37.5 14 L24 21.5 L10.5 14 Z")
    svg = f'''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1600 1000" preserveAspectRatio="xMidYMid slice">
  <defs>
    <linearGradient id="base" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0" stop-color="#0b0b0d"/><stop offset="1" stop-color="#140c0b"/>
    </linearGradient>
    <radialGradient id="ember" cx="800" cy="640" r="560" gradientUnits="userSpaceOnUse">
      <stop offset="0" stop-color="#e8462c" stop-opacity=".34"/>
      <stop offset=".45" stop-color="#8a1f10" stop-opacity=".16"/>
      <stop offset="1" stop-color="#000" stop-opacity="0"/>
    </radialGradient>
    <radialGradient id="vig" cx="800" cy="500" r="950" gradientUnits="userSpaceOnUse">
      <stop offset=".55" stop-color="#000" stop-opacity="0"/><stop offset="1" stop-color="#000" stop-opacity=".75"/>
    </radialGradient>
    <linearGradient id="slab" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0" stop-color="#1d1e22"/><stop offset="1" stop-color="#101114"/>
    </linearGradient>
  </defs>
  <rect width="1600" height="1000" fill="url(#base)"/>
  <g opacity=".85">
    <polygon points="-50,1000 520,330 760,1000" fill="url(#slab)"/>
    <polygon points="1650,1000 1080,300 840,1000" fill="url(#slab)" opacity=".8"/>
    <polygon points="520,330 800,0 1080,300 800,620" fill="#0e0e11" opacity=".55"/>
    <polyline points="-50,1000 520,330 760,1000" fill="none" stroke="#2c2e33" stroke-width="1.2"/>
    <polyline points="1650,1000 1080,300 840,1000" fill="none" stroke="#2c2e33" stroke-width="1.2"/>
  </g>
  <!-- the coloured glow is drawn by the app (follows the mouse lighting), see .glow in theme.css -->
  <path d="{m}" transform="translate(800 470) scale(15) translate(-24 -21)" fill="none" stroke="#ffffff" stroke-opacity=".05" stroke-width=".18" fill-rule="evenodd"/>
  <g>{"".join(embers)}</g>
  <rect width="1600" height="1000" fill="url(#vig)"/>
</svg>
'''
    OUT.write_text(svg, encoding="utf-8")
    print(OUT, len(svg))


if __name__ == "__main__":
    main()
