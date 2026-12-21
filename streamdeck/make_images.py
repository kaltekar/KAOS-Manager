"""Generates the Stream Deck plugin's images from the app's mark (assets/make_icons.py), in its colors.

Requires Pillow. Usage, from the repository root:
    python streamdeck/make_images.py
"""
from pathlib import Path
import sys
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "assets"))
import make_icons  # noqa: E402

OUT = ROOT / "streamdeck" / "net.kaltekar.kaosmanager.sdPlugin" / "imgs"
LOGO = Image.open(ROOT / "assets" / "logo-256.png").convert("RGBA")
BG = make_icons.BG + (255,)
EDGE = make_icons.BG_EDGE + (255,)
ACCENT = make_icons.THEMES["Icon"] + (255,)
WHITE = (255, 255, 255, 255)


def save(im, name, size):
    """Saves name.png at size and name@2x.png at twice the size (drawn at 4x and scaled down)."""
    for suffix, px in (("", size), ("@2x", size * 2)):
        im.resize((px, px), Image.LANCZOS).save(OUT / f"{name}{suffix}.png")


def logo(px):
    return LOGO.resize((px, px), Image.LANCZOS)


def key(lit):
    """A key background: the logo at the top, room for the title below; lit keys get an accent frame."""
    W = 576  # 4x of 144
    im = Image.new("RGBA", (W, W), BG)
    d = ImageDraw.Draw(im)
    frame = ACCENT if lit else EDGE
    d.rounded_rectangle([12, 12, W - 13, W - 13], radius=72, outline=frame, width=28 if lit else 12)
    mark = logo(224)
    if not lit:
        # Dimmed when not lit, so the lit one stands out at a glance
        mark.putalpha(mark.getchannel("A").point(lambda a: a * 55 // 100))
    im.alpha_composite(mark, ((W - 224) // 2, 64))
    return im


def silhouette(draw_shape, size=160):
    """A white glyph on transparent, for the action list and category (Stream Deck tints these)."""
    im = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw_shape(ImageDraw.Draw(im), size)
    return im


def glyph_profile(d, s):
    # Three stacked rows, the middle one picked
    for i, y in enumerate((0.22, 0.45, 0.68)):
        width = 0.10 if i == 1 else 0.06
        d.rounded_rectangle([s * 0.14, s * y, s * 0.86, s * (y + 0.12)], radius=s * 0.04, outline=WHITE if i != 1 else None,
                            fill=WHITE if i == 1 else None, width=int(s * width / 2))


def glyph_run(d, s):
    d.polygon([(s * 0.30, s * 0.18), (s * 0.30, s * 0.82), (s * 0.82, s * 0.50)], fill=WHITE)


def glyph_dial(d, s):
    # A knob with its marker dot
    d.ellipse([s * 0.12, s * 0.12, s * 0.88, s * 0.88], outline=WHITE, width=int(s * 0.08))
    d.ellipse([s * 0.44, s * 0.24, s * 0.56, s * 0.36], fill=WHITE)


def glyph_panel(d, s):
    # A small grid of keys: the panel of KAOS Manager keys
    k = s * 0.22
    for row in range(2):
        for col in range(3):
            x, y = s * 0.1 + col * s * 0.29, s * 0.24 + row * s * 0.29
            d.rounded_rectangle([x, y, x + k, y + k], radius=s * 0.04, fill=WHITE if (row, col) == (0, 0) else None, outline=WHITE, width=int(s * 0.05))


def glyph_category(d, s):
    # The mark in white: the eight outer tiles faint, the lit one solid
    k = s / 256
    for x, y in make_icons.OUTER:
        d.rounded_rectangle([x * k, y * k, (x + 56) * k, (y + 56) * k], radius=10 * k, fill=(255, 255, 255, 115))
    d.rounded_rectangle([78 * k, 78 * k, 178 * k, 178 * k], radius=14 * k, fill=WHITE)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    plugin = logo(256)
    plugin.save(OUT / "plugin.png")
    make_icons.large(512, make_icons.THEMES["Icon"]).save(OUT / "plugin@2x.png")
    save(key(False), "key-off", 72)
    save(key(True), "key-on", 72)
    save(logo(256), "dial", 72)
    save(silhouette(glyph_category), "category", 28)
    save(silhouette(glyph_profile), "action-profile", 20)
    save(silhouette(glyph_run), "action-run", 20)
    save(silhouette(glyph_dial), "action-dial", 20)
    save(silhouette(glyph_panel), "action-panel", 20)


if __name__ == "__main__":
    main()
