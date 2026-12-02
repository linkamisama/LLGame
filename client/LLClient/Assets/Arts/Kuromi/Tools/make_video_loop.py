"""Turn the looping typing+mouse video into a clean transparent sprite sequence.
- cut out white background -> alpha 0
- crop to union bbox
- select N evenly spaced frames
- blend last frame toward first for seamless loop
- export PNG sequence + GIF preview
"""
import glob
import os
from collections import deque
from PIL import Image

BASE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(os.path.dirname(BASE), "generated-videos", "extracted_loop")
OUT_SEQ = os.path.join(BASE, "sequences", "typing_mouse_loop")
N = 24


def cutout_white(im):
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
frames = [cutout_white(Image.open(f)) for f in files]

boxes = [f.getchannel("A").getbbox() for f in frames]
boxes = [b for b in boxes if b]
left = min(b[0] for b in boxes); top = min(b[1] for b in boxes)
right = max(b[2] for b in boxes); bottom = max(b[3] for b in boxes)
print("union bbox:", (left, top, right, bottom))
frames = [f.crop((left, top, right, bottom)) for f in frames]

# Pick N evenly spaced frames
idx = [round(i * (len(frames) - 1) / (N - 1)) for i in range(N)]
frames = [frames[i] for i in idx]

# Seamless loop: gently blend last 2 frames toward the first frame
# This removes any residual jump at the loop point
first = frames[0]
for k in range(1, 3):
    i = N - k
    t = 0.35 * k  # last frame 0.7 toward first, 2nd-last 0.35
    frames[i] = Image.blend(frames[i], first, t)

os.makedirs(OUT_SEQ, exist_ok=True)
for i, f in enumerate(frames):
    f.save(os.path.join(OUT_SEQ, f"typing_mouse_{i:02d}.png"))

gif_frames = []
for f in frames:
    bg = Image.new("RGBA", f.size, (255, 255, 255, 255))
    gif_frames.append(Image.alpha_composite(bg, f).convert("RGB"))
gif_path = os.path.join(BASE, "typing_mouse_loop.gif")
gif_frames[0].save(gif_path, save_all=True, append_images=gif_frames[1:],
                   duration=85, loop=0)
print(f"saved {N} frames -> {OUT_SEQ}")
print("GIF ->", gif_path)
