"""Draws the game's icon: game/icon.png (project, window) and game/icon.ico (the exe; every size drawn on its own).

    python tools/icon.py        (needs Pillow)

A hole in a ceiling, and under it one hopper with its lamp on. Colours are those of docs/UI.md.
"""
import io
import struct
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

BG, LINE, DIM, INK = "#0c0a06", "#734f00", "#946600", "#ffb000"
SIZES = (256, 128, 64, 48, 32, 24, 20, 16)


def draw(size):
    """On a field of 64 x 64, drawn 8 times larger and made smaller."""
    small = size <= 24
    k = max(8, 2048 // size) * size / 64
    n = round(64 * k)
    im = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)

    def box(x0, y0, x1, y1, fill, r=0.0):
        d.rounded_rectangle((x0 * k, y0 * k, x1 * k - 1, y1 * k - 1), r * k, fill)

    def poly(points, fill):
        d.polygon([(x * k, y * k) for x, y in points], fill)

    def line(points, width, fill):
        p = [(x * k, y * k) for x, y in points]
        d.line(p, fill, round(width * k), joint="curve")
        for x, y in p:
            r = width * k / 2
            d.ellipse((x - r, y - r, x + r, y + r), fill)

    box(0, 0, 64, 64, LINE, 9)
    box(1.6, 1.6, 62.4, 62.4, BG, 7.6)
    # light that falls through the hole
    poly([(24, 14), (40, 14), (53, 56), (11, 56)], "#2b2008" if small else "#241b08")
    # the ceiling, and the hole in it
    thick = 4
    for x0, x1 in ((4, 20), (44, 60)) if small else ((6, 23), (41, 58)):
        box(x0, 12 if small else 10, x1, 12 + thick if small else 10 + thick, "#bd8200" if small else DIM)
    if not small:
        for x in (10, 15, 20, 44, 49, 54):  # hatching: solid ground above
            line([(x - 2, 9), (x + 1.4, 5.6)], 0.9, LINE)
        box(6, 55.5, 58, 57, LINE)
    if small:  # the hopper on a grid of 16: a wide body with a bright eye, a leg, a wide foot (any finer and it reads as a 9)
        box(16, 24, 48, 40, INK, 2)
        box(24, 28, 40, 36, BG)
        box(28, 28, 36, 36, "#fff1c4")
        box(28, 40, 36, 52, DIM)
        box(20, 50, 44, 56, INK)
        return im.resize((size, size), Image.LANCZOS)
    # the hopper: folded leg, foot, body
    line([(32, 36), (40.5, 43.5), (32, 52)], 3.4, INK)
    line([(27.5, 36), (36, 43.8), (29.5, 50)], 1.5, DIM)
    box(26, 51.5, 38, 55.5, INK, 1.2)
    poly([(20, 25), (24, 21), (40, 21), (44, 25), (44, 34), (40, 38), (24, 38), (20, 34)], INK)
    # its eye and aerial
    d.ellipse((26.2 * k, 23.7 * k, 37.8 * k, 35.3 * k), BG)
    d.ellipse((29 * k, 26.5 * k, 35 * k, 32.5 * k), "#fff1c4")
    line([(41, 21), (41, 16.8)], 1.2, INK)
    glow = Image.new("RGBA", im.size, (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse((25 * k, 22.5 * k, 39 * k, 36.5 * k), (255, 200, 90, 90))
    im = Image.alpha_composite(im, glow.filter(ImageFilter.GaussianBlur(2.2 * k)))
    return im.resize((size, size), Image.LANCZOS)


def main(folder):
    pictures = {s: draw(s) for s in SIZES}
    pictures[256].save(folder / "icon.png", optimize=True)
    data = []
    for s in SIZES:
        b = io.BytesIO()
        pictures[s].save(b, "PNG", optimize=True)
        data.append(b.getvalue())
    at = 6 + 16 * len(SIZES)
    out = struct.pack("<HHH", 0, 1, len(SIZES))
    for s, b in zip(SIZES, data):
        out += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(b), at)
        at += len(b)
    (folder / "icon.ico").write_bytes(out + b"".join(data))


if __name__ == "__main__":
    main(Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "game")
