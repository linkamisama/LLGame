"""Generate 8-frame seamless breathing animation sprites from static PNGs.
Uses squash-and-stretch anchored at the character's bottom center.
No external dependencies beyond Pillow.
"""
import math
import os
from PIL import Image, ImageDraw

BASE = os.path.dirname(os.path.abspath(__file__))
SEQ_DIR = os.path.join(BASE, "sequences")
SHEET_DIR = os.path.join(BASE, "sheets")
os.makedirs(SEQ_DIR, exist_ok=True)
os.makedirs(SHEET_DIR, exist_ok=True)

FRAMES = 8
# (source file, subfolder name, vertical scale amplitude, vertical move amplitude in px)
ANIMS = [
    ("kuromi_idle.png",    "idle",    0.016, 3),
    ("kuromi_typing.png",  "typing",  0.010, 2),
    ("kuromi_fishing.png", "fishing", 0.010, 2),
]


def make_frames(src, scale_amp, move_amp):
    im = Image.open(os.path.join(BASE, src)).convert("RGBA")
    w, h = im.size

    # Anchor = bottom center of the non-transparent content
    bbox = im.getchannel("A").getbbox()
    ax = (bbox[0] + bbox[2]) / 2.0
    ay = bbox[3]

    frames = []
    for i in range(FRAMES):
        phase = 2.0 * math.pi * i / FRAMES
        s = math.sin(phase)                       # -1 .. +1
        sy = 1.0 + scale_amp * s                  # vertical stretch on inhale
        sx = 1.0 - scale_amp * 0.45 * s           # squash/stretch counter-scale
        dy = -move_amp * s                        # float up on inhale

        nw = max(1, int(round(w * sx)))
        nh = max(1, int(round(h * sy)))
        scaled = im.resize((nw, nh), Image.LANCZOS)

        # Keep the anchor point fixed; paste onto same-size transparent canvas
        paste_x = int(round(ax - ax / w * nw))
        paste_y = int(round((ay + dy) - ay / h * nh))
        frame = Image.new("RGBA", (w, h), (0, 0, 0, 0))
        frame.paste(scaled, (paste_x, paste_y), scaled)
        frames.append(frame)
    return frames


def save_sequence(frames, name):
    d = os.path.join(SEQ_DIR, name)
    os.makedirs(d, exist_ok=True)
    for i, f in enumerate(frames):
        f.save(os.path.join(d, f"{name}_{i:02d}.png"))


def save_sheet(frames, name):
    w, h = frames[0].size
    sheet = Image.new("RGBA", (w * FRAMES, h), (0, 0, 0, 0))
    for i, f in enumerate(frames):
        sheet.paste(f, (i * w, 0), f)
    sheet.save(os.path.join(SHEET_DIR, f"{name}_sheet.png"))
    # also a contact sheet scaled down for quick preview
    thumb_w = 260
    thumb_h = int(h * thumb_w / w)
    prev = Image.new("RGB", (thumb_w * FRAMES, thumb_h + 24), (245, 245, 245))
    d = ImageDraw.Draw(prev)
    for i, f in enumerate(frames):
        t = f.convert("RGB").resize((thumb_w, thumb_h), Image.LANCZOS)
        prev.paste(t, (i * thumb_w, 24))
        d.text((i * thumb_w + 6, 5), f"frame {i:02d}", fill=(60, 60, 60))
    prev.save(os.path.join(SHEET_DIR, f"{name}_preview.png"))


for src, name, sa, ma in ANIMS:
    frames = make_frames(src, sa, ma)
    save_sequence(frames, name)
    save_sheet(frames, name)
    print(f"{name}: {FRAMES} frames -> sequences/{name}/ , sheets/{name}_sheet.png")
