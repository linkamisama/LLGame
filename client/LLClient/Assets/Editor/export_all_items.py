#!/usr/bin/env python3
"""导出「全部装备」的纸娃娃数据（换装/背包用）。

和 export_character_actions.py 的区别：
  - 那个只导 MakeCharInfo 里创建角色能用到的 43 件，全部塞进 actions.json；
  - 这个把每件装备单独写一个 Resources/MSC/Character/item/<id>.json，
    运行时按需加载（CharacterActionBook 会懒加载），不会把几十 MB 一次性读进内存。

每个 json 只存这件装备「真实存在」的动作帧（不做帧数展开），
缺帧由渲染器回退（frame → 该动作第 0 帧 → stand1），和展开后的效果一致。

用法（在 Assets/Editor 下）：
    python export_all_items.py                       # 全部槽位
    python export_all_items.py --folders Weapon,Cap  # 只导某几个槽位
    python export_all_items.py --skip-png            # 只补 json，不复制图集
"""
import argparse
import json
import shutil
import struct
import sys
from collections import defaultdict
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import export_character_actions as ec  # noqa: E402

# 槽位 → 图集目录（Body 特殊：直接放在 Character 根下）
FOLDERS = ("Body", "Face", "Hair", "Cap", "Coat", "Longcoat", "Pants",
           "Shoes", "Glove", "Shield", "Cape", "Ring", "Accessory", "Weapon")


def item_ids(folder: str):
    """枚举某个槽位下所有有图集的装备 id。"""
    if folder == "Body":
        base_dir = ec.base.ASSET_ROOT
        files = list(base_dir.glob("*.asset"))
    else:
        base_dir = ec.base.ASSET_ROOT / folder
        files = list(base_dir.glob("*.asset")) if base_dir.is_dir() else []
    ids = []
    for f in files:
        stem = f.stem
        if not stem.isdigit():
            continue
        ids.append(int(stem))
    return sorted(set(ids))


def wearable_frames(path):
    """读取图块、同图块引用和带独立 pivot 的引用三个计数表。"""
    data = path.read_bytes()
    def number():
        nonlocal pos
        value, = struct.unpack_from("<I", data, pos)
        pos += 4
        return value

    # 名字、资源路径和分页 GUID 使头部长度可变。第一条必须是帧路径。
    for pos in range(80, min(len(data) - 8, 1024), 4):
        count, size = struct.unpack_from("<II", data, pos)
        if 0 < count < 10000 and 0 < size < 128 and ec.base.is_name(data[pos+8:pos+8+size]):
            break
    else:
        return ec.base.parse_asset(path)
    rects, result = [], {}
    for table in range(3):
        for _ in range(number()):
            size = number()
            name = data[pos:pos+size].decode("utf8")
            pos = (pos + size + 3) & ~3
            if table == 0:
                frame = struct.unpack_from("<7f", data, pos)
                rects.append(frame)
                pos += 28
            else:
                frame = rects[number()]
                if table == 2:
                    frame = frame[:5] + struct.unpack_from("<2f", data, pos)
                    pos += 8
            result[name] = frame
    return result


def build_item(folder: str, item_id: int):
    """返回 {"folder":..., "actions": {action: [ [piece...], ... ]}}，只含真实帧。"""
    id8 = f"{item_id:08d}"
    asset = (ec.base.ASSET_ROOT / f"{id8}.asset"
             if folder == "Body" else ec.base.ASSET_ROOT / folder / f"{id8}.asset")
    if not asset.is_file():
        return None
    raw = wearable_frames(asset) if folder in ("Cap", "Glove", "Accessory", "Weapon") else ec.base.parse_asset(asset)

    # 同一图块常被多个动作引用，WZ 只在原始路径保存挂点。
    vectors = ec.base.vector_book(folder, item_id)
    anchors = {}
    if folder in ("Cap", "Accessory", "Glove"):
        for path, rect in raw.items():
            for key in ("brow", "ear", "navel", "hand", "handMove"):
                point = vectors.get(path + "/map/" + key)
                if point is not None:
                    anchors.setdefault(rect, (key, point))
                    anchors[path] = (key, point)
                    break
    by_action = defaultdict(lambda: defaultdict(dict))
    for name, vals in raw.items():
        # 静态面饰仅提供 default/default，没有编号帧。
        parsed = (("stand1", "0", "default") if folder == "Accessory" and name == "default/default"
                  else ec.split_action_frame(name))
        if not parsed:
            continue
        action, frame, role = parsed
        if not ec.role_allowed(folder, role):
            continue
        piece = ec.make_piece(folder, item_id, name, vals)
        if piece and folder in ("Cap", "Accessory", "Glove"):
            joint = anchors.get(name, anchors.get(vals))
            if not joint and folder != "Glove":
                base = "backDefault" if action in ("ladder", "rope") else "default"
                joint = anchors.get(base + "/" + role, anchors.get(base + "/default"))
            if joint:
                key, point = joint
                if key == "handMove":
                    # alert 的左手和手套共用 handMove，以左手原点为基准。
                    hand = ec.base.vector_book("Body", 2000).get(action + "/" + frame + "/lHand/map/handMove", point)
                    point = (point[0] - hand[0], point[1] - hand[1])
                    key = "navel"
                piece.update(anchor=key, mx=point[0], my=point[1])
            elif folder == "Glove":
                piece["anchor"] = "navel"
        if piece:
            by_action[action][frame][role] = piece

    actions = {}
    for action, frames in by_action.items():
        keys = sorted(frames.keys(), key=ec.sort_frame_key)
        expanded = [list(frames[k].values()) for k in keys]
        if folder not in ("Cap", "Accessory", "Glove"):
            ec.repair_missing_anchors(expanded)
        if any(expanded):
            actions[action] = expanded
    if not actions:
        return None
    return {"folder": folder, "actions": actions}


