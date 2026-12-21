"""Generates the KAOS Manager icons (Icon.ico, Icon-Suspend.ico) and assets/logo-256.png.

The mark: a 3 x 3 grid of window tiles, the middle one larger and lit (the brand package's kaos-mark-color.svg,
on a 256 grid). Sizes up to 32 px are drawn pixel by pixel on a fitted grid, so the tiles stay apart; larger ones
are drawn from the 256 grid and scaled down. The suspend icon lights the middle tile amber instead of purple.

Requires Pillow. Usage, from the repository root:
    python assets/make_icons.py .
"""
import sys
from PIL import Image, ImageDraw, ImageFilter

SIZES = [16, 20, 24, 32, 40, 48, 64, 256]
BG, BG_EDGE = (11, 17, 30), (49, 46, 89)
TILE, TILE_EDGE, TILE_SMALL = (76, 58, 105), (124, 92, 157), (98, 78, 136)
THEMES = {"Icon": (139, 92, 246), "Icon-Suspend": (226, 146, 52)}  # purple active, amber suspended

# 256 grid: outer tiles at 34, 100, 166 (56 wide), the lit one 78..178
OUTER = [(x, y) for y in (34, 100, 166) for x in (34, 100, 166) if (x, y) != (100, 100)]

# Fitted grids for small sizes: (tile start offsets, tile size, lit tile start, lit tile end, background radius)
SMALL = {
    16: ((1, 6, 11), 4, 5, 10, 3),
    20: ((2, 8, 14), 4, 6, 13, 4),
    24: ((1, 9, 17), 6, 7, 16, 5),
    32: ((2, 12, 22), 8, 9, 22, 6),
}


def small(size, lit):
    starts, t, c0, c1, r = SMALL[size]
    im = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle([0, 0, size - 1, size - 1], r, fill=BG)
    edge = size >= 32
    for y in starts:
        for x in starts:
            if (x, y) == (starts[1], starts[1]):
                continue
            d.rounded_rectangle([x, y, x + t - 1, y + t - 1], 1 if t <= 6 else 2,
                                fill=TILE if edge else TILE_SMALL, outline=TILE_EDGE if edge else None)
    d.rounded_rectangle([c0, c0, c1, c1], 1 if size <= 20 else 2, fill=lit)
    return im


def large(size, lit):
    S = 4 if size >= 128 else 8
    W = size * S
    k = W / 256
    im = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle([8 * k, 8 * k, 248 * k, 248 * k], 44 * k, fill=BG, outline=BG_EDGE, width=max(1, round(4 * k)))
    for x, y in OUTER:
        d.rounded_rectangle([x * k, y * k, (x + 56) * k, (y + 56) * k], 10 * k, fill=TILE, outline=TILE_EDGE,
                            width=max(1, round(4 * k)))
    # The lit tile's soft glow, then the tile
    glow = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    ImageDraw.Draw(glow).rounded_rectangle([78 * k, 78 * k, 178 * k, 178 * k], 14 * k, fill=lit + (140,))
    im.alpha_composite(glow.filter(ImageFilter.GaussianBlur(6 * k)))
    d.rounded_rectangle([78 * k, 78 * k, 178 * k, 178 * k], 14 * k, fill=lit)
    return im.resize((size, size), Image.LANCZOS)


def render(size, lit):
    return small(size, lit) if size in SMALL else large(size, lit)


if __name__ == "__main__":
    out = sys.argv[1]
    for name, lit in THEMES.items():
        imgs = [render(s, lit) for s in SIZES]
        imgs[-1].save(f"{out}/{name}.ico", sizes=[(s, s) for s in SIZES], append_images=imgs[:-1])
        if name == "Icon":
            imgs[-1].save(f"{out}/assets/logo-256.png")
