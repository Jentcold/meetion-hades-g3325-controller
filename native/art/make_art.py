"""Pre-render the artwork the native app only places at run time (anything costly to draw live).

Run from the repo root:  python native/art/make_art.py   -> native/art/out/*.png, app.ico
Sources: art/src (mouse photo, icon) and the shapes of art/src/bg.svg and art/src/meetion-m.svg, redrawn with PIL.
Colour-changing art (glow, embers, mouse glow) is white; the app tints it to the mouse lighting.
"""
from __future__ import annotations

import math
import shutil
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[2]
SRC = Path(__file__).resolve().parent / "src"
OUT = Path(__file__).resolve().parent / "out"


def lerp(a, b, t):
    return tuple(round(x + (y - x) * t) for x, y in zip(a, b))


def hexrgb(h):
    h = h.lstrip("#")
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def radial_alpha(w, h, cx, cy, rx, ry, stops):
    """Alpha mask: stops = [(pos 0..1, alpha 0..1)], distance measured on an ellipse."""
    img = Image.new("L", (w, h))
    px = img.load()
    for y in range(h):
        for x in range(w):
            d = math.hypot((x + .5 - cx) / rx, (y + .5 - cy) / ry)
            a = stops[-1][1]
            for (p0, a0), (p1, a1) in zip(stops, stops[1:]):
                if d <= p1:
                    a = a0 if d <= p0 else a0 + (a1 - a0) * (d - p0) / (p1 - p0)
                    break
            px[x, y] = round(255 * max(0, min(1, a)))
    return img


