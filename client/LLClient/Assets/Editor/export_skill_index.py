#!/usr/bin/env python3
"""生成技能索引：Resources/MSC/SkillIndex.json

地图里按职业出技能栏、算消耗和伤害用。数据来源：
  - Resources/MSC/SkillEffect/<id>.json   已经导出的特效（skillId / job / 帧）
  - Resources/MSC/SkillCatalog.json       技能名
  - Json/Skill/<job>.wzjson               技能数值（mpCon / damage / cooltime / mobCount）

输出的每条技能：
  id, job, name, frames, fx, level, mpCon, damage, cooltimeMs, mobCount, attackCount

用法（在 Assets/Editor 下）：
    python export_skill_index.py
"""
import argparse
import json
import re
import sys
from collections import defaultdict
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from export_map import WzJson  # noqa: E402


def count_fx(paths):
    """统计真正能播的特效帧数（跳过 icon*；支持 level/<n>/effect|ball|hit 的层级写法）。"""
    n = 0
    for p in paths:
        if not p or p.startswith("icon"):
            continue
        seg = p.split("/")
        if len(seg) >= 3 and seg[0] in ("CharLevel", "level") and seg[1].isdigit():
            if seg[2].startswith(("effect", "ball", "hit")):
                n += 1
            continue
        if seg[0].startswith(("effect", "ball", "hit")):
            n += 1
    return n


def as_int(value):
    """WZ 里的数值有时是字符串（"130" / "150+level*2"），取开头的整数。"""
    if isinstance(value, int):
        return value
    if isinstance(value, str):
        m = re.match(r"\s*(-?\d+)", value)
        if m:
            return int(m.group(1))
    return None


def wz_skill_id(skill_id):
    """SkillEffect 里存的是去掉前导零的 id（1000），Skill.wz 的节点名是 7 位（0001000）；
    8 位技能（11101002）原样保留。"""
    return str(skill_id) if skill_id >= 10000000 else f"{skill_id:07d}"


