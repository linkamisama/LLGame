"""Smooth typing animation from the 4 NEW exaggerated key poses.
Cross-fade inbetweens over clear arm displacement = clean motion, no ghosting.
"""
import os
from collections import deque
from PIL import Image

BASE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(os.path.dirname(BASE), "generated-images")
KEY_FILES = [
    "Same_cute_Kuromi_character__sa_2026-12-01T04-14-03.png",  # both arms up
    "Same_cute_Kuromi_character__sa_2026-12-01T04-14-14.png",  # left down, right up
    "Same_cute_Kuromi_character__sa_2026-12-01T04-14-25.png",  # both down
    "Same_cute_Kuromi_character__sa_2026-12-01T04-14-38.png",  # right down, left up
]
SUB = 4          # inbetweens per step -> 16 frames
GIF_MS = 85      # ~12fps
OUT_SEQ = os.path.join(BASE, "sequences", "typing_action_v2")


def cutout(im):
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
# loop: 0(both up) -> 1(left down) -> 2(both down) -> 3(right down) -> back to 0
cycle = keys  # direct 4-stroke cycle

frames = []
for i in range(len(cycle)):
    start = cycle[i]
    end = cycle[(i + 1) % len(cycle)]
    for j in range(SUB):
        frames.append(Image.blend(start, end, j / SUB))

os.makedirs(OUT_SEQ, exist_ok=True)
for i, f in enumerate(frames):
    f.save(os.path.join(OUT_SEQ, f"typing_action_v2_{i:02d}.png"))

gif_frames = []
for f in frames:
    bg = Image.new("RGBA", f.size, (255, 255, 255, 255))
    gif_frames.append(Image.alpha_composite(bg, f).convert("RGB"))
gif_path = os.path.join(BASE, "typing_action_v2_smooth.gif")
gif_frames[0].save(gif_path, save_all=True, append_images=gif_frames[1:],
                   duration=GIF_MS, loop=0)

print(f"{len(frames)} frames -> {OUT_SEQ}")
print(f"GIF -> {gif_path} ({GIF_MS}ms/frame)")
