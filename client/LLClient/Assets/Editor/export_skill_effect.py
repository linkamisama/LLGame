#!/usr/bin/env python3
"""从 LLGame 的 Skill SpriteSheet 导出技能特效帧到客户端 Resources。

按原游戏机制导出：
  - 帧矩形第一个 float 用位模式编码的是【图集页索引】，不是 z。
  - 每帧的对齐点用 WZ origin（像素，y 向下），asset 的 px/py 即其归一化形式。
  - 每帧延时用 WZ delay（毫秒）。
  - 帧按路径末段数字排序（effect/2 在 effect/10 之前）。

用法：
    python export_skill_effect.py --skill 1001004 [--skill ...] [--job 100]
    python export_skill_effect.py --all

数据来源：
    SpriteSheet/CN/Skill/<job>.asset        帧矩形 + pivot（parse_asset）
    SpriteSheet/CN/Skill/<job>_<page>.png   图集贴图（整页拷贝到 Resources）
    Json/Skill/<job>.wzjson                 每帧 origin / delay（WZ 原始属性）

输出：
    Assets/Resources/MSC/SkillEffect/<skill>.json
    Assets/Resources/MSC/SkillEffect/<job>_<page>.png
"""
import argparse
import json
import re
import struct
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))


# ---------------------------------------------------------------------------
# WZJS 读取：只需要 node_names / 字符串池 / 向量池 / 整数池
# 记录布局见 .tmp/wzjs_read2.py（32 字节/条，从 WZJS magic + 8 开始）
# ---------------------------------------------------------------------------
_MAGIC = b"WZJS"
_REC_SIZE = 32
_REC_BASE = 8


def _align4(n):
    return (n + 3) // 4 * 4


def read_wz_props(path: Path):
    """返回 (delays, origins)：键为 WZ 节点全路径，值为 int / (x, y)。"""
    delays, origins = {}, {}
    if not path.is_file():
        return delays, origins
    raw = path.read_bytes()
    wz = raw.find(_MAGIC)
    if wz < 0:
        return delays, origins
    name_len = struct.unpack_from("<i", raw, 0x1C)[0]
    field_base = 0x24 + _align4(name_len)

    def field(off):
        return struct.unpack_from("<i", raw, field_base + (off - 0x1C))[0]

    blob = raw[wz:]

    def strings(c_off, b_off, i_off):
        count = field(c_off)
        s_base = field(b_off)
        index = field(i_off)
        offs = struct.unpack_from(f"<{count + 1}I", blob, index)
        return [
            blob[s_base + offs[i]: s_base + offs[i + 1]].rstrip(b"\x00").decode("utf-8", "replace")
            for i in range(count)
        ]

    node_names = strings(0x8C, 0x90, 0x94)

    def pool(c_off, b_off, fmt):
        count = field(c_off)
        p_base = field(b_off)
        size = struct.calcsize(fmt)
        # <2f 返回 (x, y) 元组；<i 返回标量。用 unpack 整体返回，不再 [0]。
        return [struct.unpack_from(fmt, blob, p_base + i * size) for i in range(count)]

    vectors = pool(0x58, 0x54, "<2f")   # [(x, y), ...]
    ints = [v[0] for v in pool(0x40, 0x44, "<i")]  # 标量 int 池，取每个元组的首元素

    kind_int = 6      # 标量整数（delay，或少数数值型 origin）
    kind_vector = 14  # 二维向量（帧 origin: x, y）
    count = field(0x18)
    for i in range(count):
        kind, name_id, value_id, fc, cc, parent, path_id, unk = struct.unpack_from(
            "<8i", blob, _REC_BASE + i * _REC_SIZE)
        if not (0 <= path_id < len(node_names)):
            continue
        node_path = node_names[path_id]
        if node_path.endswith("/delay") and kind == kind_int and 0 <= value_id < len(ints):
            delays[node_path[:-6]] = ints[value_id]
        elif node_path.endswith("/origin") and kind == kind_vector and 0 <= value_id < len(vectors):
            origins[node_path[:-7]] = vectors[value_id]
    return delays, origins


def wz_for_job(wzroot: Path, job: int) -> Path:
    for name in (f"{job}.wzjson", f"{job:03d}.wzjson"):
        p = wzroot / name
        if p.is_file():
            return p
    return wzroot / f"{job}.wzjson"


def natural_key(name: str):
    """effect/2 < effect/10 < effect/11，避免字符串排序把 10 排到 2 前面。"""
    return [int(t) if t.isdigit() else t for t in re.split(r"(\d+)", name)]


def page_index(first_float: float) -> int:
    """第一个 float 的 IEEE754 位模式就是页索引（denormal: 1.4e-45 -> 1）。"""
    return struct.unpack("<I", struct.pack("<f", first_float))[0]


def png_size(path: Path):
    d = path.read_bytes()[:33]
    return struct.unpack_from(">II", d, 16)


def skill_frame_ok(vals) -> bool:
    """技能帧合法性：技能特效的 origin 可以落在帧外很远处（整帧都在锚点上方），
    例如 11101002 effect/0 的 py=-4.95，base.sane 的 py>=-2 会误删这类有效帧。"""
    if not vals:
        return False
    _z, x, y, w, h, px, py = vals
    return (0 <= x < 4096 and 0 <= y < 4096 and 1 <= w <= 512 and 1 <= h <= 512
            and -0.5 <= px <= 2 and -8 <= py <= 2)


