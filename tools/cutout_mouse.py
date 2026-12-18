"""One-off: cut the product photo of the mouse out of its white background -> ui/img/mouse.png."""
import sys
from collections import deque

from PIL import Image, ImageFilter


def cutout(src: str, dst: str, tol: int = 38) -> None:
    im = Image.open(src).convert("RGB")
    w, h = im.size
    px = im.load()
    bg = bytearray(w * h)                     # 1 = background reachable from the border
    q = deque((x, y) for x in range(w) for y in (0, h - 1)) + deque((x, y) for y in range(h) for x in (0, w - 1)) if False else deque()
    for x in range(w):
        q.append((x, 0)); q.append((x, h - 1))
    for y in range(h):
        q.append((0, y)); q.append((w - 1, y))
    while q:
        x, y = q.popleft()
        i = y * w + x
        if bg[i]:
            continue
        r, g, b = px[x, y]
        if min(r, g, b) < 255 - tol:
            continue
        bg[i] = 1
        for nx, ny in ((x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1)):
            if 0 <= nx < w and 0 <= ny < h and not bg[ny * w + nx]:
                q.append((nx, ny))
    alpha = Image.new("L", (w, h), 255)
    a = alpha.load()
    for y in range(h):
        for x in range(w):
            if bg[y * w + x]:
                a[x, y] = 0
    alpha = alpha.filter(ImageFilter.MinFilter(3)).filter(ImageFilter.GaussianBlur(0.8))
    # Pull the white fringe out of edge pixels so they don't glow on a dark background.
    out = im.convert("RGBA")
    o = out.load()
    for y in range(h):
        for x in range(w):
            al = a[x, y] if False else alpha.getpixel((x, y))
            if 0 < al < 255:
                r, g, b = px[x, y]
                f = al / 255
                o[x, y] = (int(r * f), int(g * f), int(b * f), al)
            else:
                r, g, b, _ = o[x, y]
                o[x, y] = (r, g, b, al)
    out = out.crop(out.getchannel("A").getbbox())
    out = out.resize((out.width * 2, out.height * 2), Image.LANCZOS)
    out.save(dst)
    print(dst, out.size)


if __name__ == "__main__":
    cutout(sys.argv[1], sys.argv[2])
