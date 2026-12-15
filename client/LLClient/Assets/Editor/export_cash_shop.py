"""从 LLGame 导出可试穿的在售时装与商城试穿地图。直接引用客户端现有的角色图集。"""
import json
from pathlib import Path

from export_map import WzJson, page_index, parse_sprite_asset

assets = Path(__file__).resolve().parents[1]
resources = assets / "Resources/MSC"
source = next(p / "LLGame/Extracted/Assets/WzAssets" for p in assets.parents
              if (p / "LLGame/Extracted/Assets/WzAssets").is_dir())
wz = source / "Json"


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def products():
    names = read(wz / "String/CN/Item.json")
    seen = set()
    for offer in read(wz / "Etc/CN/Commodity.json").values():
        item = offer["ItemId"]
        if not offer.get("OnSale") or item in seen:
            continue
        frames = resources / f"Character/item/{item}.json"
        if not frames.is_file():
            continue
        data = read(frames)
        slot = data["folder"]
        if slot not in ("Cap", "Longcoat", "Coat", "Pants", "Shoes", "Cape",
                        "Accessory", "Glove", "Shield"):
            continue
        actions = data["actions"]
        if not any(actions.get(key) and actions[key][0] for key in ("stand1", "walk1")):
            continue
        atlas = f"Character/{slot}/{item:08}"
        if not (resources / (atlas + ".png")).is_file():
            continue
        records = parse_sprite_asset(source / "SpriteSheet/CN" / (atlas + ".asset"))
        icon = records.get("info/icon") or records.get("info/iconRaw")
        if not icon or page_index(icon[0]) != 0:
            continue
        # Unity 图集左下角为原点，直接保留矩形。
        x, y, width, height = map(round, icon[1:5])
        seen.add(item)
        yield dict(id=item, name=names[str(item)]["name"], price=offer["Price"],
                   slot=slot, x=x, y=y, w=width, h=height)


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