def main():
    from export_all_items import wearable_frames
    parser = argparse.ArgumentParser(description="导出技能特效帧")
    parser.add_argument("--llgame", default=r"d:/LLClient/LLGame")
    parser.add_argument("--client", default=r"d:/LLClient/client/LLClient")
    parser.add_argument("--job", type=int, default=None, help="技能文件号，缺省从技能 ID 推断")
    parser.add_argument("--skill", type=int, action="append", default=[], help="指定技能 ID，可重复")
    parser.add_argument("--all", action="store_true", help="导出 Skill SpriteSheet 中所有技能")
    args = parser.parse_args()
    if not args.skill and not args.all:
        parser.error("需要 --skill 或 --all")

    llgame = Path(args.llgame)
    client = Path(args.client)
    sheet_root = llgame / "Extracted/Assets/WzAssets/SpriteSheet/CN/Skill"
    wzroot = llgame / "Extracted/Assets/WzAssets/Json/Skill"
    out_root = client / "Assets/Resources/MSC/SkillEffect"
    out_root.mkdir(parents=True, exist_ok=True)

    jobs = {}
    if args.all:
        for asset in sorted(sheet_root.glob("[0-9][0-9][0-9]*.asset")):
            try:
                job = int(asset.stem)
            except ValueError:
                continue
            jobs[job] = None
    for skill in args.skill:
        job = args.job if args.job is not None else skill // 10000
        jobs.setdefault(job, set()).add(skill)

    total = 0
    pages_written = set()
    for job, wanted in sorted(jobs.items()):
        asset = sheet_root / f"{job:03d}.asset"
        if not asset.is_file():
            print(f"skip job {job}: {asset.name} 不存在")
            continue
        rects = wearable_frames(asset)
        pages = sorted(sheet_root.glob(f"{job:03d}_*.png"))
        # 部分原始导出文件损坏，客户端已有从相同 bundle 补提取的完整页。
        # 不用缺失/损坏的来源覆盖已经修复的图集。
        page_sizes = {}
        for p in pages:
            cached = out_root / p.name
            page_sizes[p.name] = png_size(cached if cached.exists() else p)
        delays, origins = read_wz_props(wz_for_job(wzroot, job))

        by_skill = {}
        for name, vals in rects.items():
            parts = name.split("/")
            if len(parts) < 2 or parts[0] != "skill" or not parts[1].isdigit():
                continue
            sid = int(parts[1])
            if wanted is not None and sid not in wanted:
                continue
            by_skill.setdefault(sid, []).append((name, vals))

        for skill, frames in sorted(by_skill.items()):
            entries = []
            used_pages = set()
            for name, vals in sorted(frames, key=lambda kv: natural_key(kv[0])):
                _z, x, y, w, h, px, py = vals
                # 战斗特效包含跨屏帧、图块外的原点和共用图块，按真实页边界校验。
                combat = any(token.startswith(("effect", "ball", "hit")) for token in name.split("/")[2:])
                if not combat and not skill_frame_ok(vals):
                    continue

                # 页索引从 float 位模式解出；越界时回退到矩形适配猜测。
                idx = page_index(_z)
                page = f"{job:03d}_{idx}.png"
                if page not in page_sizes:
                    page = None
                    for pname, (pw, ph) in page_sizes.items():
                        if x + w <= pw and y + h <= ph:
                            page = pname
                            break
                    if page is None and pages:
                        page = pages[0].name
                if page is None:
                    continue
                pw, ph = page_sizes[page]
                if min(x, y) < 0 or min(w, h) < 1 or x+w > pw or y+h > ph:
                    continue
                used_pages.add(page)

                # read_wz_props 的键是帧节点全路径（已去掉 /delay、/origin 后缀）
                delay = delays.get(name)
                origin = origins.get(name)
                entry = {
                    "path": name.split("/", 2)[2] if name.count("/") >= 2 else name,
                    "page": page,
                    "x": round(x, 3), "y": round(y, 3),
                    "w": round(w, 3), "h": round(h, 3),
                    "px": round(px, 4), "py": round(py, 4),
                }
                if delay is not None:
                    entry["delayMs"] = int(delay)
                if origin is not None:
                    # WZ 原始对齐点（像素，y 向下），供核对；运行时仍用等价的 px/py。
                    entry["originX"] = round(origin[0], 3)
                    entry["originY"] = round(origin[1], 3)
                entries.append(entry)

            if not entries:
                continue
            for page in sorted(used_pages):
                src = sheet_root / page
                dst = out_root / page
                if page not in pages_written and not dst.exists():
                    dst.write_bytes(src.read_bytes())
                pages_written.add(page)
            data = {"skillId": skill, "job": job, "defaultDelayMs": 60, "frames": entries}
            dest = out_root / f"{skill}.json"
            encoded = json.dumps(data, ensure_ascii=False, separators=(",", ":"))
            if not dest.exists() or dest.read_text(encoding="utf-8-sig") != encoded:
                dest.write_text(encoded, encoding="utf-8")
            total += 1
    print(f"导出技能数: {total}, 图集页: {len(pages_written)}")


if __name__ == "__main__":
    main()
