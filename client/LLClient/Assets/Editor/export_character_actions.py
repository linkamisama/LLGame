#!/usr/bin/env python3
"""从 LLGame 的 Character SpriteSheet 导出全部纸娃娃动作帧。

输出：Assets/Resources/MSC/Character/actions.json

结构：
{
  "actions": { "stand1": {"frames": 3, "delays": [250,250,250]}, ... },
  "items": {
    "2000": {
      "folder": "Body",
      "actions": {
        "stand1": [ [piece...], [piece...], [piece...] ],
        ...
      }
    }
  }
}
"""
import argparse
import json
import os
import sys
from collections import defaultdict
from pathlib import Path
from export_map import WzJson

sys.path.insert(0, str(Path(__file__).resolve().parent))
import export_stand_frames as base  # noqa: E402

INFO = Path(r"d:/LLClient/LLClient/Assets/Resources/MSC/MakeCharInfo.json")
OUT = Path(r"d:/LLClient/LLClient/Assets/Resources/MSC/Character/actions.json")

FOLDER = {
    0: "Face",
    1: "Hair",
    2: "Coat",
    3: "Pants",
    4: "Shoes",
    5: "Weapon",
}

# 渲染器支持的部位。除基础层外，还导出原版纸娃娃的附加层：
# 头发的前后层/阴影、身体的手部叠层、衣服压过头发的手臂层。
ROLES = {
    "Body": {"body", "arm", "head", "hand", "lHand", "rHand", "armOverHair"},
    "Face": {"face"},
    "Hair": {"hair", "backHair", "backHairBelowCap", "hairOverHead", "hairShade"},
    "Coat": {"mail", "mailArm", "mailArmOverHair"},
    "Pants": {"pants"},
    "Shoes": {"shoes"},
    "Weapon": {"weapon", "weaponOverArm", "weaponOverBody", "weaponArmOverHair", "weaponOverGlove"},
}

SKIP_ACTIONS = {"info", "default", "backDefault", "back", "front"}
BODY_IDS = ((2000, "Body"), (12000, "Body"))

# 头部挂载 / 手部挂载的部位类型
HEAD_FOLDERS = ("Face", "Hair", "Cap", "Accessory")
HAND_FOLDERS = ("Weapon", "Glove", "Shield", "Ring")


def role_allowed(folder: str, role: str) -> bool:
    """ROLES 未列出的部位类型（帽子/披风/手套等）默认全部保留。"""
    roles = ROLES.get(folder)
    return roles is None or role in roles


def extra_items():
    """MSC_EXTRA_ITEMS="Cap:1000000,Cape:1100001" 追加非创建槽位的装备。"""
    raw = os.environ.get("MSC_EXTRA_ITEMS", "").strip()
    out = {}
    for chunk in raw.split(","):
        if ":" not in chunk:
            continue
        folder, _, iid = chunk.partition(":")
        out[int(iid)] = folder.strip()
    return out


def sort_frame_key(key: str):
    return tuple(int(p) for p in key.split("/") if p.isdigit())


def split_action_frame(name: str):
    parts = name.split("/")
    if len(parts) < 3 or parts[0] in SKIP_ACTIONS:
        return None
    if not parts[1].isdigit():
        return None
    action = parts[0]
    # ghost 动作有 action/1/0/body 这种多一层子帧
    if len(parts) >= 4 and parts[2].isdigit():
        frame = parts[1] + "/" + parts[2]
    else:
        frame = parts[1]
    role = parts[-1]
    if role.isdigit() and len(parts) >= 4:
        role = parts[-2]
    return action, frame, role


def frame_keys(folder: str, item_id: int):
    id8 = f"{item_id:08d}"
    asset = (
        base.ASSET_ROOT / f"{id8}.asset"
        if folder == "Body"
        else base.ASSET_ROOT / folder / f"{id8}.asset"
    )
    if not asset.is_file():
        return {}, {}
    from export_all_items import wearable_frames
    frames = wearable_frames(asset)
    by_action = defaultdict(set)
    default = {}
    for name in frames:
        parsed = split_action_frame(name)
        if parsed:
            action, frame, _role = parsed
            by_action[action].add(frame)
        if name == "default/face" and folder == "Face":
            default["face"] = name
        if name == "default/hair" and folder == "Hair":
            default["hair"] = name
    return ({a: sorted(keys, key=sort_frame_key) for a, keys in by_action.items()}, default)


