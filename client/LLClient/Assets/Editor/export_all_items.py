#!/usr/bin/env python3
"""导出「全部装备」的纸娃娃数据（换装/背包用）。

和 export_character_actions.py 的区别：
  - 那个只导 MakeCharInfo 里创建角色能用到的 43 件，全部塞进 actions.json；
  - 这个把每件装备单独写一个 Resources/MSC/Character/item/<id>.json，
    运行时按需加载（CharacterActionBook 会懒加载），不会把几十 MB 一次性读进内存。

保留原始帧号、图集分页、武器类型、发色阴影和表情。空帧不挤占后续帧号。

用法（在 Assets/Editor 下）：
    python export_all_items.py                       # 全部槽位
    python export_all_items.py --folders Weapon,Cap  # 只导某几个槽位
    python export_all_items.py --skip-png            # 只补 json，不复制图集
"""
import argparse
import json
import shutil
import uuid
from export_map import page_index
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


def frame_slot(folder, name):
    # 点装按武器种类分组，每周变色武器还有日期子目录。
    if name.startswith("info/"):
        return None
    path = name.split("/")
    prefix = ""
    if folder == "Weapon":
        if path[0] == "weekly":
            prefix = "/".join(path[:2]) + "/"
            path = path[2:]
        if path and path[0].isdigit():
            prefix += path.pop(0) + "/"
    if len(path) >= 2 and path[0] in ec.SKIP_ACTIONS:
        return prefix + path[0], "0", path[-1]
    parsed = ec.split_action_frame("/".join(path))
    if not parsed:
        # 非标准路径单独保存，不能覆盖同名动作的正规帧。
        return "extra/" + name, "0", path[-1]
    action, frame, role = parsed
    if role == "hairShade" and path[-1].isdigit() and path[-1] != "0":
        prefix += "shade/" + path[-1] + "/"
    return prefix + action, frame, role


def build_item(folder: str, item_id: int):
    id8 = f"{item_id:08d}"
    asset = (ec.base.ASSET_ROOT / f"{id8}.asset"
             if folder == "Body" else ec.base.ASSET_ROOT / folder / f"{id8}.asset")
    if not asset.is_file():
        return None
    raw = wearable_frames(asset)
    layers = ec.resolve_attachments(folder, item_id, raw)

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
        parsed = frame_slot(folder, name)
        if not parsed:
            continue
        action, frame, role = parsed
        piece = ec.make_piece(folder, item_id, name, vals)
        if not piece:
            raise ValueError((folder, item_id, name, vals))
        if page_index(vals[0]):
            piece["page"] = page_index(vals[0])
        if name in layers:
            piece["layer"] = layers[name]
        if folder in ("Cap", "Accessory", "Glove"):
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
        by_action[action][frame][name] = piece

    actions = {}
    for action, frames in by_action.items():
        keys = sorted(frames, key=ec.sort_frame_key)
        if all(k.isdigit() for k in keys):
            keys = [str(k) for k in range(int(keys[-1]) + 1)]
        actions[action] = [list(frames[k].values()) for k in keys]
    if not actions:
        return None
    result = {"folder": folder, "actions": actions}
    # 多个动作和肤色会共用同一部件。保留所有引用，只存一份坐标和挂点。
    if folder == "Hair" or item_id // 10000 == 170:
        table = []
        ids = {}
        for frames in actions.values():
            for pieces in frames:
                for i, piece in enumerate(pieces):
                    key = tuple(piece.items())
                    if key not in ids:
                        ids[key] = len(table)
                        table.append(piece)
                    pieces[i] = ids[key]
        result["parts"] = table
    return result


def ensure_meta(path, template):
    meta = Path(str(path) + ".meta")
    if not meta.exists() and template.is_file():
        lines = template.read_text(encoding="utf-8").splitlines()
        lines[1] = "guid: " + uuid.uuid4().hex
        meta.write_text("\n".join(line.rstrip() for line in lines) + "\n", encoding="utf-8")


def verify_item(folder, item_id, root):
    """核对每个源图块（含引用）与客户端的帧号、页号、矩形和原点。"""
    source = ec.base.ASSET_ROOT if folder == "Body" else ec.base.ASSET_ROOT / folder
    raw = wearable_frames(source / f"{item_id:08}.asset")
    expected = defaultdict(lambda: defaultdict(list))
    for name, rect in raw.items():
        slot = frame_slot(folder, name)
        if slot:
            expected[slot[0]][slot[1]].append(rect)
    if not expected:
        return 0
    data = json.loads((root / "item" / f"{item_id}.json").read_bytes())
    assert data["folder"] == folder and set(data["actions"]) == set(expected), (folder, item_id)
    sizes = {}
    total = 0
    for action, frames in expected.items():
        actual = data["actions"][action]
        assert sum(map(len, actual)) == sum(map(len, frames.values())), (item_id, action)
        for index, key in enumerate(sorted(frames, key=ec.sort_frame_key)):
            pieces = actual[int(key) if key.isdigit() and all(k.isdigit() for k in frames) else index]
            assert len(pieces) == len(frames[key]), (item_id, action, key)
            for part, rect in zip(pieces, frames[key]):
                piece = data["parts"][part] if isinstance(part, int) else part
                page, x, y, width, height, px, py = rect
                number = page_index(page)
                if number not in sizes:
                    suffix = f"_{number}" if number else ""
                    png = root / folder / f"{item_id:08}{suffix}.png"
                    blob = png.read_bytes()
                    assert blob == (source / f"{item_id:08}_{number}.png").read_bytes(), png
                    sizes[number] = struct.unpack_from(">II", blob, 16)
                assert x + width <= sizes[number][0] and y + height <= sizes[number][1], (item_id, action, key)
                assert piece.get("page", 0) == number
                assert (piece["x"], piece["y"], piece["w"], piece["h"], piece["px"], piece["py"]) == (
                    x, y, width, height, round(px, 4), round(py, 4)), (item_id, action, key)
                total += 1
    return total