def main():
    ap = argparse.ArgumentParser(description="导出全部装备的纸娃娃数据")
    ap.add_argument("--llgame", default=r"d:/LLClient/LLGame")
    ap.add_argument("--client", default=r"d:/LLClient/LLClient")
    ap.add_argument("--folders", default="", help="只导这些槽位，逗号分隔")
    ap.add_argument("--skip-png", action="store_true", help="只写 json，不复制图集")
    ap.add_argument("--limit", type=int, default=0, help="每个槽位最多导几件（调试用）")
    args = ap.parse_args()

    llgame = Path(args.llgame)
    client = Path(args.client)
    ec.base.ASSET_ROOT = llgame / "Extracted/Assets/WzAssets/SpriteSheet/CN/Character"
    ec.base.WZ_ROOT = llgame / "Extracted/Assets/WzAssets/Json/Character"

    out_json_dir = client / "Assets/Resources/MSC/Character/item"
    out_img_root = client / "Assets/Resources/MSC/Character"
    out_json_dir.mkdir(parents=True, exist_ok=True)

    folders = [f.strip() for f in args.folders.split(",") if f.strip()] or list(FOLDERS)

    total_json = total_png = 0
    total_items = 0
    bytes_json = bytes_png = 0

    for folder in folders:
        if folder not in FOLDERS:
            print(f"跳过未知槽位 {folder}")
            continue
        ids = item_ids(folder)
        if args.limit:
            ids = ids[:args.limit]
        folder_count = 0
        for item_id in ids:
            data = build_item(folder, item_id)
            if not data:
                continue
            payload = json.dumps(data, ensure_ascii=False, separators=(",", ":"))
            path = out_json_dir / f"{item_id}.json"
            path.write_text(payload, encoding="utf-8")
            bytes_json += len(payload)
            total_json += 1
            folder_count += 1

            if args.skip_png:
                continue
            # 图集：<id8>_0.png → Resources/MSC/Character/<folder>/<id8>.png
            # （纸娃娃渲染器按 MSC/Character/<folder>/<id8> 取图，不能带 _0 后缀）
            src_dir = (ec.base.ASSET_ROOT if folder == "Body"
                       else ec.base.ASSET_ROOT / folder)
            dst_dir = out_img_root / folder
            dst_dir.mkdir(parents=True, exist_ok=True)
            pages = sorted(src_dir.glob(f"{f'{item_id:08d}'}_*.png"))
            for page in pages:
                suffix = page.stem[len(f"{item_id:08d}"):]   # "_0"
                if suffix != "_0":
                    continue                                   # 多页图集暂不支持（渲染器只认一张）
                dst = dst_dir / f"{item_id:08d}.png"
                if dst.exists() and dst.stat().st_size == page.stat().st_size:
                    continue
                shutil.copyfile(page, dst)
                bytes_png += page.stat().st_size
                total_png += 1

        print(f"{folder}: {folder_count} 件")

    print(f"共 {total_json} 件 → json {bytes_json / 1e6:.1f} MB, 复制图集 {total_png} 张 {bytes_png / 1e6:.1f} MB")
    print(f"输出目录: {out_json_dir} / {out_img_root}")


if __name__ == "__main__":
    main()
