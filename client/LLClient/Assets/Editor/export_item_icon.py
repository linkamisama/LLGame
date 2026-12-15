#!/usr/bin/env python3
"""导出道具图标：Resources/MSC/ItemIcon/<itemId>.png

图集来源：
    SpriteSheet/CN/Item/Etc/<set>.asset      记录键 = "<id>/info/icon"
    SpriteSheet/CN/Character/<Slot>/<id>.asset 记录键 = "info/icon"（一个文件一件装备）

只导需要显示的：
    - 杂项道具 4000000~4000099（打怪掉落池）
    - 需求等级 <= 30 的装备（换装/背包用）

用法（在 Assets/Editor 下）：
    python export_item_icon.py
"""
import argparse
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from export_map import parse_sprite_asset, page_index  # noqa: E402

EQUIP_SLOTS = ("Weapon", "Cap", "Coat", "Longcoat", "Pants", "Shoes",
               "Glove", "Shield", "Cape")


def crop_icon(img, rec, out_path):
    """rec = (pageBits, x, y, w, h, px, py)；asset 的 y 是左下原点，PIL 要换算。"""
    page_bits, x, y, w, h, px, py = rec
    w, h = int(round(w)), int(round(h))
    if w <= 0 or h <= 0:
        return False
    top = img.height - int(round(y)) - h
    img.crop((int(round(x)), top, int(round(x)) + w, top + h)).save(out_path)
    return True


def main():
    ap = argparse.ArgumentParser(description="导出道具图标")
    ap.add_argument("--llgame", default=r"d:/LLClient/LLGame")
    ap.add_argument("--client", default=r"d:/LLClient/client/LLClient")
    args = ap.parse_args()

    from PIL import Image

    llgame = Path(args.llgame)
    client = Path(args.client)
    sheet = llgame / "Extracted/Assets/WzAssets/SpriteSheet/CN"
    out_dir = client / "Assets/Resources/MSC/ItemIcon"
    out_dir.mkdir(parents=True, exist_ok=True)

    # 需要哪些 id：读 ItemStats.json 里的过滤条件
    stats_path = client / "Assets/Resources/MSC/ItemStats.json"
    wanted = set()
    if stats_path.is_file():
        items = json.loads(stats_path.read_text(encoding="utf-8"))["items"]
        for raw_id, info in items.items():
            iid = int(raw_id)
            slot = info.get("s")
            if slot == "Etc":
                if 4000000 <= iid < 4000100:
                    wanted.add(iid)
            elif slot in EQUIP_SLOTS:
                if (info.get("pad") or info.get("pdd") or info.get("mad") or 0) > 0:
                    wanted.add(iid)
    if not wanted:
        print("没有要导的图标（先跑 export_item.py 生成 ItemStats.json）")
        return

    page_cache = {}

    def get_page(path):
        key = str(path)
        if key not in page_cache:
            page_cache[key] = Image.open(path).convert("RGBA") if path.is_file() else None
        return page_cache[key]

    written = 0
    missing = 0

    # 1) 杂项道具：Item/Etc/<set>.asset，记录键 <id>/info/icon
    etc_dir = sheet / "Item" / "Etc"
    if etc_dir.is_dir():
        for asset in sorted(etc_dir.glob("*.asset")):
            recs = parse_sprite_asset(asset)
            if not recs:
                continue
            set_name = asset.stem
            for key, rec in recs.items():
                if not key.endswith("/info/icon"):
                    continue
                raw_id = key.split("/")[0]
                try:
                    iid = int(raw_id)
                except ValueError:
                    continue
                if iid not in wanted:
                    continue
                img = get_page(etc_dir / f"{set_name}_{page_index(rec[0])}.png")
                if img is None:
                    missing += 1
                    continue
                if crop_icon(img, rec, out_dir / f"{iid}.png"):
                    written += 1
                    wanted.discard(iid)

    # 2) 装备：Character/<Slot>/<id>.asset，记录键 info/icon
    for slot in EQUIP_SLOTS:
        folder = sheet / "Character" / slot
        if not folder.is_dir():
            continue
        for asset in sorted(folder.glob("*.asset")):
            try:
                iid = int(asset.stem)
            except ValueError:
                continue
            if iid not in wanted:
                continue
            recs = parse_sprite_asset(asset)
            rec = recs.get("info/icon")
            if rec is None:
                rec = recs.get("info/iconRaw")
            if rec is None:
                missing += 1
                continue
            img = get_page(folder / f"{asset.stem}_{page_index(rec[0])}.png")
            if img is None:
                missing += 1
                continue
            if crop_icon(img, rec, out_dir / f"{iid}.png"):
                written += 1
                wanted.discard(iid)

    size = sum(f.stat().st_size for f in out_dir.glob("*.png")) / 1e6
    print(f"图标 {written} 张（缺 {len(wanted) + missing}）→ {out_dir}  {size:.2f} MB")


if __name__ == "__main__":
    main()
