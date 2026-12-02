"""Turn video-extracted frames into a clean, transparent, loopable sprite sequence.
- cut out white background -> alpha 0
- crop to common content bbox (tight sprite)
- pick a stable segment, downsample to 16 or 24 frames
- export PNG sequence + GIF preview
"""
import glob
import math
import os
from collections import deque
from PIL import Image

BASE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(os.path.dirname(BASE), "generated-videos", "extracted")
OUT_SEQ = os.path.join(BASE, "sequences", "typing_video")


def cutout_white(im):
    """Flood-fill from borders through near-white pixels -> alpha 0.
    Character is enclosed by dark outlines so interior whites survive."""
    im = im.convert("RGB")
    w, h = im.size
    pix = im.load()
    visited = bytearray(w * h)
    bg = bytearray(w * h)
    q = deque()
    for x in range(w):
        q.append((x, 0)); q.append((x, h - 1))
    for y in range(h):
        q.append((0, y)); q.append((w - 1, y))
    while q:
        x, y = q.popleft()
        idx = y * w + x
        if visited[idx]:
            continue
        visited[idx] = 1
        r, g, b = pix[x, y]
        if not (min(r, g, b) >= 235):
            continue
        bg[idx] = 1
        if x > 0: q.append((x - 1, y))
        if x < w - 1: q.append((x + 1, y))
        if y > 0: q.append((x, y - 1))
        if y < h - 1: q.append((x, y + 1))
    out = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    op = out.load()
    for y in range(h):
        for x in range(w):
            r, g, b = pix[x, y]
            op[x, y] = (r, g, b, 0 if bg[y * w + x] else 255)
    return out


files = sorted(glob.glob(os.path.join(SRC, "frame_*.png")))
print("source frames:", len(files))

# Process all frames: cutout white
frames = [cutout_white(Image.open(f)) for f in files]

# Common crop bbox = union of all per-frame content bboxes
boxes = [f.getchannel("A").getbbox() for f in frames]
boxes = [b for b in boxes if b]
left = min(b[0] for b in boxes)
top = min(b[1] for b in boxes)
right = max(b[2] for b in boxes)
bottom = max(b[3] for b in boxes)
print("union bbox:", (left, top, right, bottom))
frames = [f.crop((left, top, right, bottom)) for f in frames]

# Downsample to 24 evenly spaced frames
N = 24
idx = [round(i * (len(frames) - 1) / (N - 1)) for i in range(N)]
frames = [frames[i] for i in idx]
print("selected frame indices:", idx)

os.makedirs(OUT_SEQ, exist_ok=True)
for i, f in enumerate(frames):
    f.save(os.path.join(OUT_SEQ, f"typing_video_{i:02d}.png"))

# GIF preview on white
gif_frames = []
for f in frames:
    bg = Image.new("RGBA", f.size, (255, 255, 255, 255))
    gif_frames.append(Image.alpha_composite(bg, f).convert("RGB"))
gif_path = os.path.join(BASE, "typing_video_sprite.gif")
gif_frames[0].save(gif_path, save_all=True, append_images=gif_frames[1:],
                   duration=85, loop=0)
print(f"saved {N} frames -> {OUT_SEQ}")
print("GIF ->", gif_path)
