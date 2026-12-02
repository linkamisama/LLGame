"""Turn the 4 AI key poses into a smooth looping typing animation.
- cut out white background -> real alpha
- ping-pong cycle with inbetween frames (linear blend)
- export 18-frame PNG sequence + white-background GIF preview
"""
import os
from collections import deque
from PIL import Image

BASE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(os.path.dirname(BASE), "generated-images")
KEY_FILES = [
    "Using_the_EXACT_same_character_2026-12-01T03-58-48.png",
    "Using_the_EXACT_same_character_2026-12-01T03-59-03.png",
    "Using_the_EXACT_same_character_2026-12-01T03-59-16.png",
    "Using_the_EXACT_same_character_2026-12-01T03-59-31.png",
]
SUB = 3          # inbetweens per key-pose step (18 frames total)
GIF_MS = 85      # ~12 fps
OUT_SEQ = os.path.join(BASE, "sequences", "typing_action")


def cutout(im):
    """Flood-fill from borders through light neutral pixels -> alpha 0."""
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
        if not (max(r, g, b) - min(r, g, b) <= 14 and (r + g + b) / 3 >= 200):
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


keys = [cutout(Image.open(os.path.join(SRC, f))) for f in KEY_FILES]
# ping-pong loop: 0 -> 1 -> 2 -> 3 -> 2 -> 1 -> (back to 0)
cycle = [keys[0], keys[1], keys[2], keys[3], keys[2], keys[1]]

frames = []
for i in range(len(cycle)):
    start = cycle[i]
    end = cycle[(i + 1) % len(cycle)]
    for j in range(SUB):
        frames.append(Image.blend(start, end, j / SUB))

os.makedirs(OUT_SEQ, exist_ok=True)
for i, f in enumerate(frames):
    f.save(os.path.join(OUT_SEQ, f"typing_action_{i:02d}.png"))

# GIF preview on white
gif_frames = []
for f in frames:
    bg = Image.new("RGBA", f.size, (255, 255, 255, 255))
    gif_frames.append(Image.alpha_composite(bg, f).convert("RGB"))
gif_path = os.path.join(BASE, "typing_action_smooth.gif")
gif_frames[0].save(gif_path, save_all=True, append_images=gif_frames[1:],
                   duration=GIF_MS, loop=0)

print(f"{len(frames)} frames -> {OUT_SEQ}")
print(f"GIF -> {gif_path} ({GIF_MS}ms/frame)")
