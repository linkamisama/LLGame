"""从 LLGame 导出可试穿的在售时装与商城试穿地图。直接引用客户端现有的角色图集。"""
import json
from pathlib import Path

from export_map import WzJson, page_index
from export_all_items import wearable_frames

assets = Path(__file__).resolve().parents[1]
resources = assets / "Resources/MSC"
source = next(p / "LLGame/Extracted/Assets/WzAssets" for p in assets.parents
              if (p / "LLGame/Extracted/Assets/WzAssets").is_dir())
wz = source / "Json"


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def products():
    names = read(wz / "String/CN/Item.json")
    offers = {}
    for offer in read(wz / "Etc/CN/Commodity.json").values():
        item = offer["ItemId"]
        if item not in offers or (offer.get("OnSale") and not offers[item].get("OnSale")):
            offers[item] = offer

    # 本地试穿目录也展示已下架及未定价的点装。普通战斗装备仍由背包管理。
    root = resources / "Character"
    entries = []
    for path in sorted((root / "item").glob("*.json")):
        item = int(path.stem)
        if item < 20000:
            continue
        offer = offers.get(item, {})
        data = read(path)
        slot = data["folder"]
        if slot not in ("Cap", "Longcoat", "Coat", "Pants", "Shoes", "Cape",
                        "Accessory", "Glove", "Shield", "Weapon", "Hair", "Face"):
            continue
        if not offer and slot not in ("Hair", "Face"):
            props = wz / f"Character/{slot}/{item:08}.wzjson"
            if not props.exists() or not any(k == "info/cash" and v == 1 for k, _, v in WzJson(props).nodes()):
                continue
        if not any(key.split("/")[-1] in ("default", "stand1", "stand2", "walk1", "walk2")
                   and frames and frames[0] for key, frames in data["actions"].items()):
            continue
        atlas = f"Character/{slot}/{item:08}"
        if not (resources / (atlas + ".png")).is_file():
            continue
        records = wearable_frames(source / "SpriteSheet/CN" / (atlas + ".asset"))
        icon = (records.get("info/icon") or records.get("info/iconRaw")
                or records.get("default/hair") or records.get("default/face")
                or records.get("stand1/0/hair"))
        if not icon:
            continue
        x, y, width, height = map(round, icon[1:5])
        title = names.get(str(item), {}).get("name") or str(item)
        product = dict(id=item, name=title, price=offer.get("Price") or 0,
                       slot=slot, x=x, y=y, w=width, h=height)
        if page_index(icon[0]):
            product["page"] = page_index(icon[0])
        entries.append((0 if offer.get("OnSale") else 2 if slot in ("Hair", "Face") else 1, item, product))
    for _, _, product in sorted(entries):
        yield product


def preview():
    props = {k: v for k, _, v in WzJson(wz / "CashShopPreviewNew.wzjson").nodes()}
    return dict(left=props["foothold/1/1/1/x1"], right=props["foothold/1/1/1/x2"],
                floor=props["foothold/1/1/1/y1"], spawn=props["portal/0/x"],
                ladder=props["ladderRope/1/x"], top=props["ladderRope/1/y1"])


if __name__ == "__main__":
    catalog = dict(stage=preview(), products=list(products()))
    output = resources / "CashShop.json"
    output.write_text(json.dumps(catalog, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    print(f"{output}: {len(catalog['products'])} 件时装")