def shared_frames(root, verify=False):
    """保留非人物槽位的原始动画路径、时间、挂点和图集页，供对应系统读取。"""
    def order(name):
        return tuple((0, int(p)) if p.isdigit() else (1, p) for p in name.split("/"))

    for folder in ("Face", "Afterimage", "TamingMob", "PetEquip", "Dragon"):
        count = total = 0
        for path in sorted((ec.base.ASSET_ROOT / folder).glob("*.asset")):
            if folder == "Face" and path.stem.isdigit():
                continue
            frames = {}
            pages = set()
            raw = wearable_frames(path)
            for key in sorted(raw, key=order):
                if key.startswith("info/"):
                    continue
                page, x, y, width, height, px, py = raw[key]
                number = page_index(page)
                pages.add(number)
                frames[key] = [number, x, y, width, height, px, py]
            if not frames:
                continue
            stem = folder + "_" + path.stem
            for page in sorted(pages):
                source = path.with_name(path.stem + f"_{page}.png")
                dst = root / f"{stem}_{page}.png"
                if not verify:
                    if not dst.exists() or dst.read_bytes() != source.read_bytes():
                        shutil.copyfile(source, dst)
                    ensure_meta(dst, root / "Hair/00030000.png.meta")
                blob = dst.read_bytes()
                assert blob == source.read_bytes(), dst
                w, h = struct.unpack_from(">II", blob, 16)
                for key, (n, x, y, width, height, _, _) in frames.items():
                    if n == page:
                        assert 0 <= x < x + width <= w and 0 <= y < y + height <= h, (stem, key)
            props = {}
            wz_path = ec.base.WZ_ROOT / folder / (path.stem + ".wzjson")
            if wz_path.exists():
                wz = ec.WzJson(wz_path)
                for name, kind, value in wz.nodes():
                    if value is not None and not name.startswith("info/"):
                        props[name] = value
                for kind, _, index, _, _, _, name, _ in wz.records:
                    if kind == 12 and 0 <= index < len(wz.secondary) and 0 <= name < len(wz.node_names):
                        props[wz.node_names[name]] = {"link": wz.secondary[index]}
            data = json.dumps(dict(frames=frames, properties=props), ensure_ascii=False, separators=(",", ":"))
            dest = root / (stem + ".json")
            if not verify:
                dest.write_text(data, encoding="utf-8")
                ensure_meta(dest, root / "item/1432000.json.meta")
            assert dest.read_text(encoding="utf-8") == data
            count += 1
            total += len(frames)
        print(folder, count, total, flush=True)


def main():
    ap = argparse.ArgumentParser(description="导出全部装备的纸娃娃数据")
    ap.add_argument("--llgame", default=r"d:/LLClient/LLGame")
    ap.add_argument("--client", default=r"d:/LLClient/LLClient")
    ap.add_argument("--folders", default="", help="只导这些槽位，逗号分隔")
    ap.add_argument("--skip-png", action="store_true", help="只写 json，不复制图集")
    ap.add_argument("--limit", type=int, default=0, help="每个槽位最多导几件（调试用）")
    ap.add_argument("--verify", action="store_true", help="只读核对客户端和源图集的每个动画部件")
    ap.add_argument("--shared-only", action="store_true", help="只导出公共表情、武器残影、坐骑、宠物装备")
    args = ap.parse_args()

    llgame = Path(args.llgame)
    client = Path(args.client)
    ec.base.ASSET_ROOT = llgame / "Extracted/Assets/WzAssets/SpriteSheet/CN/Character"
    ec.base.WZ_ROOT = llgame / "Extracted/Assets/WzAssets/Json/Character"

    out_json_dir = client / "Assets/Resources/MSC/Character/item"
    out_img_root = client / "Assets/Resources/MSC/Character"
    folders = [f.strip() for f in args.folders.split(",") if f.strip()] or list(FOLDERS)
    if args.shared_only or (not args.folders and not args.limit and (not args.skip_png or args.verify)):
        shared_frames(out_img_root, args.verify)
        if args.shared_only:
            return
    if args.verify:
        for folder in folders:
            counts = [verify_item(folder, item, out_img_root) for item in item_ids(folder)]
            print(folder, sum(n > 0 for n in counts), sum(counts), flush=True)
        return
    out_json_dir.mkdir(parents=True, exist_ok=True)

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
            ec.base._VECTORS.pop((folder, item_id), None)
            if not data:
                continue
            payload = json.dumps(data, ensure_ascii=False, separators=(",", ":"))
            path = out_json_dir / f"{item_id}.json"
            if not path.exists() or path.read_bytes() != payload.encode("utf-8"):
                path.write_text(payload, encoding="utf-8")
            ensure_meta(path, out_json_dir / "1432000.json.meta")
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
                dst = dst_dir / (f"{item_id:08d}" + ("" if suffix == "_0" else suffix) + ".png")
                ensure_meta(dst, out_img_root / "Hair/00030000.png.meta")
                if dst.exists() and dst.read_bytes() == page.read_bytes():
                    continue
                shutil.copyfile(page, dst)
                bytes_png += page.stat().st_size
                total_png += 1

        print(f"{folder}: {folder_count} 件")

    print(f"共 {total_json} 件 → json {bytes_json / 1e6:.1f} MB, 复制图集 {total_png} 张 {bytes_png / 1e6:.1f} MB")
    print(f"输出目录: {out_json_dir} / {out_img_root}")


if __name__ == "__main__":
    main()
