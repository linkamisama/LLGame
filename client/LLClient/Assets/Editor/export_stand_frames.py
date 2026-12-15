#!/usr/bin/env python3
"""Crop stand1 frame rects from MSC spritesheet .asset files into stand.json."""
import json
import os
import struct
from pathlib import Path

ASSET_ROOT = Path(r"d:/LLClient/LLGame/Extracted/Assets/WzAssets/SpriteSheet/CN/Character")
INFO = Path(r"d:/LLClient/LLClient/Assets/Resources/MSC/MakeCharInfo.json")
OUT = Path(r"d:/LLClient/LLClient/Assets/Resources/MSC/Character/stand.json")

FOLDER = {
    0: "Face",
    1: "Hair",
    2: "Coat",
    3: "Pants",
    4: "Shoes",
    5: "Weapon",
}

WZ_ROOT = Path(r"d:/LLClient/LLGame/Extracted/Assets/WzAssets/Json/Character")
_VECTORS = {}

WANT = {
    "Body": ["stand1/0/body", "stand1/0/arm", "stand1/0/head", "back/head", "front/head",
             "stand1/0/hand", "stand1/0/lHand", "stand1/0/rHand", "stand1/0/armOverHair"],
    "Face": ["default/face"],
    "Hair": ["stand1/0/hair", "default/hair", "stand1/0/backHair", "stand1/0/backHairBelowCap",
             "stand1/0/hairOverHead", "stand1/0/hairShade"],
    "Coat": ["stand1/0/mail", "stand1/0/mailArm", "stand1/0/mailArmOverHair"],
    "Pants": ["stand1/0/pants"],
    "Shoes": ["stand1/0/shoes"],
    "Weapon": ["stand1/0/weapon"],
}


def is_name(raw: bytes) -> bool:
    if not raw or len(raw) > 90:
        return False
    if not all(32 <= c < 127 for c in raw):
        return False
    text = raw.decode()
    return "/" in text or text.startswith("default") or text.startswith("info")


def parse_asset(path: Path):
    data = path.read_bytes()

    def is_str(p: int) -> bool:
        if p + 4 > len(data):
            return False
        n = struct.unpack_from("<i", data, p)[0]
        if n < 3 or p + 4 + n > len(data):
            return False
        return is_name(data[p + 4 : p + 4 + n])

    start = None
    for key in (b"backDefault/", b"back/head", b"default/", b"alert/0/", b"stand1/0/", b"info/icon", b"stabO2/"):
        i = data.find(key)
        if i > 4 and (start is None or i - 4 < start):
            start = i - 4
    if start is None:
        return {}

    rects = []
    found = {}
    pos = start
    while pos + 8 < len(data):
        if not is_str(pos):
            break
        n = struct.unpack_from("<i", data, pos)[0]
        name = data[pos + 4 : pos + 4 + n].decode()
        pos = pos + 4 + n
        while pos % 4:
            pos += 1
        if is_str(pos + 4):
            idx = struct.unpack_from("<i", data, pos)[0]
            if 0 <= idx < len(rects):
                found[name] = rects[idx]
            pos += 4
        elif is_str(pos + 28):
            vals = struct.unpack_from("<7f", data, pos)
            rects.append(vals)
            found[name] = vals
            pos += 28
        elif is_str(pos + 32):
            vals = struct.unpack_from("<7f", data, pos)
            rects.append(vals)
            found[name] = vals
            pos += 32
        else:
            break
    return found


def _field(raw: bytes, off: int) -> int:
    # MonoBehaviour 字段从名字结束后开始，与 dump 里 0x18 起的 int 一一对应。
    return struct.unpack_from("<i", raw, 44 + (off - 0x18))[0]


