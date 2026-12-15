#!/usr/bin/env python3
"""导出装备/道具数值：Resources/MSC/ItemStats.json

数据来源：
    Json/Character/<Slot>/*.wzjson   装备（武器/帽子/衣服/...）的 info/incPAD 等
    Json/Item/Etc/*.wzjson           杂项道具（掉落候选，price 用来分档）
    Json/String/CN/Item.json         道具名

输出（字段名缩短，JsonUtility 直接读）：
    {"items":{
        "1302000": {"n":"剑","s":"Weapon","pad":17,"as":4,"rl":0},
        "4000000": {"n":"红色蜗牛壳","s":"Etc","p":3}
    }}

用法（在 Assets/Editor 下）：
    python export_item.py
"""
import argparse
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from export_map import WzJson  # noqa: E402

# 需要数值的装备槽
EQUIP_SLOTS = ("Weapon", "Cap", "Coat", "Longcoat", "Pants", "Shoes",
               "Glove", "Shield", "Cape", "Ring", "Accessory")

# WZ info 字段 → 输出字段
EQUIP_FIELDS = {
    "incPAD": "pad", "incMAD": "mad", "incPDD": "pdd", "incMDF": "mdd",
    "incSTR": "str", "incDEX": "dex", "incINT": "intStat", "incLUK": "luk",
    "incACC": "acc", "incEVA": "eva", "incSpeed": "spd", "incJump": "jmp",
    "reqLevel": "rl", "reqSTR": "rqStr", "reqDEX": "rqDex", "reqINT": "rqInt",
    "reqLUK": "rqLuk", "reqJob": "rqJob", "attackSpeed": "as", "price": "price",
}


def as_int(value):
    if isinstance(value, int):
        return value
    if isinstance(value, str):
        try:
            return int(value.strip())
        except ValueError:
            return None
    return None


def read_item_file(path):
    """读一个 item wzjson，返回 (itemId, {字段})。"""
    try:
        wz = WzJson(path)
    except Exception:
        return None, None
    info = {}
    for node, kind, val in wz.nodes():
        parts = node.split("/")
        # Character/*.wzjson 的字段路径是 info/incPAD（根节点就是道具本身）；
        # Item/Etc/*.wzjson 是 <id>/info/price（根节点是分类）。
        if len(parts) == 2 and parts[0] == "info":
            field = EQUIP_FIELDS.get(parts[1])
        elif len(parts) == 3 and parts[1] == "info":
            field = EQUIP_FIELDS.get(parts[2])
        else:
            field = None
        if not field:
            continue
        number = as_int(val)
        if number is not None:
            info[field] = number
    return path.stem, info


def main():
    ap = argparse.ArgumentParser(description="导出道具数值")
    ap.add_argument("--llgame", default=r"d:/LLClient/LLGame")
    ap.add_argument("--client", default=r"d:/LLClient/client/LLClient")
    args = ap.parse_args()

    wzroot = Path(args.llgame) / "Extracted/Assets/WzAssets/Json"
    res = Path(args.client) / "Assets/Resources/MSC"

    names = {}
    name_path = wzroot / "String/CN/Item.json"
    if name_path.is_file():
        for k, v in json.loads(name_path.read_text(encoding="utf-8")).items():
            if isinstance(v, dict) and v.get("name"):
                names[int(k)] = v["name"]

    items = {}

    # 1) 装备
    for slot in EQUIP_SLOTS:
        folder = wzroot / "Character" / slot
        if not folder.is_dir():
            continue
        for path in sorted(folder.glob("*.wzjson")):
            item_id, info = read_item_file(path)
            if not item_id or not info:
                continue
            try:
                iid = int(item_id)
            except ValueError:
                continue
            entry = {"n": names.get(iid, ""), "s": slot}
            entry.update({k: v for k, v in info.items() if v})
            if not entry.get("pad") and not entry.get("mad") and not any(
                    k in entry for k in ("str", "dex", "intStat", "luk", "pdd")):
                continue   # 没数值的装备不用导
            items[iid] = entry

    # 2) 杂项道具（掉落候选）
    etc_root = wzroot / "Item" / "Etc"
    etc_count = 0
    if etc_root.is_dir():
        for path in sorted(etc_root.glob("*.wzjson")):
            try:
                wz = WzJson(path)
            except Exception:
                continue
            per_item = {}
            for node, kind, val in wz.nodes():
                parts = node.split("/")
                if len(parts) == 3 and parts[1] == "info" and parts[2] in ("price", "slotMax"):
                    per_item.setdefault(parts[0], {})[parts[2]] = as_int(val) or 0
            for raw_id, info in per_item.items():
                try:
                    iid = int(raw_id)
                except ValueError:
                    continue
                if iid < 4000000 or not info.get("price"):
                    continue
                items[iid] = {"n": names.get(iid, ""), "s": "Etc", "p": info["price"]}
                etc_count += 1

    out_path = res / "ItemStats.json"
    out_path.write_text(json.dumps({"items": items}, ensure_ascii=False, separators=(",", ":")),
                        encoding="utf-8")
    size = out_path.stat().st_size / 1e6
    print(f"道具 {len(items)} 条（装备 {len(items) - etc_count} / 杂项 {etc_count}）"
          f"→ {out_path}  {size:.2f} MB")


if __name__ == "__main__":
    main()