def background(w=1600, h=1000):
    """bg.svg without the coloured glow (the app draws that live)."""
    s = 2                                             # draw at 2x, then shrink: smooth edges
    W, H = w * s, h * s
    top, bot = hexrgb("#0b0b0d"), hexrgb("#140c0b")
    img = Image.new("RGB", (W, H))
    d = ImageDraw.Draw(img)
    for y in range(H):
        d.line([(0, y), (W, y)], fill=lerp(top, bot, y / (H - 1)))
    sx, sy = W / 1600, H / 1000

    def P(pts):
        return [(x * sx, y * sy) for x, y in pts]

    def slab(pts, opacity):
        layer = Image.new("RGB", (W, H))
        ld = ImageDraw.Draw(layer)
        a, b = hexrgb("#1d1e22"), hexrgb("#101114")
        for y in range(H):                            # diagonal gradient approximated per row
            ld.line([(0, y), (W, y)], fill=lerp(a, b, y / (H - 1)))
        mask = Image.new("L", (W, H))
        ImageDraw.Draw(mask).polygon(P(pts), fill=round(255 * opacity * .85))
        img.paste(layer, (0, 0), mask)

    slab([(-50, 1000), (520, 330), (760, 1000)], 1)
    slab([(1650, 1000), (1080, 300), (840, 1000)], .8)
    m = Image.new("L", (W, H))
    ImageDraw.Draw(m).polygon(P([(520, 330), (800, 0), (1080, 300), (800, 620)]), fill=round(255 * .55 * .85))
    img.paste(Image.new("RGB", (W, H), hexrgb("#0e0e11")), (0, 0), m)
    d = ImageDraw.Draw(img)
    for pts in ([(-50, 1000), (520, 330), (760, 1000)], [(1650, 1000), (1080, 300), (840, 1000)]):
        d.line(P(pts), fill=lerp(top, hexrgb("#2c2e33"), .85), width=max(1, round(1.2 * s)))
    # faint emblem outline
    emb = [(24, 2.5), (45, 10), (38.5, 28.5), (24, 40), (9.5, 28.5), (3, 10)]
    inner = [(24, 6.8), (37.5, 14), (24, 21.5), (10.5, 14)]
    for poly in (emb, inner):
        pts = [((800 + (x - 24) * 15) * sx, (470 + (y - 21) * 15) * sy) for x, y in poly]
        ov = Image.new("L", (W, H))
        ImageDraw.Draw(ov).line(pts + [pts[0]], fill=13, width=max(1, round(2.7 * s)))
        img = Image.composite(Image.new("RGB", (W, H), (255, 255, 255)), img, ov)
    img = img.resize((w, h), Image.LANCZOS)
    vig = radial_alpha(w // 4, h // 4, w / 8, h / 8, 950 / 1600 * w / 4, 950 / 1600 * w / 4, [(0, 0), (.55, 0), (1, .75)]).resize((w, h), Image.BILINEAR)
    img = Image.composite(Image.new("RGB", (w, h)), img, vig)
    return img


def glow():
    """The coloured glow under the mouse (CSS: ellipse 58% 62% at 50% 64%, .30 -> .11 at 45% -> 0 at 78%)."""
    w, h = 192, 128
    a = radial_alpha(w, h, w * .5, h * .64, w * .58, h * .62, [(0, .30), (.45, .11), (.78, 0), (1, 0)])
    img = Image.new("RGBA", (w, h), (255, 255, 255, 0))
    img.putalpha(a)
    return img


def ember():
    """Soft dot: bright core, glowing halo (same stops as the web version)."""
    n = 48
    a = radial_alpha(n, n, n / 2, n / 2, n / 2, n / 2, [(0, 1), (.18, .95), (.3, .35), (1, 0)])
    img = Image.new("RGBA", (n, n), (255, 255, 255, 0))
    img.putalpha(a)
    return img


def mouse_parts(size=600):
    src = Image.open(SRC / "mouse.png").convert("RGBA")
    m = src.resize((size, round(size * src.height / src.width)), Image.LANCZOS)
    pad = 80
    canvas = (m.width + pad * 2, m.height + pad * 2)
    alpha = Image.new("L", canvas)
    alpha.paste(m.getchannel("A"), (pad, pad))
    # coloured glow: drop-shadow(0 0 28px) at .28 -> white, tinted by the app
    g = alpha.filter(ImageFilter.GaussianBlur(28 * size / 380 / 2))
    g = g.point(lambda v: round(v * .28 * 1.6))
    glow_img = Image.new("RGBA", canvas, (255, 255, 255, 0))
    glow_img.putalpha(g)
    # dark shadow: drop-shadow(0 30px 40px rgba(0,0,0,.7))
    off = round(30 * size / 380)
    sh = Image.new("L", canvas)
    sh.paste(alpha, (0, off))
    sh = sh.filter(ImageFilter.GaussianBlur(40 * size / 380 / 2)).point(lambda v: round(v * .7))
    dark = Image.new("RGBA", canvas, (0, 0, 0, 0))
    dark.putalpha(sh)
    photo = Image.new("RGBA", canvas, (0, 0, 0, 0))
    photo.paste(m, (pad, pad), m)
    return photo, glow_img, dark


def card_shadow(r=12, blur=16):
    """9-slice soft shadow around a card: 0 12px 32px black .45 + a faint warm 0 0 24px glow.
    The card itself (gradient, border) is drawn live; this sits underneath it."""
    pad = 40
    size = pad * 2 + 64
    base = Image.new("L", (size, size))
    ImageDraw.Draw(base).rounded_rectangle([pad, pad, size - pad, size - pad], r * 1, fill=255)
    dark = Image.new("L", (size, size))
    dark.paste(base.crop((0, 0, size, size - 12)), (0, 12))
    dark = dark.filter(ImageFilter.GaussianBlur(blur)).point(lambda v: round(v * .45))
    warm = base.filter(ImageFilter.GaussianBlur(12)).point(lambda v: round(v * .10))
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    img.putalpha(dark)
    w = Image.new("RGBA", (size, size), (232, 70, 44, 0))
    w.putalpha(warm)
    img = Image.alpha_composite(img, w)
    # cut the card area itself out, so translucent cards don't show the shadow through
    hole = ImageChops.invert(base)
    img.putalpha(ImageChops.multiply(img.getchannel("A"), hole))
    return img, pad


def logo(px):
    s = 8
    W, H = 48 * s, 42 * s
    grad = Image.new("RGB", (W, H))
    d = ImageDraw.Draw(grad)
    stops = [(0, "#ffd27a"), (.3, "#ff8a32"), (.58, "#e8361a"), (1, "#3a0500")]
    for y in range(H):
        t = y / (H - 1)
        for (p0, c0), (p1, c1) in zip(stops, stops[1:]):
            if t <= p1:
                d.line([(0, y), (W, y)], fill=lerp(hexrgb(c0), hexrgb(c1), (t - p0) / (p1 - p0)))
                break
    mask = Image.new("L", (W, H))
    md = ImageDraw.Draw(mask)
    md.polygon([(x * s, y * s) for x, y in [(24, 2.5), (45, 10), (38.5, 28.5), (24, 40), (9.5, 28.5), (3, 10)]], fill=255)
    md.polygon([(x * s, y * s) for x, y in [(24, 6.8), (37.5, 14), (24, 21.5), (10.5, 14)]], fill=0)
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    img.paste(grad, (0, 0), mask)
    d = ImageDraw.Draw(img)
    dark = hexrgb("#17181b")
    d.line([(10.5 * s, 17.5 * s), (24 * s, 27.5 * s), (37.5 * s, 17.5 * s)], fill=dark, width=round(1.5 * s))
    d.line([(9 * s, 18.5 * s), (16 * s, 33 * s)], fill=dark, width=round(1.1 * s))
    d.line([(39 * s, 18.5 * s), (32 * s, 33 * s)], fill=dark, width=round(1.1 * s))
    # keep the strokes inside the shield
    a = ImageChops.multiply(img.getchannel("A"), mask)
    img.putalpha(a)
    return img.resize((px, round(px * 42 / 48)), Image.LANCZOS)


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    background(1600, 1000).save(OUT / "bg.png", optimize=True)
    glow().save(OUT / "glow.png")
    ember().save(OUT / "ember.png")
    photo, mglow, mdark = mouse_parts(600)
    photo.save(OUT / "mouse.png", optimize=True)
    mglow.save(OUT / "mouse_glow.png", optimize=True)
    mdark.save(OUT / "mouse_shadow.png", optimize=True)
    sh, pad = card_shadow()
    sh.save(OUT / f"card_shadow.png")
    (OUT / "card_shadow.txt").write_text(str(pad))
    logo(64).save(OUT / "logo.png")
    shutil.copy(SRC / "app-icon.ico", OUT / "app.ico")
    for f in sorted(OUT.iterdir()):
        print(f"{f.name:20} {f.stat().st_size:>8} bytes")


if __name__ == "__main__":
    main()
