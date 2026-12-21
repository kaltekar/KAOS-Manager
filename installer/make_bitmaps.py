"""Draws the installer's two bitmaps from the app's mark (assets/make_icons.py):
dialog.bmp (493 x 312, the welcome and finish pages: the mark on a dark band at the left) and
banner.bmp (493 x 58, the top of the other pages: the mark at the right).

Requires Pillow. Usage, from the repository root:
    python installer/make_bitmaps.py
"""
import sys
from pathlib import Path
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "assets"))
import make_icons  # noqa: E402

OUT = ROOT / "installer"
WHITE = (255, 255, 255)


def mark(px):
    return make_icons.large(px, make_icons.THEMES["Icon"])


def dialog():
    im = Image.new("RGB", (493, 312), WHITE)
    im.paste(make_icons.BG, (0, 0, 164, 312))
    m = mark(120)
    im.paste(m, ((164 - 120) // 2, (312 - 120) // 2), m)
    im.save(OUT / "dialog.bmp")


def banner():
    im = Image.new("RGB", (493, 58), WHITE)
    m = mark(46)
    im.paste(m, (493 - 46 - 8, 6), m)
    im.save(OUT / "banner.bmp")


if __name__ == "__main__":
    dialog()
    banner()
