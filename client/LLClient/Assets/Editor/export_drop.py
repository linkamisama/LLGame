#!/usr/bin/env python3
"""生成掉落表：Resources/MSC/DropTable.json

原版的掉落表在 Reward.wz，本次提取里没有这份数据，所以这里用
「怪物名字 ↔ 杂项道具名字」做匹配来还原（名字都是 WZ 里的真名）：

    蜗牛      → 蓝色/红色/绿色蜗牛壳
    蓝蜗牛    → 蓝色蜗牛壳
    绿水灵    → 绿水灵珠
    铁甲猪    → 铁甲猪蹄

匹配规则（按优先级）：
    1. 道具名里包含怪物全名            （+1000）
    2. 否则取最长公共子串长度（>=2 才算）
    3. 同分看公共字符数，再同分取小 id
匹配不到就退回「按等级 → 价格上限」的兜底规则（和运行时一致）。

用法（在 Assets/Editor 下）：
    python export_drop.py --from-map 100000000 --from-map 104040000 ...
"""
import argparse
import json
from pathlib import Path

DROP_CHANCE = 0.35
ETC_MIN, ETC_MAX = 4000000, 4000100


def lcs_len(a, b):
    """最长公共子串长度（名字都很短，直接 DP）。"""
    if not a or not b:
        return 0
    best = 0
    prev = [0] * (len(b) + 1)
    for i in range(1, len(a) + 1):
        cur = [0] * (len(b) + 1)
        for j in range(1, len(b) + 1):
            if a[i - 1] == b[j - 1]:
                cur[j] = prev[j - 1] + 1
                if cur[j] > best:
                    best = cur[j]
        prev = cur
    return best


def shared_chars(a, b):
    return len(set(a) & set(b))


def main():
    ap = argparse.ArgumentParser(description="生成掉落表")
    ap.add_argument("--llgame", default=r"d:/LLClient/LLGame")
    ap.add_argument("--client", default=r"d:/LLClient/client/LLClient")
    ap.add_argument("--from-map", type=int, action="append", default=[])
    args = ap.parse_args()

    llgame = Path(args.llgame)
    client = Path(args.client)
    res = client / "Assets/Resources/MSC"

    mob_names = {}
    mob_string = llgame / "Extracted/Assets/WzAssets/Json/String/CN/Mob.json"
    if mob_string.is_file():
        for k, v in json.loads(mob_string.read_text(encoding="utf-8")).items():
            if isinstance(v, dict) and v.get("name"):
                mob_names[str(int(k))] = v["name"]

    items = json.loads((res / "ItemStats.json").read_text(encoding="utf-8"))["items"]
    etc = []
    for raw_id, info in items.items():
        iid = int(raw_id)
        if info.get("s") == "Etc" and ETC_MIN <= iid < ETC_MAX and info.get("p") and info.get("n"):
            etc.append((iid, info["n"], info["p"]))
    if not etc:
        print("没有可用的杂项道具（先跑 export_item.py）")
        return

    mob_ids = set()
    for mid in args.from_map:
        path = res / "Map" / f"{mid}.json"
        if not path.is_file():
            continue
        data = json.loads(path.read_text(encoding="utf-8"))
        for life in data.get("life", []):
            if life.get("type") == "m" and life.get("id"):
                mob_ids.add(str(life["id"]))

    drops = {}
    matched = fallback = 0
    for raw in sorted(mob_ids):
        try:
            number = str(int(raw))
        except ValueError:
            continue
        name = mob_names.get(number)
        best = None
        if name:
            for iid, iname, price in etc:
                if name in iname:
                    score = (1000 + len(name), shared_chars(name, iname), -iid)
                else:
                    l = lcs_len(name, iname)
                    if l < 1:
                        continue
                    # 只共用一个字（木妖→木块、猪猪→猪头）也算，分数低自然排在后面
                    score = (l * 10, shared_chars(name, iname), -iid)
                if best is None or score > best[0]:
                    best = (score, iid, iname, price)

        if best is not None:
            _, iid, iname, price = best
            drops[raw] = {"item": iid, "name": iname, "chance": DROP_CHANCE, "src": "name"}
            matched += 1
        else:
            fallback += 1
            drops[raw] = {"item": 0, "name": "", "chance": DROP_CHANCE, "src": "level"}

    out = res / "DropTable.json"
    out.write_text(json.dumps({"drops": drops}, ensure_ascii=False, separators=(",", ":")),
                   encoding="utf-8")
    print(f"掉落表 {len(drops)} 只怪（名字匹配 {matched} / 兜底 {fallback}）→ {out}")
    for raw, d in list(drops.items())[:8]:
        print(f"  {raw} → {d['item']} {d['name']} ({d['src']})")


if __name__ == "__main__":
    main()
