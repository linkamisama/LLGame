"""Convert the breathing frame sequences into preview GIFs (white background for clarity)."""
import glob
import os
from PIL import Image

BASE = os.path.dirname(os.path.abspath(__file__))

for name in ["idle", "typing", "fishing"]:
    files = sorted(glob.glob(os.path.join(BASE, "sequences", name, "*.png")))
    frames = []
    for f in files:
        im = Image.open(f).convert("RGBA")
        # composite over white so the sticker art reads clearly
        bg = Image.new("RGBA", im.size, (255, 255, 255, 255))
        frames.append(Image.alpha_composite(bg, im).convert("RGB"))

    out = os.path.join(BASE, f"{name}_breathing.gif")
    frames[0].save(
        out,
        save_all=True,
        append_images=frames[1:],
        duration=125,   # 8 fps
        loop=0,
        disposal=2,
    )
    print(f"{name}: {len(frames)} frames -> {out}")
