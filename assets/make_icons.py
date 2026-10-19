"""Generates the EVE-ALT Preview icons (Icon.ico, Icon-Suspend.ico) and assets/logo-256.png.

Requires Pillow and the Windows Bahnschrift font. Usage, from the repository root:
    python assets/make_icons.py .
"""
import sys
from PIL import Image, ImageDraw, ImageFont
out = sys.argv[1]
SIZES = [16, 20, 24, 32, 40, 48, 64, 256]
BG, BG2 = (14, 17, 21), (24, 30, 37)
THEMES = {"Icon": (88, 196, 220), "Icon-Suspend": (226, 146, 52)}  # cyan active, amber suspended

def font(px, weight):
    f = ImageFont.truetype("C:/Windows/Fonts/bahnschrift.ttf", px)
    f.set_variation_by_axes([weight, 75])  # wght, wdth (condensed)
    return f

def render(size, accent):
    S = 8; W = size * S
    im = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    r = int(W * 0.14)
    d.rounded_rectangle([0, 0, W - 1, W - 1], r, fill=BG)
    # subtle top panel gradient
    for y in range(W // 2):
        a = 1 - y / (W / 2)
        c = tuple(int(BG[i] + (BG2[i] - BG[i]) * a) for i in range(3))
        d.line([(r // 2, y + r // 3), (W - r // 2, y + r // 3)], fill=c)
    d.rounded_rectangle([0, 0, W - 1, W - 1], r, outline=accent, width=max(S, int(W * (0.045 if size < 64 else 0.028))))
    # corner brackets
    m, L, t = int(W * 0.16), int(W * 0.14), max(S, int(W * 0.035))
    dim = tuple(int(c * 0.55) for c in accent)
    for (x, y, sx, sy) in [(m, m, 1, 1), (W - m, m, -1, 1), (m, W - m, 1, -1), (W - m, W - m, -1, -1)]:
        if size >= 32:
            d.line([(x, y), (x + sx * L, y)], fill=dim, width=t)
            d.line([(x, y), (x, y + sy * L)], fill=dim, width=t)
    # ALT wordmark
    fs = int(W * (0.50 if size >= 32 else 0.56))
    f = font(fs, 700)
    bb = d.textbbox((0, 0), "ALT", font=f)
    tw, th = bb[2] - bb[0], bb[3] - bb[1]
    if tw > W * 0.84:
        f = font(int(fs * W * 0.84 / tw), 700); bb = d.textbbox((0, 0), "ALT", font=f); tw, th = bb[2]-bb[0], bb[3]-bb[1]
    ty = (W - th) / 2 - bb[1] - (W * 0.03 if size >= 32 else 0)
    d.text(((W - tw) / 2 - bb[0], ty), "ALT", font=f, fill=(232, 238, 242))
    # accent underline
    if size >= 24:
        uy = ty + bb[3] + W * 0.07
        d.rectangle([W * 0.30, uy, W * 0.70, uy + max(S, W * 0.035)], fill=accent)
    return im.resize((size, size), Image.LANCZOS)

for name, accent in THEMES.items():
    imgs = [render(s, accent) for s in SIZES]
    imgs[-1].save(f"{out}/{name}.ico", sizes=[(s, s) for s in SIZES], append_images=imgs[:-1])
    if name == "Icon":
        imgs[-1].save(f"{out}/assets/logo-256.png")