def vector_book(folder: str, item_id: int):
    key = (folder, item_id)
    if key in _VECTORS:
        return _VECTORS[key]
    id8 = f"{item_id:08d}"
    path = WZ_ROOT / f"{id8}.wzjson" if folder == "Body" else WZ_ROOT / folder / f"{id8}.wzjson"
    book = {}
    if not path.is_file():
        _VECTORS[key] = book
        return book
    raw = path.read_bytes()
    wz = raw.find(b"WZJS")
    if wz < 0:
        _VECTORS[key] = book
        return book
    blob = raw[wz:]
    pool, table, end, val, nvec = (
        _field(raw, 0x8C),
        _field(raw, 0x90),
        _field(raw, 0x98),
        _field(raw, 0x48),
        _field(raw, 0x54),
    )
    if not (0 <= pool < table < len(blob) and nvec > 0):
        _VECTORS[key] = book
        return book
    count = max(0, (end - table) // 4)
    offs = [struct.unpack_from("<i", blob, table + i * 4)[0] for i in range(count + 1)]

    def text(i: int) -> str:
        if not 0 <= i < count:
            return ""
        a, c = offs[i], offs[i + 1]
        if a < 0 or c < a or pool + c > len(blob):
            return ""
        return blob[pool + a : pool + c].decode("latin1", errors="replace")

    cursor = 0
    for i in range(count):
        name = text(i)
        leaf = name.endswith("/origin") or name.endswith("/move") or (
            "/map/" in name and not name.endswith("/map")
        )
        if not leaf:
            continue
        if cursor >= nvec or val + cursor * 8 + 8 > len(blob):
            break
        x, y = struct.unpack_from("<ff", blob, val + cursor * 8)
        book[name] = (int(round(x)), int(round(y)))
        cursor += 1
    _VECTORS[key] = book
    return book


def sane(vals):
    if not vals:
        return False
    _z, x, y, w, h, px, py = vals
    return 0 <= x < 4096 and 0 <= y < 4096 and 1 <= w <= 512 and 1 <= h <= 512 and -0.5 <= px <= 2 and -2 <= py <= 2


def pieces_for(folder: str, item_id: int):
    id8 = f"{item_id:08d}"
    if folder == "Body":
        asset = ASSET_ROOT / f"{id8}.asset"
    else:
        asset = ASSET_ROOT / folder / f"{id8}.asset"
    if not asset.is_file():
        return []
    frames = parse_asset(asset)
    pieces = []
    seen_roles = set()
    wanted = WANT.get(folder)
    if wanted is None:
        # 未在 WANT 中登记的部位类型（帽子/披风/手套等）：取 stand1 与默认帧的全部部件。
        wanted = [n for n in frames if n.startswith("stand1/0/") or n.startswith("default/")]
    for name in wanted:
        role = name.split("/")[-1]
        if role in seen_roles:
            continue
        vals = frames.get(name)
        if not sane(vals):
            continue
        seen_roles.add(role)
        _z, x, y, w, h, px, py = vals
        vectors = vector_book(folder, item_id)
        nx, ny = (0, 0)
        ex, ey = (0, 0)
        if folder in ("Face", "Hair"):
            anchor = "brow"
            mx, my = vectors.get(name + "/map/brow", (0, 0))
        elif folder in ("Cap", "Accessory"):
            anchor = "brow"
            mx, my = vectors.get(name + "/map/brow", vectors.get(name + "/map/navel", (0, 0)))
        elif folder in ("Weapon", "Glove", "Shield", "Ring"):
            anchor = "hand"
            mx, my = vectors.get(name + "/map/hand", vectors.get(name + "/map/navel", (0, 0)))
        elif role == "head":
            anchor = "neck"
            # 头部用 map/neck 对齐身体 neck，map/brow 对齐脸/发型，map/ear 对齐耳饰。
            src = name if (name + "/map/neck") in vectors else "back/head"
            mx, my = vectors.get(src + "/map/neck", (0, 0))
            nx, ny = vectors.get(src + "/map/brow", (0, 0))
            ex, ey = vectors.get(src + "/map/ear", (0, 0))
        else:
            anchor = "navel"
            mx, my = vectors.get(name + "/map/navel", (0, 0))
            nx, ny = (0, 0)
            if role == "body":
                nx, ny = vectors.get(name + "/map/neck", (0, 0))
            elif role == "arm":
                nx, ny = vectors.get(name + "/map/hand", (0, 0))
        piece = {
            "role": role,
            "anchor": anchor,
            "x": round(x, 3),
            "y": round(y, 3),
            "w": round(w, 3),
            "h": round(h, 3),
            "px": round(px, 4),
            "py": round(py, 4),
            "mx": mx,
            "my": my,
            "nx": nx,
            "ny": ny,
        }
        if ex or ey:
            piece["ex"] = ex
            piece["ey"] = ey
        pieces.append(piece)
    return pieces


def main():
    info = json.loads(INFO.read_text(encoding="utf-8"))
    book = {}
    for body_id, folder in ((2000, "Body"), (12000, "Body")):
        parts = pieces_for("Body", body_id)
        if parts:
            book[str(body_id)] = {"folder": folder, "pieces": parts}
    for gender in ("CharMale", "CharFemale"):
        table = info.get(gender, {})
        for slot, options in table.items():
            folder = FOLDER[int(slot)]
            for item_id in options.values():
                key = str(int(item_id))
                if key in book:
                    continue
                parts = pieces_for(folder, int(item_id))
                if parts:
                    book[key] = {"folder": folder, "pieces": parts}
    # 追加非创建槽位的装备：MSC_EXTRA_ITEMS="Cap:1000000,Cape:1100001"
    for chunk in os.environ.get("MSC_EXTRA_ITEMS", "").strip().split(","):
        if ":" not in chunk:
            continue
        folder, _, iid = chunk.partition(":")
        folder = folder.strip()
        key = str(int(iid))
        if key in book:
            continue
        parts = pieces_for(folder, int(iid))
        if parts:
            book[key] = {"folder": folder, "pieces": parts}
    OUT.write_text(json.dumps(book, ensure_ascii=False, indent=2), encoding="utf-8")
    print("items", len(book), "->", OUT)


if __name__ == "__main__":
    main()
