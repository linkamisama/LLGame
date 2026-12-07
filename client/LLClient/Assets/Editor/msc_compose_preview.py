#!/usr/bin/env python3
"""Offline compose test; tune mx/my until silhouette is sane."""
import json
from pathlib import Path
from PIL import Image

RES = Path(r"d:/LLClient/LLClient/Assets/Resources/MSC/Character")
BOOK = Path(r"d:/LLClient/LLClient/Assets/Resources/MSC/Character/stand.json")


def crop(tex: Image.Image, p):
    uy = tex.height - p["y"] - p["h"]
    return tex.crop((p["x"], uy, p["x"] + p["w"], p["y"] + p["h"] if False else uy + p["h"]))


def compose(look_ids, maps=None):
    book = json.loads(BOOK.read_text(encoding="utf-8"))
    maps = maps or {}
    layers = []
    order = ["weapon", "hair", "body", "arm", "shoes", "pants", "mail", "mailArm", "face"]
    for iid in look_ids:
        entry = book.get(str(iid))
        if not entry:
            continue
        folder = entry["folder"]
        tex = Image.open(RES / folder / f"{iid:08d}.png").convert("RGBA")
        for p in entry["pieces"]:
            role = p["role"]
            piece = crop(tex, p)
            mx, my = maps.get((iid, role), (p.get("mx", 0), p.get("my", 0)))
            ox = p["px"] * p["w"]
            oy = p["py"] * p["h"]
            layers.append((order.index(role) if role in order else 99, mx, -my, piece, role))
    layers.sort(key=lambda t: t[0])
    w = h = 200
    canvas = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    base_x, base_y = w // 2, 20
    for _, mx, my, piece, role in layers:
        pw, ph = piece.size
        ox = piece.width * 0  # pivot applied via maps in json
        # paste with bottom-center anchor
        px = int(base_x + mx - pw * 0.5)
        py = int(base_y + my)
        canvas.alpha_composite(piece, (px, py))
        print(role, piece.size, "at", px, py)
    return canvas


if __name__ == "__main__":
    look = [2000, 1072001, 1060002, 1040002, 20100, 30030, 1302000]
    img = compose(look)
    out = Path(r"d:/LLClient/LLClient/Assets/Editor/_compose_test.png")
    img.save(out)
    print("saved", out)