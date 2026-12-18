"""Render the MeeTion M emblem (same geometry as ui/img/meetion-m.svg) to the tray/app icon files."""
from pathlib import Path

from PIL import Image, ImageDraw

OUT = Path(__file__).resolve().parents[1] / "ui" / "img"
STOPS = [(0, (255, 210, 122)), (0.3, (255, 138, 50)), (0.58, (232, 54, 26)), (1, (58, 5, 0))]


def _grad(y: float):
    for (a, ca), (b, cb) in zip(STOPS, STOPS[1:]):
        if a <= y <= b:
            f = (y - a) / (b - a)
            return tuple(round(ca[i] + (cb[i] - ca[i]) * f) for i in range(3))
    return STOPS[-1][1]


def render(size: int) -> Image.Image:
    s = size * 4 / 48                                   # draw 4x, then downsample for smooth edges
    W = size * 4
    sc = lambda pts: [(x * s, y * s + (W - 42 * s) / 2) for x, y in pts]
    mask = Image.new("L", (W, W), 0)
    d = ImageDraw.Draw(mask)
    d.polygon(sc([(24, 2.5), (45, 10), (38.5, 28.5), (24, 40), (9.5, 28.5), (3, 10)]), fill=255)
    d.polygon(sc([(24, 6.8), (37.5, 14), (24, 21.5), (10.5, 14)]), fill=0)
    for pts, w in (([(10.5, 17.5), (24, 27.5), (37.5, 17.5)], 1.5), ([(9, 18.5), (16, 33)], 1.1), ([(39, 18.5), (32, 33)], 1.1)):
        d.line(sc(pts), fill=0, width=max(1, round(w * s)), joint="curve")
    grad = Image.new("RGB", (W, W))
    gd = ImageDraw.Draw(grad)
    top, h = (W - 42 * s) / 2, 42 * s
    for y in range(W):
        gd.line([(0, y), (W, y)], fill=_grad(min(1, max(0, (y - top - 2.5 * s) / (37.5 * s)))))
    im = grad.convert("RGBA")
    im.putalpha(mask)
    return im.resize((size, size), Image.LANCZOS)


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    big = render(256)
    big.save(OUT / "app-icon.png")
    big.save(OUT / "app-icon.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (256, 256)])


if __name__ == "__main__":
    main()