def make_piece(folder: str, item_id: int, name: str, vals):
    # 攻击帧、指虎等的原点经常超出图块边界。合法性只取决于裁剪矩形。
    if not vals or min(vals[1:3]) < 0 or min(vals[3:5]) < 1:
        return None
    _z, x, y, w, h, px, py = vals
    vectors = base.vector_book(folder, item_id)
    ex, ey = (0, 0)
    if folder in ("Face", "Hair"):
        anchor = "brow"
        mx, my = vectors.get(name + "/map/brow", (0, 0))
        nx, ny = (0, 0)
    elif folder in ("Cap", "Accessory"):
        anchor = "brow"
        mx, my = vectors.get(name + "/map/brow", vectors.get(name + "/map/navel", (0, 0)))
        nx, ny = (0, 0)
    elif folder in HAND_FOLDERS:
        anchor = "hand"
        mx, my = vectors.get(name + "/map/hand", vectors.get(name + "/map/navel", (0, 0)))
        nx, ny = (0, 0)
    elif name.endswith("/head"):
        anchor = "neck"
        src = name
        if (src + "/map/neck") not in vectors:
            src = "back/head"
        mx, my = vectors.get(src + "/map/neck", (0, 0))
        nx, ny = vectors.get(src + "/map/brow", (0, 0))
        ex, ey = vectors.get(src + "/map/ear", (0, 0))
    else:
        anchor = "navel"
        mx, my = vectors.get(name + "/map/navel", (0, 0))
        nx, ny = (0, 0)
        ex, ey = (0, 0)
        if name.endswith("/body"):
            nx, ny = vectors.get(name + "/map/neck", (0, 0))
        elif name.endswith("/arm"):
            nx, ny = vectors.get(name + "/map/hand", (0, 0))
    piece = {
        "role": name.split("/")[-1] if not name.split("/")[-1].isdigit() else name.split("/")[-2],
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
    if name.endswith("/body") and name + "/map/hand" in vectors:
        piece["hx"], piece["hy"] = vectors[name + "/map/hand"]
    if folder == "Weapon" and name + "/map/navel" in vectors and name + "/map/hand" not in vectors:
        piece["anchor"] = "navel"
    if ex or ey:
        piece["ex"] = ex
        piece["ey"] = ey
    return piece


def repair_missing_anchors(frames):
    """某帧缺少 map/navel 等锚点向量时(导出为 0,0)，借用同动作最近帧同 role 的值。

    WZ 数据里个别帧只有贴图矩形没有 map 向量，若不修补，部件会落在父节点中心
    （表现为衣服离开身体）。只在值为 (0,0) 且邻帧有非零值时修补。
    """
    for i, pieces in enumerate(frames):
        for p in pieces:
            if p["mx"] or p["my"]:
                continue
            donor = None
            for step in range(1, len(frames)):
                for j in (i - step, i + step):
                    if not (0 <= j < len(frames)):
                        continue
                    donor = next((q for q in frames[j]
                                  if q["role"] == p["role"] and (q["mx"] or q["my"])), None)
                    if donor:
                        break
                if donor:
                    break
            if donor:
                p["mx"], p["my"] = donor["mx"], donor["my"]
                p["nx"], p["ny"] = donor["nx"], donor["ny"]


def item_action_frames(folder: str, item_id: int):
    id8 = f"{item_id:08d}"
    asset = (
        base.ASSET_ROOT / f"{id8}.asset"
        if folder == "Body"
        else base.ASSET_ROOT / folder / f"{id8}.asset"
    )
    if not asset.is_file():
        return {}
    raw = base.parse_asset(asset)
    out = defaultdict(lambda: defaultdict(dict))
    for name, vals in raw.items():
        parsed = split_action_frame(name)
        if not parsed:
            continue
        action, frame, role = parsed
        if not role_allowed(folder, role):
            continue
        piece = make_piece(folder, item_id, name, vals)
        if piece:
            out[action][frame][role] = piece
    return out


def load_item_ids():
    info = json.loads(INFO.read_text(encoding="utf-8"))
    items = {}
    for body_id in (2000, 12000):
        items[body_id] = "Body"
    for gender in ("CharMale", "CharFemale"):
        table = info.get(gender, {})
        for slot, options in table.items():
            folder = FOLDER[int(slot)]
            for item_id in options.values():
                items[int(item_id)] = folder
    return items


def delay_for(action: str):
    if action in ("stand1", "stand2"):
        return 250
    if action in ("walk1", "walk2"):
        return 120
    if action in ("shoot1", "shoot2", "shootF",
                  "stabO1", "stabO2", "stabOF",
                  "stabT1", "stabT2", "stabTF",
                  "swingO1", "swingO2", "swingO3", "swingOF",
                  "swingP1", "swingP2", "swingPF",
                  "swingT1", "swingT2", "swingT3", "swingTF"):
        return 100
    if action.startswith("ghost"):
        return 180
    return 160


def resolve_attachments(folder, item_id, raw):
    """同图、同原点的引用可复用挂点，保留明确写为 (0,0) 的向量。"""
    root = base.WZ_ROOT if folder == "Body" else base.WZ_ROOT / folder
    path = root / f"{item_id:08d}.wzjson"
    if not path.exists():
        return {}
    props = {p: v for p, _, v in WzJson(path).nodes()}
    maps = defaultdict(dict)
    for key, value in props.items():
        if "/map/" in key and isinstance(value, tuple):
            name, anchor = key.rsplit("/map/", 1)
            maps[name][anchor] = tuple(map(int, value))
    donors = {}
    for name, frame in raw.items():
        if name in maps:
            donors.setdefault((frame, name.split("/")[-1]), name)
    vectors = base.vector_book(folder, item_id)
    layers = {}
    for name, frame in raw.items():
        source = name if name in maps else donors.get((frame, name.split("/")[-1]), name)
        for anchor, value in maps.get(source, {}).items():
            vectors[name + "/map/" + anchor] = value
        layer = props.get(name + "/z") or props.get(source + "/z")
        if isinstance(layer, str):
            layers[name] = layer
    return layers


def main():
    global INFO, OUT
    parser = argparse.ArgumentParser(description="导出 LLGame 纸娃娃全部动作")
    parser.add_argument("--llgame", default=r"d:/LLClient/LLGame",
                        help="LLGame 导出目录（包含 Extracted/Assets/WzAssets）")
    parser.add_argument("--client", default=r"d:/LLClient/LLClient",
                        help="LLClient Unity 工程目录")
    args = parser.parse_args()

    llgame = Path(args.llgame)
    client = Path(args.client)
    base.ASSET_ROOT = llgame / "Extracted/Assets/WzAssets/SpriteSheet/CN/Character"
    base.WZ_ROOT = llgame / "Extracted/Assets/WzAssets/Json/Character"
    INFO = client / "Assets/Resources/MSC/MakeCharInfo.json"
    OUT = client / "Assets/Resources/MSC/Character/actions.json"

    items = load_item_ids()
    # 保留职业试穿和技能预览使用的代表装备。
    if OUT.exists():
        for key, value in json.loads(OUT.read_text(encoding="utf-8-sig"))["items"].items():
            items.setdefault(int(key), value["folder"])
    items.update(extra_items())
    body = {n: v for n, _, v in WzJson(base.WZ_ROOT / "00002000.wzjson").nodes()}
    alias_path = OUT.with_name("action_aliases.json")
    alias_book = json.loads(alias_path.read_text(encoding="utf-8-sig")) if alias_path.exists() else {"aliases": {}}
    aliases = {}
    for path, value in body.items():
        parts = path.split("/")
        if len(parts) != 3 or parts[2] != "action" or not parts[1].isdigit() or not value:
            continue
        action, index = parts[:2]
        prefix = action + "/" + index + "/"
        dx, dy = body.get(prefix + "move") or (0, 0)
        frame = dict(action=value, frame=body.get(prefix+"frame", 0), delay=body.get(prefix+"delay", 0),
                     dx=int(dx), dy=int(dy), rotate=body.get(prefix+"rotate", 0), flip=body.get(prefix+"flip", 0))
        aliases.setdefault(action, {})[int(index)] = frame
    alias_book["aliases"].update({a: [seq[k] for k in sorted(seq)] for a,seq in aliases.items()})
    alias_path.write_text(json.dumps(alias_book, ensure_ascii=False, separators=(",",":")), encoding="utf8")

    # 用男性身体 2000 的动作帧作为主时间轴；女性 12000 缺的动作保留，
    # 渲染时回退到 stand1，不会报错。
    body_keys, _ = frame_keys("Body", 2000)
    body_keys_f, _ = frame_keys("Body", 12000)
    for action, keys in body_keys_f.items():
        body_keys.setdefault(action, keys)

    action_meta = {}
    for action, keys in body_keys.items():
        keys = sorted(set(keys), key=sort_frame_key)
        action_meta[action] = {
            "frames": len(keys),
            "delays": [abs(body.get(f"{action}/{key}/delay") or delay_for(action)) for key in keys],
            "keys": keys,
        }

    out_items = {}
    for item_id, folder in items.items():
        id8 = f"{item_id:08d}"
        asset = (
            base.ASSET_ROOT / f"{id8}.asset"
            if folder == "Body"
            else base.ASSET_ROOT / folder / f"{id8}.asset"
        )
        if not asset.is_file():
            continue

        from export_all_items import wearable_frames
        raw = wearable_frames(asset)
        layers = resolve_attachments(folder, item_id, raw)
        default_pieces = {}
        if folder == "Face":
            vals = raw.get("default/face")
            if vals:
                p = make_piece(folder, item_id, "default/face", vals)
                if p:
                    default_pieces["face"] = p
        if folder == "Hair":
            vals = raw.get("default/hair")
            if vals:
                p = make_piece(folder, item_id, "default/hair", vals)
                if p:
                    default_pieces["hair"] = p

        # 收集这个 item 所有动作/帧的部件
        by_action = defaultdict(lambda: defaultdict(dict))
        for name, vals in raw.items():
            parsed = split_action_frame(name)
            if not parsed:
                continue
            action, frame, role = parsed
            if role not in ROLES[folder]:
                continue
            piece = make_piece(folder, item_id, name, vals)
            if piece:
                if name in layers:
                    piece["layer"] = layers[name]
                by_action[action][frame][role] = piece

        item_actions = {}
        for action, meta in action_meta.items():
            keys = meta["keys"]
            existing = by_action.get(action, {})
            existing_keys = sorted(existing.keys(), key=sort_frame_key)
            frames = []
            for key in keys:
                pieces = existing.get(key)
                if not pieces and existing_keys:
                    # 该帧没有这个部位：先用同一动作里最近的前一帧，再找后一帧。
                    prev = None
                    nxt = None
                    target = sort_frame_key(key)
                    for ek in existing_keys:
                        if sort_frame_key(ek) <= target:
                            prev = ek
                        elif nxt is None:
                            nxt = ek
                    pieces = existing.get(prev) or existing.get(nxt)
                if not pieces:
                    pieces = default_pieces
                if not pieces and action != "stand1" and "stand1" in by_action:
                    pieces = by_action["stand1"].get("0", {})
                frames.append(list(pieces.values()) if pieces else [])
            if any(frames):
                item_actions[action] = frames

        if item_actions:
            out_items[str(item_id)] = {"folder": folder, "actions": item_actions}

    data = {
        "source": "LLGame Extracted/Assets/WzAssets/SpriteSheet/CN/Character",
        "actionCount": len(action_meta),
        "actions": {
            a: {"frames": m["frames"], "delays": m["delays"]}
            for a, m in sorted(action_meta.items())
        },
        "items": out_items,
    }
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(json.dumps(data, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    print("actions", len(action_meta), "items", len(out_items), "->", OUT)
    print("action list:", ", ".join(sorted(action_meta)))


if __name__ == "__main__":
    main()