def read_skill_numbers(wzroot, wanted):
    """扫描 Skill/*.wzjson，取出每个技能最高等级的 mpCon / damage / cooltime 等。

    wanted 是 Skill.wz 里的节点名（7 位，如 0001000）。
    """
    out = {}
    for path in sorted(Path(wzroot).glob("*.wzjson")):
        try:
            wz = WzJson(path)
        except Exception:
            continue
        per_skill = defaultdict(dict)
        for node, kind, val in wz.nodes():
            parts = node.split("/")
            if len(parts) < 3 or parts[0] != "skill" or parts[1] not in wanted:
                continue
            per_skill[parts[1]]["/".join(parts[2:])] = val
        for sid, fields in per_skill.items():
            levels = [int(m.group(1)) for k in fields for m in [re.match(r"level/(\d+)/", k)] if m]
            max_level = max(levels) if levels else 0
            common_max = as_int(fields.get("common/maxLevel"))
            if common_max:
                max_level = max(max_level, common_max)

            def rank(level):
                def pick(name):
                    v = as_int(fields.get(f"level/{level}/{name}"))
                    return v if v is not None else as_int(fields.get(f"common/{name}"))
                damage = pick("damage")
                if damage is None:
                    damage = pick("mad")
                return {
                    "level": level,
                    **({"rankAction": fields[f"level/{level}/action"]}
                       if fields.get(f"level/{level}/action") else {}),
                    "mpCon": pick("mpCon") or 0,
                    "damage": damage or 0,
                    "cooltimeMs": (pick("cooltime") or 0) * 1000,
                    "fixedDamage": pick("fixdamage") or 0,
                    "restore": (pick("y") or 0) if int(sid) % 10000 == 1001 and int(sid) // 10000 in (0,1000,2000,2001) else 0,
                    "magic": int(pick("mad") is not None),
                    "box": [int(v) for key in ("lt","rb") for v in (fields.get(f"level/{level}/{key}") or ())],
                    "mobCount": pick("mobCount") or 1,
                    "attackCount": pick("attackCount") or 1,
                    "speed": pick("speed") or 0,
                    "jump": pick("jump") or 0,
                    "time": pick("time") or 0,
                }
            out[sid] = rank(max_level)
            req = [{"id": int(key[4:]), "level": as_int(value)}
                   for key, value in fields.items() if key.startswith("req/") and key[4:].isdigit()]
            if req:
                out[sid]["requirements"] = req
            # 战神连招使用低位编号，仍有逐级 MP、伤害和动作。
            if len(set(levels)) > 1 and (int(sid) % 10000 >= 1000 or int(sid) // 10000 in (2100, 2110, 2111, 2112)):
                out[sid]["ranks"] = [rank(n) for n in sorted(set(levels)) if 0 < n <= max_level]
    return out


def main():
    ap = argparse.ArgumentParser(description="生成技能索引")
    ap.add_argument("--llgame", default=r"d:/LLClient/LLGame")
    ap.add_argument("--client", default=r"d:/LLClient/client/LLClient")
    args = ap.parse_args()

    res = Path(args.client) / "Assets/Resources/MSC"
    effect_dir = res / "SkillEffect"
    catalog_path = res / "SkillCatalog.json"
    out_path = res / "SkillIndex.json"

    names = {}
    if catalog_path.is_file():
        cat = json.loads(catalog_path.read_text(encoding="utf-8"))
        for sid, info in (cat.get("skills") or {}).items():
            names[int(sid)] = (info or {}).get("Name") or ""

    skills = []
    for f in sorted(effect_dir.glob("*.json")):
        try:
            d = json.loads(f.read_text(encoding="utf-8"))
        except Exception:
            continue
        sid = d.get("skillId")
        if not sid:
            continue
        frames = d.get("frames") or []
        skills.append({
            "id": int(sid),
            "job": int(d.get("job", 0) or 0),
            "name": names.get(int(sid), ""),
            "frames": len(frames),
            "fx": count_fx([fr.get("path", "") for fr in frames]),
            "ball": int(any("ball/" in fr["path"] for fr in frames)),
            "hit": int(any("hit/" in fr["path"] for fr in frames)),
        })

    # 技能数值：Skill.wz 的节点名是 7 位（0001000），8 位的原样
    wanted = {wz_skill_id(s["id"]) for s in skills}
    numbers = read_skill_numbers(Path(args.llgame) / "Extracted/Assets/WzAssets/Json/Skill", wanted)
    for s in skills:
        n = numbers.get(wz_skill_id(s["id"])) or {}
        s.update(n)
        s["level"] = n.get("level", 0)
        s["mpCon"] = n.get("mpCon", 0)
        s["damage"] = n.get("damage", 0)
        s["cooltimeMs"] = n.get("cooltimeMs", 0)
        s["mobCount"] = n.get("mobCount", 1)
        s["attackCount"] = n.get("attackCount", 1)
        s["speed"] = n.get("speed", 0)
        s["jump"] = n.get("jump", 0)
        s["time"] = n.get("time", 0)

    skills.sort(key=lambda s: (s["job"], s["id"]))
    out_path.write_text(json.dumps({"skills": skills}, ensure_ascii=False, separators=(",", ":")),
                        encoding="utf-8")

    by_job = {}
    for s in skills:
        by_job[s["job"]] = by_job.get(s["job"], 0) + 1
    with_numbers = sum(1 for s in skills if s["damage"] or s["mpCon"])
    print(f"技能索引 {len(skills)} 条（有数值 {with_numbers}）→ {out_path}")
    print("每个职业条数:", dict(sorted(by_job.items())[:12]))
    sample = [s for s in skills if s["damage"]][:3]
    for s in sample:
        print("  样例", s["id"], s["name"], "lv", s["level"], "mp", s["mpCon"],
              "dmg%", s["damage"], "cd", s["cooltimeMs"], "mobs", s["mobCount"])


if __name__ == "__main__":
    main()
