#!/usr/bin/env python3
"""导出 NPC 名字与台词：Resources/MSC/NpcString.json

数据来源：
    Json/String/CN/Npc.json    { "<npcId>": {"name": "...", "talk": {"d0": "...", ...}} }

注意：String 表里的键是「去掉前导零的数字」（"0020000" → "20000"），
life 里的 id 是 7 位字符串，所以这里按 int 归一化后再查，输出仍用 life 的原始 id 作键。

只导出地图里真的用到的 NPC（--from-map），或者 --npc 指定。

用法（在 Assets/Editor 下）：
    python export_npc_string.py --from-map 100000000 --from-map 104000000
"""
import argparse
import json
from pathlib import Path


def main():
    ap = argparse.ArgumentParser(description="导出 NPC 台词")
    ap.add_argument("--llgame", default=r"d:/LLClient/LLGame")
    ap.add_argument("--client", default=r"d:/LLClient/client/LLClient")
    ap.add_argument("--npc", action="append", default=[], help="NPC ID，可重复")
    ap.add_argument("--from-map", type=int, action="append", default=[], help="从已导出的地图 JSON 取 NPC 列表")
    args = ap.parse_args()

    llgame = Path(args.llgame)
    client = Path(args.client)
    string_path = llgame / "Extracted/Assets/WzAssets/Json/String/CN/Npc.json"
    if not string_path.is_file():
        print(f"找不到 {string_path}")
        return

    raw = json.loads(string_path.read_text(encoding="utf-8"))
    by_number = {}
    for key, val in raw.items():
        try:
            by_number[str(int(key))] = val
        except ValueError:
            continue

    ids = set(args.npc)
    for mid in args.from_map:
        map_json = client / "Assets/Resources/MSC/Map" / f"{mid}.json"
        if not map_json.is_file():
            print(f"跳过地图 {mid}：{map_json} 不存在")
            continue
        data = json.loads(map_json.read_text(encoding="utf-8"))
        for life in data.get("life", []):
            if life.get("type") == "n" and life.get("id"):
                ids.add(str(life["id"]))

    if not ids:
        print("没有 NPC 要导出（用 --npc 或 --from-map）")
        return

    out = {}
    with_talk = 0
    for npc in sorted(ids):
        try:
            val = by_number.get(str(int(npc)))
        except ValueError:
            val = None
        if not val:
            continue
        name = val.get("name") or ""
        talk = val.get("talk") or {}
        lines = []
        if isinstance(talk, dict):
            # talk 的键是 d0/f0/n0/w0 这类分组编号，按文件里的顺序保留即可
            for _, text in talk.items():
                if isinstance(text, str) and text.strip():
                    lines.append(text.strip())
        if not name and not lines:
            continue
        out[npc] = {"name": name, "talk": lines}
        if lines:
            with_talk += 1

    out_path = client / "Assets/Resources/MSC/NpcString.json"
    out_path.write_text(json.dumps({"npcs": out}, ensure_ascii=False, separators=(",", ":")),
                        encoding="utf-8")
    print(f"NPC 文本 {len(out)} 条（有台词 {with_talk}）→ {out_path}")


if __name__ == "__main__":
    main()
