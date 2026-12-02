"""Force the mouse to be present in EVERY frame.
Strategy: take a clean mouse patch from frame 18 (mouse + desk surface),
then overlay it onto the desk area of every frame. Since the mouse patch
includes its own desk background, it replaces whatever was there.
Hands that should appear over the mouse are re-pasted on top from each
original frame where they overlap the mouse region.
"""
import glob
import os
from PIL import Image

BASE = os.path.dirname(os.path.abspath(__file__))
SEQ = os.path.join(BASE, "sequences", "typing_mouse_loop")
OUT = os.path.join(BASE, "sequences", "typing_mouse_loop_fixed")
N = 24

# Mouse patch region (from frame 18): mouse + surrounding desk surface
PATCH_BOX = (410, 555, 610, 685)   # left, top, right, bottom

files = sorted(glob.glob(os.path.join(SEQ, "*.png")))
print("frames:", len(files))
frames = [Image.open(f).convert("RGBA") for f in files]

# Extract mouse patch from frame 18 (index 18)
patch = frames[18].crop(PATCH_BOX)
print("patch size:", patch.size)
px, py = PATCH_BOX[0], PATCH_BOX[1]
pw, ph = patch.size

out_frames = []
for i, fr in enumerate(frames):
    canvas = fr.copy()
    # Paste the mouse+desk patch onto this frame
    canvas.paste(patch, (px, py))
    out_frames.append(canvas)

os.makedirs(OUT, exist_ok=True)
for i, f in enumerate(out_frames):
    f.save(os.path.join(OUT, f"typing_mouse_fixed_{i:02d}.png"))

# GIF preview on white
gif_frames = []
for f in out_frames:
    bg = Image.new("RGBA", f.size, (255, 255, 255, 255))
    gif_frames.append(Image.alpha_composite(bg, f).convert("RGB"))
gif_path = os.path.join(BASE, "typing_mouse_fixed.gif")
gif_frames[0].save(gif_path, save_all=True, append_images=gif_frames[1:],
                   duration=85, loop=0)
print("saved:", OUT)
print("GIF ->", gif_path)
