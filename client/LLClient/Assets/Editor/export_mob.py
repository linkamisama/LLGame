#!/usr/bin/env python3
"""从 LLGame 的 Mob SpriteSheet 导出怪物帧到客户端 Resources/MSC/Mob。

按原游戏机制导出（与 export_skill_effect.py 同源）：
  - Mob asset 记录布局：[pageBits, x, y, w, h, px, py]，页索引为 float 位模式。
  - 每帧对齐点用 WZ origin（像素，y 向下），asset 的 px/py 即归一化形式。
  - 每帧延时用 WZ delay（毫秒）。
  - 帧按动作组（stand/move/hit1/die1）+ 路径数字自然排序。

用法：
    python export_mob.py                       # 默认导出蘑菇怪 0100100
    python export_mob.py --mob 0100100 0100101
    python export_mob.py --all                # 导出全部（约 2900 只，谨慎）

数据来源：
    SpriteSheet/CN/Mob/<id>.asset / <id>_<page>.png
    Json/Mob/<id>.wzjson

输出：
    Assets/Resources/MSC/Mob/<id>.json
    Assets/Resources/MSC/Mob/<id>_<page>.png
"""
import argparse
import json
import re
import struct
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from export_skill_effect import read_wz_props, page_index, png_size, natural_key  # noqa: E402
from export_map import WzJson  # noqa: E402


def read_mob_stats(path):
    """读 Mob.wz 的 info（maxHP / level），打怪要用。"""
    stats = {}
    p = Path(path)
    if not p.is_file():
        return stats
    try:
        wz = WzJson(p)
    except Exception:
        return stats
    for node, kind, val in wz.nodes():
        if not isinstance(val, int):
            continue
        if node.endswith("info/maxHP"):
            stats["maxHp"] = val
        elif node.endswith("info/level"):
            stats["level"] = val
        elif node.endswith("info/exp"):
            stats["exp"] = val
        elif node.endswith("info/PADamage"):
            stats["physicalAttack"] = val
        elif node.endswith("info/bodyAttack"):
            stats["bodyAttack"] = val
    return stats


def parse_mob_asset(path: Path):
    """解析 Mob 图集 asset，返回 {name: (pageBits,x,y,w,h,px,py)}。

    布局和 Npc/Tile/Obj 一致，直接用 export_map.parse_sprite_asset
    （那里已经过滤了「图集头记录 Npc/0100100」和解析错位产生的垃圾帧）。
    """
    from export_map import parse_sprite_asset
    return parse_sprite_asset(path)


def main():
    parser = argparse.ArgumentParser(description="导出怪物帧")
    parser.add_argument("--llgame", default=r"d:/LLClient/LLGame")
    parser.add_argument("--client", default=r"d:/LLClient/client/LLClient")
    parser.add_argument("--mob", type=int, action="append", default=[], help="怪物 ID，可重复")
    parser.add_argument("--all", action="store_true", help="导出全部怪物")
    args = parser.parse_args()
    if not args.mob and not args.all:
        args.mob = [100100]  # 默认蘑菇怪

    llgame = Path(args.llgame)
    client = Path(args.client)
    sheet_root = llgame / "Extracted/Assets/WzAssets/SpriteSheet/CN/Mob"
    wzroot = llgame / "Extracted/Assets/WzAssets/Json/Mob"
    out_root = client / "Assets/Resources/MSC/Mob"
    out_root.mkdir(parents=True, exist_ok=True)

    mobs = args.mob
    if args.all:
        mobs = [int(p.stem) for p in sheet_root.glob("[0-9][0-9][0-9][0-9][0-9][0-9][0-9].asset")]

    total = 0
    pages_written = set()
    for mob in sorted(set(mobs)):
        mid = f"{mob:07d}"
        asset = sheet_root / f"{mid}.asset"
        if not asset.is_file():
            print(f"skip mob {mid}: asset 不存在")
            continue
        rects = parse_mob_asset(asset)
        pages = sorted(sheet_root.glob(f"{mid}_*.png"))
        page_sizes = {p.name: png_size(p) for p in pages}
        delays, origins = read_wz_props(wzroot / f"{mid}.wzjson")
        stats = read_mob_stats(wzroot / f"{mid}.wzjson")

        entries = []
        used_pages = set()
        for name, vals in sorted(rects.items(), key=lambda kv: natural_key(kv[0])):
            _z, x, y, w, h, px, py = vals
            if w <= 0 or h <= 0:
                continue
            idx = page_index(_z)
            page = f"{mid}_{idx}.png"
            if page not in page_sizes:
                page = pages[0].name if pages else None
            if page is None:
                continue
            used_pages.add(page)

            # Mob 的 WZ 节点路径键是相对帧路径（如 stand/0），与 asset name 一致。
            # 兼容个别文件带 Mob/<id>/ 前缀的情况。
            delay = delays.get(name)
            origin = origins.get(name)
            if delay is None:
                delay = delays.get(f"Mob/{mid}/{name}")
            if origin is None:
                origin = origins.get(f"Mob/{mid}/{name}")
            entry = {
                "path": name,
                "page": page,
                "x": round(x, 3), "y": round(y, 3),
                "w": round(w, 3), "h": round(h, 3),
                "px": round(px, 4), "py": round(py, 4),
            }
            if delay is not None:
                entry["delayMs"] = int(delay)
            if origin is not None:
                entry["originX"] = round(origin[0], 3)
                entry["originY"] = round(origin[1], 3)
            entries.append(entry)

        if not entries:
            continue
        for page in sorted(used_pages):
            src = sheet_root / page
            dst = out_root / page
            if page not in pages_written and (not dst.exists() or dst.stat().st_size != src.stat().st_size):
                dst.write_bytes(src.read_bytes())
            pages_written.add(page)
        data = {"mobId": mob, "defaultDelayMs": 100, "frames": entries}
        if stats.get("maxHp"):
            data["maxHp"] = stats["maxHp"]
        if stats.get("level"):
            data["level"] = stats["level"]
        if stats.get("exp"):
            data["exp"] = stats["exp"]
        data["contactAttack"] = stats.get("physicalAttack", 0) if stats.get("bodyAttack") else 0
        (out_root / f"{mid}.json").write_text(
            json.dumps(data, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
        total += 1
        acts = sorted(set(e["path"].split("/")[0] for e in entries))
        print(f"mob {mid}: {len(entries)} 帧, 动作 {acts}, 页 {sorted(used_pages)}")
    print(f"导出怪物数: {total}, 图集页: {len(pages_written)}")


if __name__ == "__main__":
    main()
