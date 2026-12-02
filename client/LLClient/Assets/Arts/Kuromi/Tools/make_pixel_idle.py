"""Convert the AI-generated pixel-style Kuromi into a clean true pixel-art sprite.
- downsample 1024 -> 32x32 (box filter)
- quantize colors to a small palette (black / dark gray / white / pink shades)
- black background -> transparent alpha
- remove bottom-right watermark
- save native 32x32 + nearest-neighbor upscaled preview
"""
import os
from PIL import Image

BASE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(os.path.dirname(BASE), "generated-images",
                   "Pixel_art_character_sprite_of__2026-12-01T04-17-18.png")
NATIVE = 32

im = Image.open(SRC).convert("RGB")
small = im.resize((NATIVE, NATIVE), Image.BOX)

# Palette: transparent bg, dark outline, dark gray, white, pink, light pink
PALETTE = [
    (0, 0, 0),        # will become transparent
    (55, 55, 55),     # dark gray shading
    (255, 255, 255),  # white
    (255, 130, 190),  # pink
    (255, 190, 220),  # light pink
]


def nearest_color(px):
    best, bd = PALETTE[0], 1e9
    for c in PALETTE:
        d = sum((a - b) ** 2 for a, b in zip(px, c))
        if d < bd:
            bd, best = d, c
    return best


sp = small.load()
out = Image.new("RGBA", (NATIVE, NATIVE), (0, 0, 0, 0))
op = out.load()
for y in range(NATIVE):
    for x in range(NATIVE):
        r, g, b = nearest_color(sp[x, y])
        # remove bottom-right watermark region
        if x >= 26 and y >= 29:
            continue
        if (r, g, b) == (0, 0, 0):
            continue  # transparent background
        op[x, y] = (r, g, b, 255)

native_path = os.path.join(BASE, "kuromi_pixel_idle_32.png")
out.save(native_path)
big = out.resize((NATIVE * 20, NATIVE * 20), Image.NEAREST)
big_path = os.path.join(BASE, "kuromi_pixel_idle_preview.png")
big.save(big_path)
print("saved:", native_path, out.size)
print("saved:", big_path, big.size)
