#!/usr/bin/env python3
"""gen_ps_glyphs.py -- writes the PlayStation button pictures the key caps use when the pad in use is a DualShock / DualSense
(OuGlyphs.Device.PlayStation):
  Resources/OpenFrontEnd/Textures/PsCross.png, PsCircle.png, PsSquare.png, PsTriangle.png   the face buttons
  Resources/OpenFrontEnd/Textures/PsOptions.png, PsCreate.png                              the two small buttons (original-style pages)
Each is a 128 x 128 dark round button with a light rim and the button's symbol in its own colour (drawn here, not copied from
any artwork). The modern pages show them through OuModern.uss (.mxa-key-ps-*), the original-style pages through PsGlyphs.cs.
Needs Pillow (pip install pillow); drawn 4x larger and scaled down for smooth edges."""
import math
from pathlib import Path
from PIL import Image, ImageDraw

OUT = Path(__file__).resolve().parents[1] / "Unity/Reflex/Assets/OpenFrontEnd/Resources/OpenFrontEnd/Textures"
N, SS = 128, 4
S = N * SS
BODY = (26, 28, 34, 255)
RIM = (92, 96, 108, 255)
COLORS = {
    "Cross": (126, 178, 236, 255),     # blue
    "Circle": (244, 104, 108, 255),    # red
    "Square": (232, 156, 210, 255),    # pink
    "Triangle": (64, 214, 172, 255),   # green
}


def disc():
    im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    m = 2 * SS
    d.ellipse((m, m, S - m, S - m), fill=RIM)
    r = 5 * SS
    d.ellipse((m + r, m + r, S - m - r, S - m - r), fill=BODY)
    return im, d


def stroke_poly(d, pts, color, w):
    pts = pts + [pts[0]]
    d.line(pts, fill=color, width=w, joint="curve")
    for x, y in pts: d.ellipse((x - w / 2, y - w / 2, x + w / 2, y + w / 2), fill=color)


def face(name):
    im, d = disc()
    c, w, k = COLORS[name], 11 * SS, S / 2
    if name == "Cross":
        a = 0.225 * S
        for (x0, y0, x1, y1) in ((k - a, k - a, k + a, k + a), (k - a, k + a, k + a, k - a)):
            d.line((x0, y0, x1, y1), fill=c, width=w)
            for x, y in ((x0, y0), (x1, y1)): d.ellipse((x - w / 2, y - w / 2, x + w / 2, y + w / 2), fill=c)
    elif name == "Circle":
        r = 0.235 * S
        d.ellipse((k - r, k - r, k + r, k + r), outline=c, width=w)
    elif name == "Square":
        a = 0.21 * S
        stroke_poly(d, [(k - a, k - a), (k + a, k - a), (k + a, k + a), (k - a, k + a)], c, w)
    elif name == "Triangle":
        r = 0.275 * S; cy = k + 0.04 * S
        pts = [(k + r * math.sin(t), cy - r * math.cos(t)) for t in (0, 2 * math.pi / 3, 4 * math.pi / 3)]
        stroke_poly(d, pts, c, w)
    return im


def small(name):
    im, d = disc()
    c, w, k = (226, 228, 234, 255), 6 * SS, S / 2
    if name == "Options":   # three short bars
        for dy in (-0.13, 0, 0.13):
            y = k + dy * S
            d.line((k - 0.17 * S, y, k + 0.17 * S, y), fill=c, width=w)
    else:                   # Create: three strokes fanning out
        for t in (-0.7, 0, 0.7):
            x0, y0 = k + math.sin(t) * 0.04 * S, k + 0.16 * S
            x1, y1 = k + math.sin(t) * 0.2 * S, k - 0.16 * S
            d.line((x0, y0, x1, y1), fill=c, width=w)
    return im


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for n in COLORS: face(n).resize((N, N), Image.LANCZOS).save(OUT / f"Ps{n}.png")
    for n in ("Options", "Create"): small(n).resize((N, N), Image.LANCZOS).save(OUT / f"Ps{n}.png")
    print("wrote", OUT)


if __name__ == "__main__":
    main()
