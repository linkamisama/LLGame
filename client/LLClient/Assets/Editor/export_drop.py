#!/usr/bin/env python3
"""导出已安装怪物的 MonsterBook 奖励、缺失的图标和金币动画。"""
import argparse
import hashlib
import json
import re
import struct
from collections import defaultdict
from pathlib import Path

from PIL import Image
from export_map import WzJson, parse_sprite_asset, page_index
from export_item_icon import crop_icon


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--llgame", default="D:/LLClient/LLGame")
    parser.add_argument("--client", default="D:/LLClient/client/LLClient")
    parser.add_argument("--from-map", type=int, action="append", default=[])
    args = parser.parse_args()
    wz = Path(args.llgame) / "Extracted/Assets/WzAssets"
    res = Path(args.client) / "Assets/Resources/MSC"
    read = lambda p: json.loads(p.read_text(encoding="utf-8-sig"))
    mobs = {int(p.stem) for p in (res / "Mob").glob("*.json") if p.stem.isdigit()}
    for mid in args.from_map:
        data = read(res / "Map" / f"{mid}.json")
        mobs.update(int(s["id"]) for s in data["life"] if s["type"] == "m")
    rewards = defaultdict(list)
    for path, _, value in WzJson(wz / "Json/MonsterBook.wzjson").nodes():
        if "/reward/" in path:
            mob, _, index = path.split("/")
            if int(mob) in mobs:
                rewards[int(mob)].append((int(index), int(value)))

    names = read(wz / "Json/String/CN/Item.json")
    items = read(res / "ItemStats.json")["items"]
    sheet = wz / "SpriteSheet/CN"
    icons = res / "ItemIcon"
    template = (icons / "4000019.png.meta").read_text(encoding="utf-8")
    records, pages, numbers = {}, {}, {}

    def icon(asset, key, name):
        target = icons / f"{name}.png"
        if target.exists():
            return
        if asset not in records:
            records[asset] = parse_sprite_asset(asset)
        rec = records[asset].get(key)
        if rec is None:
            # 图集末尾的别名表使用从零起算的矩形下标（例如红色药水）。
            raw = asset.read_bytes()
            alias = struct.pack("<I", len(key)) + key.encode("ascii")
            offset = raw.index(alias) + len(alias)
            index, = struct.unpack_from("<I", raw, (offset + 3) & ~3)
            rec = list(records[asset].values())[index]
        page = asset.with_name(f"{asset.stem}_{page_index(rec[0])}.png")
        if page not in pages:
            pages[page] = Image.open(page).convert("RGBA")
        if not crop_icon(pages[page], rec, target):
            raise ValueError(key)
        meta = target.with_suffix(".png.meta")
        if not meta.exists():
            guid = hashlib.md5(f"MSC/ItemIcon/{name}.png".encode()).hexdigest()
            meta.write_text(re.sub(r"^guid: .*", "guid: " + guid, template, count=1, flags=re.M),
                            encoding="utf-8")

    extra = {}
    for iid in sorted({v for entries in rewards.values() for _, v in entries}):
        key = str(iid)
        if key not in items and key not in names:
            print("当前版本缺少道具", iid)
            continue
        code = f"{iid:08d}"
        equipment = iid < 2000000
        slot = items.get(key, {}).get("s", "Accessory" if equipment else
                                     "Consume" if iid < 3000000 else "Etc")
        stem = code if equipment else code[:4]
        folder = Path("Character" if equipment else "Item") / slot
        icon(sheet / folder / (stem + ".asset"), "info/icon" if equipment else code + "/info/icon", iid)
        if key in items:
            continue
        src = wz / "Json" / folder / (stem + ".wzjson")
        if src not in numbers:
            numbers[src] = {n: v for n, _, v in WzJson(src).nodes()}
        prefix = "info/" if equipment else code + "/info/"
        def number(field):
            return int(numbers[src].get(prefix + field) or 0)
        extra[iid] = dict(id=iid, name=names[key]["name"], slot=slot, price=number("price"),
                          reqLevel=number("reqLevel"), reqJob=number("reqJob"), pdd=number("incPDD"))

    coins = sheet / "Item/Special/0900.asset"
    for kind in range(4):
        frames = [key for key in parse_sprite_asset(coins) if key.startswith(f"0900000{kind}/info/iconRaw/")]
        for i, key in enumerate(sorted(frames, key=lambda k: int(k.split("/")[-1]))):
            icon(coins, key, f"Coin{kind}_{i}")

    # MonsterBook 只提供候选物品，没有服务端概率。每类独立抽一次。
    drops = []
    for mob, entries in sorted(rewards.items()):
        ids = list(dict.fromkeys(v for _, v in sorted(entries) if str(v) in items or v in extra))
        drops.append(dict(mob=mob, materials=[i for i in ids if i >= 4000000],
                          consumables=[i for i in ids if 2000000 <= i < 3000000],
                          equipment=[i for i in ids if i < 2000000]))
    result = dict(materialChance=0.35, consumableChance=0.1, equipmentChance=0.06,
                  drops=drops, extra=list(extra.values()))
    (res / "DropTable.json").write_text(json.dumps(result, ensure_ascii=False, separators=(",", ":")),
                                        encoding="utf-8")
    count = sum(len(row[k]) for row in drops for k in ("equipment", "materials", "consumables"))
    print(f"MonsterBook {len(drops)} 怪物，{count} 条奖励，补充 {len(extra)} 件道具")


if __name__ == "__main__":
    main()
