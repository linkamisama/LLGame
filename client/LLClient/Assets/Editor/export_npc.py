#!/usr/bin/env python3
"""从 LLGame 的 Npc SpriteSheet 导出 NPC 帧到客户端 Resources/MSC/Npc。

NPC 和 Mob 的 asset 布局一致：[pageBits, x, y, w, h, px, py]，
所以复用 export_map.parse_sprite_asset 的「试链取最长」解析。

用法：
    python export_npc.py --npc 9000017 1012000
    python export_npc.py --from-map 100000000          # 按已导出的地图 JSON 里的 NPC 列表导出
    python export_npc.py --from-map 100000000 --from-map 104000000

输出：
    Assets/Resources/MSC/Npc/<id>.json
    Assets/Resources/MSC/Npc/<id>_<page>.png
"""
import argparse
import json
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from export_map import parse_sprite_asset  # noqa: E402
from export_skill_effect import page_index, png_size  # noqa: E402


def natural_key(text):
    return [int(p) if p.isdigit() else p for p in re.split(r"(\d+)", text or "")]


def main():
    ap = argparse.ArgumentParser(description="导出 NPC 帧")
    ap.add_argument("--llgame", default=r"d:/LLClient/LLGame")
    ap.add_argument("--client", default=r"d:/LLClient/client/LLClient")
    ap.add_argument("--npc", action="append", default=[], help="NPC ID，可重复")
    ap.add_argument("--from-map", type=int, action="append", default=[],
                    help="从已导出的地图 JSON 里取 NPC 列表")
    args = ap.parse_args()

    llgame = Path(args.llgame)
    client = Path(args.client)
    sheet_root = llgame / "Extracted/Assets/WzAssets/SpriteSheet/CN/Npc"
    out_root = client / "Assets/Resources/MSC/Npc"
    out_root.mkdir(parents=True, exist_ok=True)

    ids = list(args.npc)
    for mid in args.from_map:
        map_json = client / "Assets/Resources/MSC/Map" / f"{mid}.json"
        if not map_json.is_file():
            print(f"跳过地图 {mid}：{map_json} 不存在")
            continue
        data = json.loads(map_json.read_text(encoding="utf-8"))
        for life in data.get("life", []):
            if life.get("type") == "n" and life.get("id"):
                ids.append(life["id"])

    if not ids:
        print("没有 NPC 要导出（用 --npc 或 --from-map 指定）")
        return

    total = 0
    for npc in sorted(set(ids)):
        asset = sheet_root / f"{npc}.asset"
        if not asset.is_file():
            print(f"skip npc {npc}: asset 不存在")
            continue
        recs = parse_sprite_asset(asset)
        if not recs:
            print(f"skip npc {npc}: asset 解析为空")
            continue

        pages = {p.name: png_size(p) for p in sheet_root.glob(f"{npc}_*.png")}
        entries = []
        used_pages = set()
        for name, vals in sorted(recs.items(), key=lambda kv: natural_key(kv[0])):
            page_bits, x, y, w, h, px, py = vals
            if w <= 0 or h <= 0:
                continue
            idx = page_index(page_bits)
            page = f"{npc}_{idx}.png"
            if page not in pages:
                page = sorted(pages)[0] if pages else None
            if page is None:
                continue
            used_pages.add(page)
            entries.append({
                "path": name, "page": page,
                "x": round(x, 3), "y": round(y, 3),
                "w": round(w, 3), "h": round(h, 3),
                "px": round(px, 4), "py": round(py, 4),
            })

        if not entries:
            continue
        for page in sorted(used_pages):
            src = sheet_root / page
            dst = out_root / page
            if not dst.exists() or dst.stat().st_size != src.stat().st_size:
                dst.write_bytes(src.read_bytes())

        (out_root / f"{npc}.json").write_text(
            json.dumps({"npcId": npc, "frames": entries}, ensure_ascii=False, separators=(",", ":")),
            encoding="utf-8")
        acts = sorted({e["path"].split("/")[0] for e in entries})
        total += 1
        print(f"npc {npc}: {len(entries)} 帧, 动作 {acts[:6]}, 页 {sorted(used_pages)}")
    print(f"导出 NPC 数: {total}")


if __name__ == "__main__":
    main()
